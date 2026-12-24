using System.Windows;
using Microsoft.Win32;
using Nacre.Services;
using Nacre.Views;

namespace Nacre;

public partial class App : Application
{
    public static new App Current => (App)Application.Current;

    public Settings Settings { get; private set; } = null!;
    public Library Library { get; private set; } = null!;
    public TaskbarService Taskbar { get; private set; } = null!;
    public TrayHost Tray { get; } = new();
    private SearchWindow? _search;
    private LibraryWatcher? _libWatcher;

    /// <summary>La petite fenêtre de recherche (touche Windows).</summary>
    public void ToggleSearch()
    {
        if (_desktop?.IsExpanded == true) { _desktop.Collapse(); }
        _search ??= new SearchWindow();
        _search.Toggle();
    }

    private DesktopWindow? _desktop;
    private ToastWindow? _toasts;
    private BarWindow? _bar;
    public BarWindow? Bar => _bar;
    public bool PanelExpanded => _desktop?.IsExpanded == true;
    private GameMenuWindow? _gameMenu;
    private Mutex? _mutex;
    private EventWaitHandle? _quitEvent;
    private bool _quitting;

    private const string QuitEventName = "Nacre.Quitter";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // --- Commandes de secours ---
        if (e.Args.Contains("--restaurer-barre"))
        {
            TaskbarService.RestoreFromSettings(Settings.Load());
            Shutdown();
            return;
        }
        if (e.Args.Contains("--quitter"))
        {
            if (EventWaitHandle.TryOpenExisting(QuitEventName, out var ev)) ev.Set();
            Shutdown();
            return;
        }

        if (e.Args.Length >= 2 && e.Args[0] == "--icones")
        {
            // Mesure la netteté des icônes, sans toucher au bureau : Nacre.exe --icones dossier
            _ = RunIconReportAsync(e.Args[1]);
            return;
        }
        if (e.Args.Length >= 1 && e.Args[0] == "--diagnostic")
        {
            // Liste ce qui est détecté, sans toucher au bureau : Nacre.exe --diagnostic rapport.txt
            _ = RunDiagnosticAsync(e.Args.Length >= 2 ? e.Args[1] : Path.Combine(Settings.Folder, "diagnostic.txt"));
            return;
        }

        if (e.Args.Length >= 1 && e.Args[0] == "--tests")
        {
            // Vérifie la logique pure sans ouvrir de fenêtre : Nacre.exe --tests rapport.txt
            RunSelfTests(e.Args.Length >= 2 ? e.Args[1] : Path.Combine(Path.GetTempPath(), "nacre-tests.txt"));
            return;
        }

        _mutex = new Mutex(true, "Nacre.Instance", out bool first);
        // Relancé par Nacre lui-même (changement de langue) : on attend que l'ancien soit parti
        if (!first && e.Args.Contains("--relance"))
            try { first = _mutex.WaitOne(TimeSpan.FromSeconds(15)); } catch (AbandonedMutexException) { first = true; }
        if (!first)
        {
            Shutdown();
            return;
        }

        // Une appli lancée depuis Nacre hérite de son dossier de travail : jamais celui du programme, qu'elle bloquerait pendant une mise à jour
        if (!e.Args.Any(TestModes.Contains)) try { Environment.CurrentDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } catch { }

        Settings.TakeOverOldSettings();
        bool firstRun = !File.Exists(Settings.FilePath);
        Settings = Settings.Load();
        L.Init(Settings.Language);
        L.HookUi();
        // Première installation : Nacre remplace la barre des tâches, il démarre donc avec Windows
        // (désactivable dans les paramètres) et montre le fond « Nacre » ; une mise à jour garde le fond en place. Le chemin est remis à jour à chaque lancement.
        if (firstRun) { Settings.Theme.Backdrop = Styles.Ambiances[0].Theme.Backdrop; Settings.StartWithWindows = true; Settings.Seen = ""; Settings.Save(); }
        if (Settings.StartWithWindows) SetStartWithWindows(true);
        Library = new Library(Settings);
        Taskbar = new TaskbarService(Settings);
        Services.Theme.Init(Settings.Theme);
        Menus.Init();

        DispatcherUnhandledException += (_, ev) =>
        {
            Log(ev.Exception);
            ev.Handled = true; // le bureau ne doit jamais disparaître pour une erreur
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ev) =>
        {
            Log(ev.ExceptionObject as Exception);
            try { Taskbar.Restore(); } catch { }
            try { WindowAnimations.Emergency(); ExplorerTakeover.RevealAll(); } catch { } // fenêtres cachées le temps d'une animation : rendues visibles
            try { WindowFrames.Stop(); WindowSnap.SetReplace(false); } catch { } // les fenêtres et l'accrochage de Windows comme avant
        };
        SessionEnding += (_, _) => { _quitWhenDone = true; QuitNow(force: true); };

        _quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName);
        ThreadPool.RegisterWaitForSingleObject(_quitEvent, (_, _) => Dispatcher.BeginInvoke(Quit), null, -1, true);

        Guardian.Start(); // si Nacre disparaît d'un coup, il remet la barre de Windows
        Taskbar.Hide();
        Tray.Start();
        // Le dock d'abord : il réserve sa place en bas de l'écran avant que le bureau ne pose ses widgets
        _bar = new BarWindow();
        _bar.Show();
        _desktop = new DesktopWindow();
        _desktop.Show();
#if DEBUG
        // Copie de debug seulement : noter chaque changement de « plein écran », ou voir la page des options avancées avant qu'il y en ait
        if (Environment.GetEnvironmentVariable("NACRE_TEST_PLEIN_ECRAN") is { Length: > 0 } trace)
            FullScreen.Changed += () => File.AppendAllText(trace, $"{DateTime.Now:HH:mm:ss.f} actif={FullScreen.Active} principal={FullScreen.OnPrimary}\n");
        if (Environment.GetEnvironmentVariable("NACRE_TEST_AVANCEES") == "1")
            Advanced.All.Add(new AdvancedOption("essai", "Option d'essai", "Ne fait rien : sert à regarder cette page.", "Aucun, elle n'existe que dans la copie de debug.", _ => { }));
#endif
        // Un plantage a laissé des fenêtres habillées ou l'accrochage de Windows coupé : on remet tout comme avant
        try { WindowFrames.RecoverAfterCrash(); WindowSnap.RecoverAfterCrash(); WindowAnimations.RecoverAfterCrash(); ExplorerTakeover.RecoverAfterCrash(); } catch (Exception ex) { Log(ex); }
        Advanced.All.Add(new AdvancedOption("snap.replace", "Remplacer l'accrochage de Windows",
            "Les zones de Nacre s'affichent dès que tu glisses une fenêtre, sans tenir Maj. L'accrochage de Windows (bords de l'écran, menu en haut) est coupé.",
            "Le réglage de Windows est coupé seulement tant que Nacre tourne, puis remis. Si Nacre plante, il est remis au prochain lancement de Nacre, ou en redémarrant la session.",
            WindowSnap.SetReplace));
        Advanced.All.Add(new AdvancedOption("frames.caption", "Barres de titre teintées",
            "La barre du haut des fenêtres prend la teinte sombre de l'ambiance. Les applis qui dessinent leur propre barre (navigateurs, Explorateur…) ne changent pas.",
            "Le texte d'une appli claire peut devenir moins lisible. Éteinte, ou si Nacre se ferme, chaque barre redevient comme avant ; après un plantage, au prochain lancement de Nacre.",
            WindowFrames.SetCaption));
        Advanced.All.Add(new AdvancedOption("anim.genie", "Effet génie",
            "Avec la réduction « Vole vers l'icône », une fenêtre réduite s'aspire en entonnoir dans son icône du dock ou de la barre, et en ressort de la même façon.",
            "Un peu plus de travail pour la carte graphique pendant une demi-seconde. Éteint, la réduction choisie dans « Fenêtres » revient.",
            WindowAnimations.SetGenie));
        Advanced.All.Add(new AdvancedOption("anim.fromicon", "Jaillir de l'icône",
            "Une appli lancée depuis le dock ou la barre sort de son icône en grandissant, au lieu d'apparaître sur place.",
            "Si une autre fenêtre s'ouvre juste après le lancement, c'est elle qui peut sortir de l'icône. Éteint, l'ouverture choisie dans « Fenêtres » revient.",
            WindowAnimations.SetFromIcon));
        Advanced.All.Add(new AdvancedOption("anim.tilt", "Bascule en fermant",
            "Une fenêtre qu'on ferme se couche en arrière comme une carte, en s'effaçant.",
            "Aucun pour les applis : seule une image de la fenêtre bouge. Éteint, la fermeture choisie dans « Fenêtres » revient.",
            WindowAnimations.SetTilt));
        Advanced.All.Add(new AdvancedOption("files.takeover", "Reprendre les dossiers ouverts par les autres applis",
            "Quand une appli ouvre un dossier (« Afficher dans le dossier », téléchargements…), il s'ouvre dans l'explorateur de Nacre. La fenêtre de Windows est cachée dès sa création, puis fermée.",
            "Un dossier peut mettre un court instant de plus à s'ouvrir. Ce que Nacre ne sait pas montrer (Panneau de configuration, corbeille) reste dans Windows. Éteinte, ou si Nacre se ferme, tout redevient comme avant ; après un plantage, au prochain lancement de Nacre.",
            ExplorerTakeover.Set));
        Advanced.All.Add(new AdvancedOption("menus.corners", "Coins des menus des autres applis",
            "Les menus classiques des autres applis prennent des coins droits ou petits selon l'arrondi de l'ambiance (visible surtout en Rétro). Leurs couleurs et leur contenu ne changent pas.",
            "Aucun pour les applis : seul le contour change, par Windows. Les menus modernes (Explorateur de Windows, navigateurs) restent comme avant. Éteinte, chaque menu redevient comme avant.",
            MenuCorners.Set));
        StartSwitching(); // avant FullScreen, qui prévient des changements de premier plan
        StartTools();
        StartFiles();
        FullScreen.Start();
        Screens.Watch();
        Advanced.Start(id => Settings.AdvancedOn.Contains(id));
        WindowAnimations.Refresh();

        _ = Library.LoadAsync();
        // Un jeu ou une appli installé(e) apparaît tout seul ; l'île et les notifications sortent des bords du haut
        _libWatcher = new LibraryWatcher(Library);
        StartEdges();
        Memory.Start();
        // Chaque nouvelle notification sort en bulle en haut à droite, en verre liquide
        Notifications.Arrived += n => { if (Theme.Current.NotifToasts) (_toasts ??= new ToastWindow()).Push(n); };
        _ = Notifications.StartAsync();
        if (!IsDevCopy || Updater.TestVersion != null) Updater.Start();

        if (!e.Args.Any(TestModes.Contains)) StartWelcome();
        int cap = Array.IndexOf(e.Args, "--capture");
        if (cap >= 0 && cap + 1 < e.Args.Length) _ = RunCaptureAsync(e.Args[cap + 1]);
        int vit = Array.IndexOf(e.Args, "--vitrine");
        if (vit >= 0 && vit + 1 < e.Args.Length) _ = RunShowcaseAsync(e.Args[vit + 1]);
        int amb = Array.IndexOf(e.Args, "--ambiances");
        if (amb >= 0 && amb + 1 < e.Args.Length) _ = RunAmbianceShotsAsync(e.Args[amb + 1], e.Args.ElementAtOrDefault(amb + 2));
        int men = Array.IndexOf(e.Args, "--menus");
        if (men >= 0 && men + 1 < e.Args.Length) _ = RunMenuShotsAsync(e.Args[men + 1], e.Args.ElementAtOrDefault(men + 2));
        int par = Array.IndexOf(e.Args, "--parametres");
        if (par >= 0 && par + 1 < e.Args.Length) _ = RunSettingsShotsAsync(e.Args[par + 1]);
    }

    /// <summary>Mode test : photographie les fenêtres, note l'état de Windows, puis quitte proprement.</summary>
    private async Task RunCaptureAsync(string dir)
    {
        Directory.CreateDirectory(dir);
        var log = new System.Text.StringBuilder();
        void Snap(Window w, string name)
        {
            w.UpdateLayout();
            var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(w);
            var el = (FrameworkElement)w.Content;
            int pw = (int)(w.ActualWidth * dpi.DpiScaleX), ph = (int)(w.ActualHeight * dpi.DpiScaleY);
            if (pw <= 0 || ph <= 0) { log.AppendLine($"{name}: taille nulle"); return; }
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(pw, ph, dpi.PixelsPerInchX, dpi.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);
            rtb.Render(el);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using var fs = File.Create(Path.Combine(dir, name + ".png"));
            enc.Save(fs);
        }
        void SnapElement(FrameworkElement el, string name)
        {
            el.UpdateLayout();
            var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(el);
            int pw = (int)(el.ActualWidth * dpi.DpiScaleX) + 60, ph = (int)(el.ActualHeight * dpi.DpiScaleY) + 60;
            var host = new System.Windows.Media.DrawingVisual();
            using (var dc = host.RenderOpen())
            {
                dc.DrawRectangle(new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(70, 70, 75)), null, new Rect(0, 0, pw, ph));
                dc.DrawRectangle(new System.Windows.Media.VisualBrush(el), null, new Rect(30, 30, el.ActualWidth, el.ActualHeight));
            }
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(pw, ph, dpi.PixelsPerInchX, dpi.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);
            rtb.Render(host);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using var fs = File.Create(Path.Combine(dir, name + ".png"));
            enc.Save(fs);
        }
        try
        {
            _bar!.TestFreeze = true;
            _bar.Reveal(instant: true);
            await Task.Delay(9000);
            var tray = Services.TaskbarService.Tray;
            log.AppendLine($"Barre Windows visible : {Native.NativeMethods.IsWindowVisible(tray)}");
            log.AppendLine($"Zone de travail : {SystemParameters.WorkArea}");
            log.AppendLine($"Écran : {SystemParameters.PrimaryScreenWidth}x{SystemParameters.PrimaryScreenHeight}");
            log.AppendLine($"Bureau : {_desktop!.Left},{_desktop.Top} {_desktop.ActualWidth}x{_desktop.ActualHeight}");
            log.AppendLine($"Dock : {_bar!.Left},{_bar.Top} {_bar.ActualWidth}x{_bar.ActualHeight}, verre {_bar.DockScreenRect()}");
            log.AppendLine("Barre : " + _bar.TestBar());
            foreach (var line in _bar!.TestDock()) log.AppendLine("Dock " + line);
            log.AppendLine($"Icônes cachées : {Tray.Icons.Count} (" + string.Join(", ", Tray.Icons.Select(i => i.Title?.Split('\n')[0])) + ")");
            log.AppendLine($"Applis : {Library.Apps.Count}, jeux : {Library.Games.Count}, covers : {Library.Games.Count(g => g.HasCover)}");
            Snap(_bar, "0-dock");
            Snap(_desktop, "1-accueil");
            try { _bar.TestHoverDock(); await Task.Delay(260); Snap(_bar, "1a-dock-survol"); log.AppendLine("Survol du dock : OK"); }
            catch (Exception ex) { log.AppendLine("Survol du dock : ERREUR " + ex.Message); }

            // Petits docks (coins) et leurs volets
            try
            {
                log.AppendLine("Petits docks : " + _bar.TestCornerState());
                foreach (var k in new[] { "tray", "lang", "net", "sound" })
                {
                    var el = _bar.TestOpenFlyout(k);
                    await Task.Delay(700);
                    if (el != null) SnapElement(el, "1h-volet-" + k); else log.AppendLine($"Volet {k} : non ouvert");
                    _bar.TestCloseFlyout();
                    await Task.Delay(250);
                }
            }
            catch (Exception ex) { log.AppendLine("Petits docks : ERREUR " + ex); }

            // Dock masqué : il part quand la souris est loin, revient quand elle touche le bas de l'écran
            try
            {
                log.AppendLine($"Masquage auto : {Views.BarWindow.AutoHide}, zone de travail {SystemParameters.WorkArea}");
                Native.NativeMethods.GetCursorPos(out var old);
                int sw = Native.NativeMethods.GetSystemMetrics(0), sh = Native.NativeMethods.GetSystemMetrics(1);
                _bar.TestFreeze = false;
                Native.NativeMethods.SetCursorPos(sw / 2, sh / 3);
                await Task.Delay(1600);
                log.AppendLine($"Souris au milieu : dock visible = {_bar.DockShown} (appli en plein écran devant : {_bar.AppCoversScreen()})");
                Snap(_bar, "1i-dock-cache");
                Native.NativeMethods.SetCursorPos(sw / 2 + 300, sh - 1);
                await Task.Delay(700);
                log.AppendLine($"Souris en bas de l'écran : dock visible = {_bar.DockShown}");
                Snap(_bar, "1j-dock-ressorti");
                Native.NativeMethods.SetCursorPos(old.X, old.Y);
                _bar.TestFreeze = true;
                _bar.Reveal(instant: true);
            }
            catch (Exception ex) { log.AppendLine("Masquage auto : ERREUR " + ex); }
            try
            {
                ToggleSearch();
                await Task.Delay(500);
                log.AppendLine("Recherche « mus » : " + string.Join(", ", _search!.TestSearch("mus")));
                await Task.Delay(200);
                Snap(_search, "1b-recherche");
                log.AppendLine("Recherche « cla » : " + string.Join(", ", _search.TestSearch("cla")));
                await Task.Delay(300);
                log.AppendLine("Menu clic droit : " + string.Join(" | ", _search.TestMenu()));
                await Task.Delay(4000); // le temps d'une capture d'écran de l'extérieur
                _search.Hide();
            }
            catch (Exception ex) { log.AppendLine("Recherche : ERREUR " + ex.Message); }
            // Widgets de démonstration (retirés à la fin du test)
            var before = Settings.Widgets.Select(w => w.Id).ToHashSet();
            if (Settings.Widgets.Count == 0)
            {
                _desktop.TestAddWidget("music", "m");
                _desktop.TestAddWidget("calendar", "s");
                _desktop.TestAddWidget("system", "m");
                _desktop.TestAddWidget("games", "l");
                _desktop.TestAddWidget("note", "s");
                _desktop.TestAddWidget("weather", "m");
            }
            await Task.Delay(1500);
            Snap(_desktop, "1b-disposition");
            _desktop.TestStopEditing();
            await Task.Delay(800);
            Snap(_desktop, "1c-widgets");
            try
            {
                log.AppendLine("Widget agrandi : " + _desktop.TestScale(1.5));
                await Task.Delay(900);
                Snap(_desktop, "1c2-widget-agrandi");
                log.AppendLine("Widget remis : " + _desktop.TestScale(1));
            }
            catch (Exception ex) { log.AppendLine("Agrandissement : ERREUR " + ex); }

            // Onglet « Personnaliser » et un thème différent (remis comme avant juste après)
            try
            {
                var sw = SettingsWindow.Open(show: false, customTab: true);
                sw.Show();
                await Task.Delay(600);
                Snap(sw, "1d-personnaliser");
                sw.Close();
                var saved = Settings.Theme.Copy();
                Services.Theme.Apply(new ThemeSettings { Accent = "#F59E3B", ColorTint = 0.5, Roundness = 0.6, DockIcon = 68, Clarity = 0.3, Darkness = 0.2,
                    ClockSize = 210, ClockFont = "Bahnschrift", ClockWeight = "Bold", ClockColor = "accent", ClockFormat = "24s", ClockDate = false, Surface = "shaded" });
                await Task.Delay(1200);
                Snap(_bar, "1e-dock-theme");
                Snap(_desktop, "1f-widgets-theme");
                log.AppendLine($"Thème : dock {_bar.DockScreenRect()}, zone de travail {SystemParameters.WorkArea}");
                Services.Theme.Apply(saved);
                await Task.Delay(800);
                log.AppendLine($"Thème remis : zone de travail {SystemParameters.WorkArea}");
            }
            catch (Exception ex) { log.AppendLine("Personnaliser : ERREUR " + ex); }

            ((System.Windows.Controls.RadioButton)_desktop.FindName("TabApps")).IsChecked = true;
            _desktop.Expand(focusSearch: false);
            await Task.Delay(170);
            Snap(_desktop, "2a-depliage-en-cours");
            await Task.Delay(1200);
            Snap(_desktop, "2b-panneau-mesapplis");
            ((System.Windows.Controls.RadioButton)_desktop.FindName("TabGames")).IsChecked = true;
            await Task.Delay(1200);
            Snap(_desktop, "2c-panneau-jeux");
            _desktop.Collapse();
            await Task.Delay(250);
            Snap(_desktop, "2d-repliage-en-cours");
            await Task.Delay(800);

            // Deuxième ouverture : le panneau doit bien réapparaître (bug « écran juste flou »)
            _desktop.Expand(focusSearch: false);
            await Task.Delay(1200);
            var shell = (UIElement)_desktop.FindName("Shell");
            log.AppendLine($"Deuxième dépliage : panneau visible = {shell.IsVisible && shell.Opacity > 0.9} (opacité {shell.Opacity:0.00})");
            Snap(_desktop, "2e-redepliage");
            _desktop.Collapse();
            await Task.Delay(1000);
            _desktop.TestRemoveWidgets(Settings.Widgets.Where(w => !before.Contains(w.Id)).Select(w => w.Id).ToList());
            OpenGameMenu();
            await Task.Delay(3000);
            Snap(_gameMenu!, "3-menu-jeux");
            _gameMenu!.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(_gameMenu)!, 0, System.Windows.Input.Key.Right) { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent });
            await Task.Delay(2500);
            Snap(_gameMenu!, "4-menu-jeux-suivant");
            _gameMenu.HideMenu();
        }
        catch (Exception ex) { log.AppendLine("ERREUR : " + ex); }
        File.WriteAllText(Path.Combine(dir, "etat.txt"), log.ToString());
        Quit();
        var trayAfter = Services.TaskbarService.Tray;
        File.AppendAllText(Path.Combine(dir, "etat.txt"), $"Barre Windows visible après fermeture : {Native.NativeMethods.IsWindowVisible(trayAfter)}\n");
    }

    /// <summary>Mode test : enregistre l'icône de chaque appli telle que Nacre la garde (pour vérifier sa netteté).</summary>
    private async Task RunIconReportAsync(string dir)
    {
        var sb = new System.Text.StringBuilder();
        try
        {
            Directory.CreateDirectory(dir);
            Settings = Settings.Load();
            Library = new Library(Settings);
            await Library.LoadAsync();
            var dock = Library.Dock.Select(a => a.Id).ToHashSet();
            var apps = Library.Apps.ToList();
            var rows = await Task.Run(() =>
            {
                var list = new List<(string name, string path, int px, bool docked)>();
                var t = new Thread(() =>
                {
                    foreach (var a in apps)
                    {
                        var img = Native.ShellIcons.FromAppsFolder(a.AppPath) as System.Windows.Media.Imaging.BitmapSource;
                        list.Add((a.Name, a.AppPath, img?.PixelWidth ?? 0, dock.Contains(a.Id)));
                        if (img == null) continue;
                        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(img));
                        var safe = string.Concat(a.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
                        using var fs = File.Create(Path.Combine(dir, safe + ".png"));
                        enc.Save(fs);
                    }
                });
                t.SetApartmentState(ApartmentState.STA);
                t.Start();
                t.Join();
                return list;
            });
            sb.AppendLine($"Sans icône : {rows.Count(r => r.px == 0)} / {rows.Count}");
            foreach (var r in rows.OrderBy(r => r.px).ThenBy(r => r.name))
                sb.AppendLine($"{(r.docked ? "[dock] " : "")}{r.name} | {r.px} px | {r.path}");
        }
        catch (Exception ex) { sb.AppendLine("ERREUR : " + ex); }
        File.WriteAllText(Path.Combine(dir, "icones.txt"), sb.ToString());
        Shutdown();
    }

    private async Task RunDiagnosticAsync(string reportPath)
    {
        var sb = new System.Text.StringBuilder();
        try
        {
            Settings = Settings.Load();
            Library = new Library(Settings);
            await Library.LoadAsync();
            sb.AppendLine($"=== JEUX ({Library.Games.Count})");
            foreach (var g in Library.SortGames(Library.Games, "platform"))
                sb.AppendLine($"[{g.PlatformLabel}] {g.Name} | installé={g.Installed} | {g.LaunchTarget ?? g.InstallTarget} | dossier={g.InstallDir} | temps={g.PlaytimeMinutes} min");
            sb.AppendLine();
            sb.AppendLine($"=== APPLICATIONS ({Library.Apps.Count})");
            foreach (var a in Library.SortApps(Library.Apps, "name"))
                sb.AppendLine($"{a.Name} | {a.AppPath}");
            sb.AppendLine();
            sb.AppendLine($"=== DOCK : " + string.Join(", ", Library.Dock.Select(a => $"{a.Name} ({a.AppPath})")));
            sb.AppendLine("=== FENÊTRES OUVERTES");
            foreach (var (h, title) in WindowTracker.Enumerate())
            {
                var exe = WindowTracker.ProcessPath(h);
                var aumid = WindowTracker.AppUserModelId(h);
                sb.AppendLine($"{title} | exe={exe} | aumid={aumid} | appli={Library.FindApp(exe, aumid)?.Name ?? "(aucune)"}");
            }
            sb.AppendLine();
            sb.AppendLine($"=== BUREAUX VIRTUELS (version de Windows comprise : {VirtualDesktops.Available})");
            var shown = VirtualDesktops.Current();
            var all = WindowTracker.Enumerate(allDesktops: true).Select(w => VirtualDesktops.DesktopOf(w.hwnd)).ToList();
            foreach (var d in VirtualDesktops.List())
                sb.AppendLine($"{d.Index + 1}. {DeskMath.Name(d.Name, d.Index)}{(d.Id == shown ? " (affiché)" : "")} | fenêtres={all.Count(id => id == d.Id)}");
        }
        catch (Exception ex) { sb.AppendLine("ERREUR : " + ex); }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(reportPath))!);
        File.WriteAllText(reportPath, sb.ToString());
        Shutdown();
    }

    public void OpenGameMenu()
    {
        _gameMenu ??= new GameMenuWindow();
        _gameMenu.ShowMenu();
    }

    /// <summary>Déplie le dock en grand panneau (toutes les applis et les jeux).</summary>
    public void ExpandPanel(bool focusSearch) => _desktop?.Expand(focusSearch);

    public void OpenSettings()
    {
        SettingsWindow.Open();
    }

    public void RefreshWallpaper() => _desktop?.ReloadWallpaper();
    /// <summary>Paramètres ouverts : montre une image perso (ou, avec null, le fond de Windows) sans l'enregistrer.</summary>
    public void TryWallpaper(string? path) { if (_desktop != null) { _desktop.TryPicture = (path, true); _desktop.ReloadWallpaper(); } }
    /// <summary>Fin de l'essai : le fond enregistré revient.</summary>
    public void EndWallpaperTry() { if (_desktop is { TryPicture.on: true }) { _desktop.TryPicture = default; _desktop.ReloadWallpaper(); } }

    public void ShowWindowsTaskbarAndQuit() => Quit();

    /// <summary>Relance Nacre (après un changement de langue).</summary>
    public void Restart()
    {
        if (Environment.ProcessPath is string exe)
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "--relance") { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory });
        Quit();
    }

    public void Quit() => QuitNow(force: false);

    /// <param name="force">Windows s'éteint : on n'attend pas la fin d'une copie.</param>
    private void QuitNow(bool force)
    {
        if (_quitting || !force && WaitForFiles()) return;
        _quitting = true;
        try { Files.CloseAll(); } catch (Exception ex) { Log(ex); }
        try { WindowAnimations.Stop(); } catch (Exception ex) { Log(ex); } // d'abord : aucune fenêtre ne doit rester cachée
        try { _keys.Dispose(); _switcher?.Stop(); VirtualDesktops.Stop(); WindowSnap.Stop(); WindowFrames.Stop(); ClipboardHistory.Stop(); } catch (Exception ex) { Log(ex); }
        try { _libWatcher?.Dispose(); _edges.Stop(); } catch (Exception ex) { Log(ex); }
        try { Advanced.Stop(); FullScreen.Stop(); } catch (Exception ex) { Log(ex); }
        try { Tray.Dispose(); } catch (Exception ex) { Log(ex); }
        try { Taskbar.Restore(); } catch (Exception ex) { Log(ex); }
        try { _bar?.RemoveAppBar(); } catch (Exception ex) { Log(ex); }
        try { _desktop?.AllowClose(); } catch { }
        Guardian.Done(); // tout est remis : le gardien peut partir
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (Taskbar?.Hidden == true) { try { Taskbar.Restore(); } catch { } }
        _mutex?.Dispose();
        base.OnExit(e);
    }

    /// <summary>Copie de développement (lancée depuis un dossier « bin ») : ni démarrage avec Windows, ni mise à jour.</summary>
    internal static bool IsDevCopy => Environment.ProcessPath?.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase) == true;

    /// <param name="choice">Vrai quand l'utilisateur vient de choisir dans les paramètres de Nacre :
    /// son choix passe alors avant celui fait dans le Gestionnaire des tâches.</param>
    public static void SetStartWithWindows(bool on, bool choice = false)
    {
        // Une copie de développement (dossier « bin ») ne prend jamais la place de la version installée, même quand on
        // enregistre ses paramètres : sinon Windows lancerait la copie d'essai au démarrage
        if (IsDevCopy) return;
        using var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
        if (run == null) return;
        if (on) run.SetValue("Nacre", $"\"{Environment.ProcessPath}\"");
        else run.DeleteValue("Nacre", false);
        run.DeleteValue("MonBureau", false); // ancien nom

        // Les Windows récents ne lancent une entrée de « Run » que si elle est aussi marquée comme autorisée
        // ici (c'est l'interrupteur du Gestionnaire des tâches) : 1er octet pair = autorisé, impair = bloqué.
        bool blocked = false;
        try
        {
            using var ok = Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", true);
            ok.DeleteValue("MonBureau", false);
            if (!on) ok.DeleteValue("Nacre", false);
            // Au lancement, on ne revient pas sur un « Désactivé » choisi dans le Gestionnaire des tâches.
            else if (!choice && ok.GetValue("Nacre") is byte[] cur && cur.Length > 0) blocked = (cur[0] & 1) == 1;
            else ok.SetValue("Nacre", new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
        }
        catch (Exception ex) { Log(ex); }

        // Sur certains Windows (Insider 26300), l'Explorateur saute l'entrée « Run » de Nacre sans rien dire,
        // même marquée comme autorisée. Une tâche planifiée « à l'ouverture de session » le lance à coup sûr
        // (l'instance unique évite un double lancement quand les deux marchent).
        bool task = on && !blocked;
        string? exe = Environment.ProcessPath;
        Task.Run(() => SetLogonTask(task, exe));
    }

    const string LogonTaskName = "Nacre";

    static void SetLogonTask(bool on, string? exe)
    {
        string? xmlPath = null;
        try
        {
            string args;
            if (on && exe != null)
            {
                string user = System.Security.SecurityElement.Escape(
                    System.Security.Principal.WindowsIdentity.GetCurrent().Name) ?? "";
                string xml = $"""
                    <?xml version="1.0" encoding="UTF-16"?>
                    <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
                      <RegistrationInfo><Description>Lance Nacre à l'ouverture de session.</Description></RegistrationInfo>
                      <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{user}</UserId></LogonTrigger></Triggers>
                      <Principals><Principal id="Author"><UserId>{user}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
                      <Settings>
                        <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                        <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                        <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                        <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                        <Priority>4</Priority>
                      </Settings>
                      <Actions Context="Author"><Exec><Command>{System.Security.SecurityElement.Escape(exe)}</Command></Exec></Actions>
                    </Task>
                    """;
                xmlPath = Path.Combine(Path.GetTempPath(), "nacre-tache.xml");
                File.WriteAllText(xmlPath, xml, System.Text.Encoding.Unicode);
                args = $"/create /tn {LogonTaskName} /xml \"{xmlPath}\" /f";
            }
            else args = $"/delete /tn {LogonTaskName} /f";

            var psi = new System.Diagnostics.ProcessStartInfo("schtasks.exe", args)
            {
                CreateNoWindow = true, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
            using var p = System.Diagnostics.Process.Start(psi);
            p?.StandardOutput.ReadToEnd(); p?.StandardError.ReadToEnd();
            p?.WaitForExit(15000);
        }
        catch (Exception ex) { Log(ex); }
        finally { if (xmlPath != null) try { File.Delete(xmlPath); } catch { } }
    }

    public static void Log(Exception? ex)
    {
        if (ex == null) return;
        try
        {
            Directory.CreateDirectory(Settings.Folder);
            File.AppendAllText(Path.Combine(Settings.Folder, "erreurs.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch { }
    }
}
