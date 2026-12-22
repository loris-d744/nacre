using System.Diagnostics;
using System.Net.Http;
using Nacre.Models;

namespace Nacre.Services;

/// <summary>Rassemble les applis et les jeux, gère le tri, le classement et le lancement.</summary>
public sealed class Library
{
    public Settings Settings { get; }
    public CoverService Covers { get; }
    private readonly HttpClient _http;

    public List<AppItem> Apps { get; private set; } = new();
    public List<GameItem> Games { get; private set; } = new();

    /// <summary>Tout ce qui a été détecté, avant les choix de l'utilisateur (masqués, reclassés).</summary>
    public List<AppItem> AllApps { get; private set; } = new();
    public List<GameItem> AllGames { get; private set; } = new();

    public event Action? Changed;
    public string? Status { get; private set; }
    public bool IsLoading => Volatile.Read(ref _loading) == 1;
    private int _loading;
    private HashSet<string> _convertedApps = new();

    /// <summary>Logiciels distribués par Steam qui ne sont pas des jeux (rangés dans Applications).</summary>
    private static readonly HashSet<string> SteamSoftware = new()
    {
        "steam:431960",  // Wallpaper Engine
        "steam:231350",  // 3DMark Demo
        "steam:223850",  // 3DMark
        "steam:1812620", // DSX
        "steam:250820",  // SteamVR
        "steam:365670",  // Blender
        "steam:388080",  // Borderless Gaming
        "steam:993090",  // Lossless Scaling
    };

    public Library(Settings settings)
    {
        Settings = settings;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Nacre/0.1");
        Covers = new CoverService(_http);
    }

    public async Task LoadAsync()
    {
        if (Interlocked.Exchange(ref _loading, 1) == 1) return;
        try { await LoadCoreAsync(); }
        finally { _loading = 0; }
    }

    private async Task LoadCoreAsync()
    {
        var appsTask = AppScanner.ScanAsync();

        Settings.SteamId64 ??= GameSources.DetectSteamId64();
        var games = await Task.Run(() =>
        {
            var list = new List<GameItem>();
            list.AddRange(Safe(() => GameSources.LoadSteamInstalled(Settings.SteamId64)));
            list.AddRange(Safe(GameSources.LoadEpic));
            list.AddRange(Safe(GameSources.LoadGog));
            list.AddRange(Safe(GameSources.LoadRockstar));
            list.AddRange(Safe(ShortcutScanner.Scan));
            return list;
        });

        List<AppItem> apps;
        try { apps = await appsTask; }
        catch (Exception ex) { App.Log(ex); apps = new List<AppItem>(); }

        // Certaines entrées du menu Démarrer sont des jeux (Xbox / Game Pass, exe dans C:\JEUX…)
        var converted = await Task.Run(() => ConvertAppsToGames(apps));
        _convertedApps = converted.Select(c => c.appId).ToHashSet();
        games.AddRange(converted.Select(c => c.game));

        // Les icônes du menu Démarrer déjà chargées sont conservées
        var oldIcons = AllApps.Where(a => a.Icon != null).ToDictionary(a => a.Id, a => a.Icon);
        foreach (var a in apps)
            if (oldIcons.TryGetValue(a.Id, out var icon)) a.Icon = icon;

        AllApps = apps;
        AllGames = Dedupe(games);
        Rebuild();
        _ = AppScanner.LoadIconsAsync(apps).ContinueWith(_ => App.Current.Dispatcher.Invoke(Rebuild));

        // Toute la bibliothèque Steam (jeux non installés compris) si une clé API est configurée
        if (!string.IsNullOrWhiteSpace(Settings.SteamApiKey) && !string.IsNullOrWhiteSpace(Settings.SteamId64))
        {
            try
            {
                var owned = await GameSources.LoadSteamOwnedAsync(_http, Settings.SteamApiKey!, Settings.SteamId64!);
                var byId = AllGames.ToDictionary(g => g.Id);
                foreach (var o in owned)
                {
                    if (byId.TryGetValue(o.Id, out var existing))
                    {
                        if (existing.PlaytimeMinutes < o.PlaytimeMinutes) existing.PlaytimeMinutes = o.PlaytimeMinutes;
                        existing.LastPlayed ??= o.LastPlayed;
                    }
                    else AllGames.Add(o);
                }
                AllGames = Dedupe(AllGames);
                Status = null;
            }
            catch (Exception ex)
            {
                Status = T("Bibliothèque Steam complète indisponible : ") + ex.Message;
            }
            Rebuild();
        }
    }

    /// <summary>Le même jeu peut venir de plusieurs sources : on garde la meilleure entrée.</summary>
    private static List<GameItem> Dedupe(List<GameItem> games)
    {
        // Même identifiant (ex. raccourci Steam + manifeste Steam) : on garde celui qui a le plus d'infos
        var byId = games.GroupBy(g => g.Id)
            .Select(grp => grp.OrderByDescending(g => g.PlaytimeMinutes).ThenByDescending(g => g.InstallDir != null).First());

        static int Rank(GameItem g) => (g.Installed ? 0 : 10) + g.Platform switch
        {
            Platform.Steam => 0, Platform.Epic => 1, Platform.GOG => 2, Platform.Xbox => 3, Platform.Rockstar => 4, _ => 5
        };

        // Les copies non officielles restent séparées (ce sont d'autres installations) ;
        // les autres sources sont fusionnées par nom.
        var result = byId
            .GroupBy(g => g.Platform == Platform.NonOfficiel ? g.Id : GameSources.Normalize(g.Name))
            .Select(grp =>
            {
                var best = grp.OrderBy(Rank).First();
                foreach (var other in grp)
                {
                    best.InstallDir ??= other.InstallDir;
                    best.PlaytimeMinutes = Math.Max(best.PlaytimeMinutes, other.PlaytimeMinutes);
                    if (other.LastPlayed > (best.LastPlayed ?? DateTime.MinValue)) best.LastPlayed = other.LastPlayed;
                }
                best.IsModded |= best.Platform != Platform.NonOfficiel && ShortcutScanner.HasMods(best.InstallDir);
                return best;
            })
            .ToList();

        // Deux copies non officielles du même jeu : on précise le dossier pour les distinguer.
        foreach (var dup in result.Where(g => g.Platform == Platform.NonOfficiel)
                     .GroupBy(g => GameSources.Normalize(g.Name)).Where(grp => grp.Count() > 1).SelectMany(grp => grp))
        {
            var folder = dup.InstallDir is string d ? Path.GetFileName(Path.GetDirectoryName(d.TrimEnd('\\')) ?? d) : null;
            if (!string.IsNullOrEmpty(folder)) dup.Name = $"{dup.Name} ({folder})";
        }
        return result;
    }

    /// <summary>Repère les jeux parmi les applis du menu Démarrer.</summary>
    private static List<(string appId, GameItem game)> ConvertAppsToGames(List<AppItem> apps)
    {
        var list = new List<(string, GameItem)>();
        var xbox = XboxGames.Folders();
        foreach (var a in apps)
        {
            try
            {
                if (a.AppPath.Contains('!') && xbox.TryGetValue(GameSources.Normalize(a.Name), out var folder))
                {
                    list.Add((a.Id, new GameItem
                    {
                        Id = "xbox:" + a.AppPath, Name = a.Name, Platform = Platform.Xbox, Installed = true,
                        InstallDir = folder, LaunchTarget = @"shell:AppsFolder\" + a.AppPath, Icon = a.Icon,
                    }));
                    continue;
                }
                var exe = KnownFolders.Resolve(a.AppPath);
                if (exe != null && ShortcutScanner.ClassifyExe(a.Name, exe, null, null) is GameItem g)
                    list.Add((a.Id, g));
            }
            catch { }
        }
        return list;
    }

    private IEnumerable<GameItem> ManualGames()
    {
        foreach (var m in Settings.ManualGames)
        {
            yield return new GameItem
            {
                Id = m.Id,
                Name = m.Name,
                Platform = m.Category == "autre" ? Platform.Autre : Platform.NonOfficiel,
                IsManual = true,
                Installed = File.Exists(m.Exe),
                InstallDir = m.Folder ?? Path.GetDirectoryName(m.Exe),
                LaunchTarget = m.Exe,
                LaunchArguments = m.Arguments,
                LaunchWorkingDir = m.Folder ?? Path.GetDirectoryName(m.Exe),
                IsModded = ShortcutScanner.HasMods(m.Folder ?? Path.GetDirectoryName(m.Exe)),
            };
        }
    }

    /// <summary>Recalcule les listes visibles d'après les choix de l'utilisateur.</summary>
    public void Rebuild()
    {
        var s = Settings;
        var all = AllGames.Concat(ManualGames()).ToList();
        foreach (var g in all)
        {
            if (s.CustomNames.TryGetValue(g.Id, out var n)) g.Name = n;
            if (s.CustomCovers.TryGetValue(g.Id, out var c) && File.Exists(c)) g.LocalCoverPath = c;
        }
        var gameNames = all.Select(g => GameSources.Normalize(g.Name)).ToHashSet();

        bool IsApp(GameItem g) => s.ForcedApps.Contains(g.Id) || (SteamSoftware.Contains(g.Id) && !s.ForcedGames.Contains(g.Id));

        var games = all.Where(g => !s.Hidden.Contains(g.Id) && !IsApp(g)).ToList();
        var apps = new List<AppItem>();
        foreach (var a in AllApps)
        {
            if (s.Hidden.Contains(a.Id) || _convertedApps.Contains(a.Id)) continue;
            // raccourci mort (exe supprimé)
            if (Path.IsPathRooted(a.AppPath) && a.AppPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !File.Exists(a.AppPath)) continue;
            if (s.ForcedGames.Contains(a.Id))
            {
                games.Add(new GameItem
                {
                    Id = a.Id, Name = s.CustomNames.GetValueOrDefault(a.Id, a.Name), Platform = Platform.Autre, Installed = true,
                    LaunchTarget = @"shell:AppsFolder\" + a.AppPath, Icon = a.Icon,
                    LocalCoverPath = s.CustomCovers.GetValueOrDefault(a.Id),
                });
                continue;
            }
            // le raccourci d'un jeu déjà détecté (ex. « Cyberpunk 2077 ») va dans Jeux, pas dans Applis
            if (gameNames.Contains(GameSources.Normalize(a.Name))) continue;
            apps.Add(a);
        }

        // Jeux renvoyés dans les applis (par l'utilisateur ou parce que ce sont des logiciels)
        foreach (var g in all.Where(g => IsApp(g) && !s.Hidden.Contains(g.Id) && g.LaunchTarget != null))
            apps.Add(new AppItem { Name = g.Name, AppPath = g.LaunchTarget!, Icon = g.Icon, SourceGameId = g.Id });

        foreach (var g in games)
        {
            if (s.Usage.TryGetValue(g.Id, out var u) && (g.LastPlayed == null || u.Last > g.LastPlayed))
                g.LastPlayed = u.Last;
            _ = Covers.EnsureCoverAsync(g);
        }

        foreach (var a in apps) a.IsHome = IsHome(a);
        RebuildDock();
        Apps = apps;
        Games = games;
        Changed?.Invoke();
    }

    // ------------------------------------------------------------ choix de l'utilisateur

    public void Hide(string id) { Settings.Hidden.Add(id); Settings.Save(); Rebuild(); }

    public void UnhideAll() { Settings.Hidden.Clear(); Settings.Save(); Rebuild(); }

    /// <summary>Range une appli dans les jeux.</summary>
    public void MarkAsGame(AppItem a)
    {
        if (a.SourceGameId != null)
        {
            Settings.ForcedApps.Remove(a.SourceGameId);
            Settings.ForcedGames.Add(a.SourceGameId);
        }
        else Settings.ForcedGames.Add(a.Id);
        Settings.Save();
        Rebuild();
    }

    /// <summary>Range un jeu dans les applis.</summary>
    public void MarkAsApp(GameItem g)
    {
        if (Settings.ForcedGames.Remove(g.Id) && g.Id.StartsWith("app:")) { Settings.Save(); Rebuild(); return; }
        Settings.ForcedApps.Add(g.Id);
        Settings.Save();
        Rebuild();
    }

    public void Rename(string id, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) Settings.CustomNames.Remove(id);
        else Settings.CustomNames[id] = name.Trim();
        var manual = Settings.ManualGames.FirstOrDefault(m => m.Id == id);
        if (manual != null && !string.IsNullOrWhiteSpace(name)) manual.Name = name.Trim();
        Settings.Save();
        Rebuild();
    }

    public void SetCover(GameItem g, string imagePath)
    {
        Settings.CustomCovers[g.Id] = imagePath;
        Settings.Save();
        g.LocalCoverPath = imagePath;
        _ = Covers.ReloadCoverAsync(g);
    }

    public void AddManualGame(ManualGame m)
    {
        Settings.ManualGames.Add(m);
        Settings.Save();
        Rebuild();
    }

    public void RemoveManualGame(string id)
    {
        Settings.ManualGames.RemoveAll(m => m.Id == id);
        Settings.CustomNames.Remove(id);
        Settings.CustomCovers.Remove(id);
        Settings.Save();
        Rebuild();
    }

    // ------------------------------------------------------------ dock

    private static readonly string[] DefaultDock = { "Google Chrome", "Claude", "Apple Music", "Discord" };

    /// <summary>Les applis du dock, dans l'ordre.</summary>
    public List<AppItem> Dock { get; private set; } = new();

    private void RebuildDock()
    {
        if (AllApps.Count == 0) { Dock = new(); return; }
        // Tant que le dock n'a pas été modifié à la main, il suit la liste par défaut (une appli installée plus tard y apparaît)
        if (Settings.DockApps == null || !Settings.DockEdited)
        {
            var ids = DefaultDock
                .Select(n => AllApps.FirstOrDefault(a => string.Equals(a.Name, n, StringComparison.OrdinalIgnoreCase))?.Id)
                .OfType<string>().ToList();
            if (Settings.DockApps == null || !ids.SequenceEqual(Settings.DockApps)) { Settings.DockApps = ids; Settings.Save(); }
        }
        var byId = AllApps.GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First());
        // Jamais deux fois la même appli : ni le même identifiant, ni deux raccourcis du même nom
        Dock = Settings.DockApps.Distinct().Select(id => byId.GetValueOrDefault(id)).OfType<AppItem>()
            .DistinctBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public bool InDock(AppItem a) => Settings.DockApps?.Contains(a.Id) == true;

    public void SetInDock(AppItem a, bool inDock)
    {
        Settings.DockEdited = true;
        Settings.DockApps ??= new();
        Settings.DockApps.Remove(a.Id);
        // Le dock suivait la liste par défaut : on part de ce qui est affiché
        if (Settings.DockApps.Count == 0 && Dock.Count > 0) Settings.DockApps.AddRange(Dock.Select(d => d.Id));
        Settings.DockApps.RemoveAll(id => id == a.Id || Dock.Any(d => d.Id == id && d.Name.Equals(a.Name, StringComparison.OrdinalIgnoreCase)));
        if (inDock) Settings.DockApps.Add(a.Id);
        Settings.Save();
        Rebuild();
    }

    /// <summary>Déplace une appli du dock vers la gauche (-1) ou la droite (+1).</summary>
    public void MoveInDock(AppItem a, int dir)
    {
        Settings.DockEdited = true;
        // On travaille sur ce que montre le dock (sans les applis désinstallées ni les doublons)
        Settings.DockApps = Dock.Select(d => d.Id).ToList();
        var list = Settings.DockApps;
        int i = list?.IndexOf(a.Id) ?? -1;
        if (list == null || i < 0) return;
        int j = Math.Clamp(i + dir, 0, list.Count - 1);
        (list[i], list[j]) = (list[j], list[i]);
        Settings.Save();
        Rebuild();
    }

    /// <summary>Retrouve l'appli du menu Démarrer qui correspond à une fenêtre ouverte.</summary>
    public AppItem? FindApp(string? exePath, string? appUserModelId)
    {
        if (exePath == null && appUserModelId == null) return null;
        foreach (var a in AllApps)
        {
            if (appUserModelId != null && string.Equals(a.AppPath, appUserModelId, StringComparison.OrdinalIgnoreCase)) return a;
            if (exePath == null) continue;
            // Appli du Microsoft Store : « Famille_éditeur!App » ↔ ...\WindowsApps\Famille_version_archi__éditeur\...
            int bang = a.AppPath.IndexOf('!');
            if (bang > 0)
            {
                var family = a.AppPath[..bang];
                int us = family.LastIndexOf('_');
                if (us > 0 && exePath.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))
                {
                    var dir = exePath.Split('\\').SkipWhile(p => !p.Equals("WindowsApps", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() ?? "";
                    if (dir.StartsWith(family[..us] + "_", StringComparison.OrdinalIgnoreCase) && dir.EndsWith("__" + family[(us + 1)..], StringComparison.OrdinalIgnoreCase))
                        return a;
                }
                continue;
            }
            var target = KnownFolders.Resolve(a.AppPath) ?? (Path.IsPathRooted(a.AppPath) ? a.AppPath : null);
            if (target != null && string.Equals(target, exePath, StringComparison.OrdinalIgnoreCase)) return a;
        }
        return exePath == null ? null : FindLaunchedApp(exePath);
    }

    /// <summary>
    /// Applis dont le raccourci ne pointe pas sur le programme qui ouvre la fenêtre : Discord, Slack, Teams…
    /// lancés par « Update.exe », ou un lanceur qui démarre le vrai programme. Sans ça, le dock montrerait
    /// l'icône épinglée et, à côté, une deuxième icône pour la fenêtre ouverte.
    /// </summary>
    private AppItem? FindLaunchedApp(string exePath)
    {
        if (exePath.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)) return null;
        var file = Path.GetFileNameWithoutExtension(exePath);

        // Applis « Squirrel » : com.squirrel.Discord.Discord ↔ %LOCALAPPDATA%\Discord\app-1.0.9273\Discord.exe
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var a in AllApps)
        {
            if (!a.AppPath.StartsWith("com.squirrel.", StringComparison.OrdinalIgnoreCase)) continue;
            var parts = a.AppPath.Split('.');
            if (parts.Length >= 4 && file.Equals(parts[3], StringComparison.OrdinalIgnoreCase)
                && exePath.StartsWith(Path.Combine(local, parts[2]) + "\\", StringComparison.OrdinalIgnoreCase))
                return a;
        }

        // Sinon, le nom que le programme se donne : celui du dock d'abord, puis n'importe quelle appli
        string? desc = null;
        try { desc = FileVersionInfo.GetVersionInfo(exePath).FileDescription?.Trim(); } catch { }
        bool Same(AppItem a) => a.Name.Equals(desc, StringComparison.OrdinalIgnoreCase) || a.Name.Equals(file, StringComparison.OrdinalIgnoreCase);
        return Dock.FirstOrDefault(Same) ?? AllApps.FirstOrDefault(Same);
    }

    // ------------------------------------------------------------ « Mes applis »

    /// <summary>Applis courantes proposées d'office dans « Mes applis » (si elles sont installées).</summary>
    private static readonly System.Text.RegularExpressions.Regex Everyday = new(
        @"^(Google Chrome|Discord|Claude|Blender( \d.*)?|Steam|Epic Games Launcher|Rockstar Games Launcher|GOG GALAXY|" +
        @"Explorateur de fichiers|Param[eè]tres|Spotify|OBS Studio.*|VLC.*|Apple Music|Microsoft Store|Outil Capture d.[ée]cran|" +
        @"Wallpaper Engine|DSX|NVIDIA App|SteelSeries GG|Visual Studio Code|qBittorrent|MSI Afterburner|Calculatrice|" +
        @"WhatsApp|Telegram.*|Netflix|Photoshop.*|Premiere Pro.*|DaVinci Resolve|Notion|Firefox|Brave|Opera GX.*)$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Noms des applis épinglées à la barre des tâches Windows.</summary>
    private static readonly Lazy<HashSet<string>> TaskbarPins = new(() =>
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
            return Directory.EnumerateFiles(dir, "*.lnk").Select(f => GameSources.Normalize(Path.GetFileNameWithoutExtension(f))).ToHashSet();
        }
        catch { return new HashSet<string>(); }
    });

    private bool IsHome(AppItem a)
    {
        var s = Settings;
        if (s.HomeApps.Contains(a.Id)) return true;
        if (s.HomeRemoved.Contains(a.Id)) return false;
        return Everyday.IsMatch(a.Name.Trim())
            || TaskbarPins.Value.Contains(GameSources.Normalize(a.Name))
            || (s.Usage.TryGetValue(a.Id, out var u) && u.Count >= 3);
    }

    public void SetHome(AppItem a, bool home)
    {
        if (home) { Settings.HomeApps.Add(a.Id); Settings.HomeRemoved.Remove(a.Id); }
        else { Settings.HomeApps.Remove(a.Id); Settings.HomeRemoved.Add(a.Id); }
        Settings.Save();
        Rebuild();
    }

    // ------------------------------------------------------------ tri et filtres

    public IEnumerable<AppItem> SortApps(IEnumerable<AppItem> apps, string sort) => sort switch
    {
        "recent" => apps.OrderByDescending(a => Settings.Usage.TryGetValue(a.Id, out var u) ? u.Last : DateTime.MinValue).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),
        "used" => apps.OrderByDescending(a => Settings.Usage.TryGetValue(a.Id, out var u) ? u.Count : 0).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),
        _ => apps.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),
    };

    public static IEnumerable<GameItem> SortGames(IEnumerable<GameItem> games, string sort) => sort switch
    {
        "name" => games.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase),
        "playtime" => games.OrderByDescending(g => g.PlaytimeMinutes).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase),
        "platform" => games.OrderBy(g => g.Platform).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase),
        _ => games.OrderByDescending(g => g.Installed).ThenByDescending(g => g.LastPlayed ?? DateTime.MinValue).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase),
    };

    public static IEnumerable<GameItem> FilterGames(IEnumerable<GameItem> games, string filter) => filter switch
    {
        "installed" => games.Where(g => g.Installed),
        "steam" => games.Where(g => g.Platform == Platform.Steam),
        "epic" => games.Where(g => g.Platform == Platform.Epic),
        "rockstar" => games.Where(g => g.Platform == Platform.Rockstar),
        "gog" => games.Where(g => g.Platform == Platform.GOG),
        "xbox" => games.Where(g => g.Platform == Platform.Xbox),
        "unofficial" => games.Where(g => g.Platform == Platform.NonOfficiel || g.IsModded),
        "other" => games.Where(g => g.Platform == Platform.Autre),
        _ => games,
    };

    // ------------------------------------------------------------ lancement

    public void Launch(AppItem app)
    {
        Settings.RecordLaunch(app.Id);
        if (Files.On && Files.IsExplorer(app.AppPath)) { Files.Open(newWindow: true); return; }
        var target = app.AppPath.Contains("://") || File.Exists(app.AppPath) ? app.AppPath : @"shell:AppsFolder\" + app.AppPath;
        Start(target, null, null);
    }

    public void Launch(GameItem game)
    {
        var target = game.Installed ? game.LaunchTarget : game.InstallTarget;
        if (target == null) return;
        if (game.Installed)
        {
            Settings.RecordLaunch(game.Id);
            game.LastPlayed = DateTime.Now;
            game.RefreshLabels();
        }
        Start(target, game.Installed ? game.LaunchArguments : null, game.LaunchWorkingDir);
    }

    public static void OpenFolder(string? dir)
    {
        if (dir != null && Directory.Exists(dir)) Files.Open(dir);
    }

    private static void Start(string target, string? args, string? workingDir)
    {
        try
        {
            ProcessStartInfo psi;
            if (target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                psi = new ProcessStartInfo("explorer.exe", "\"" + target + "\"");
            else
                psi = new ProcessStartInfo(target, args ?? "");
            psi.UseShellExecute = true;
            if (workingDir != null && Directory.Exists(workingDir)) psi.WorkingDirectory = workingDir;
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(T("Impossible de lancer :\n") + target + "\n\n" + ex.Message, "Nacre");
        }
    }

    private static List<GameItem> Safe(Func<List<GameItem>> f)
    {
        try { return f(); } catch (Exception ex) { App.Log(ex); return new List<GameItem>(); }
    }
}
