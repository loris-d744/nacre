using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Nacre.Views;

namespace Nacre;

/// <summary>
/// Mode vitrine : <c>Nacre.exe --vitrine dossier</c>. Range les fenêtres ouvertes, photographie le vrai écran
/// (avec le vrai flou du verre) à chaque étape, puis remet tout comme avant et quitte.
/// Sert aux captures de la page du projet ; l'onglet « Général » des paramètres (clé Steam) n'est jamais montré.
/// </summary>
public partial class App
{
    /// <summary>
    /// <c>Nacre.exe --parametres dossier</c> : ouvre chaque onglet des paramètres (jamais « Jeux », qui contient la clé Steam)
    /// et enregistre une image de la fenêtre de Nacre seule, plus une image de la page entière ; rien n'est enregistré
    /// dans les réglages. Puis quitte.
    /// </summary>
    private async Task RunSettingsShotsAsync(string dir)
    {
        Directory.CreateDirectory(dir);
        await Task.Delay(6000);
        static void Save(FrameworkElement el, string file)
        {
            el.UpdateLayout();
            var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(el);
            int pw = (int)(el.ActualWidth * dpi.DpiScaleX), ph = (int)(el.ActualHeight * dpi.DpiScaleY);
            if (pw <= 0 || ph <= 0) return;
            var rtb = new RenderTargetBitmap(pw, ph, dpi.PixelsPerInchX, dpi.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);
            // Fond sombre de la fenêtre sous la page (sinon le texte blanc ne se voit pas)
            var dv = new System.Windows.Media.DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                var r = new Rect(0, 0, el.ActualWidth, el.ActualHeight);
                dc.DrawRectangle(new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1B, 0x1D, 0x24)), null, r);
                dc.DrawRectangle(new System.Windows.Media.VisualBrush(el), null, r);
            }
            rtb.Render(dv);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(file);
            enc.Save(fs);
        }
        static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var c = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
                if (c is T t) yield return t;
                foreach (var x in All<T>(c)) yield return x;
            }
        }
        var pages = new[] { ("Général", "1-general"), ("Ambiances", "2-ambiances"), ("Apparence", "3-apparence"), ("Dock et barre", "4-dock"), ("Bureau", "6-bureau"), ("Fenêtres", "9-fenetres"), ("Outils", "10-outils"), ("Île et notifications", "7-ile") }
            .Concat(Services.Advanced.All.Count > 0 ? new[] { ("Options avancées", "8-avancees") } : Array.Empty<(string, string)>());
        try
        {
            foreach (var (page, name) in pages)
            {
                var sw = SettingsWindow.Open(show: false, page: page);
                sw.Show();
                await Task.Delay(page == "Fenêtres" ? 2300 : 1500); // Fenêtres : l'aperçu des animations, fenêtre revenue à sa place
                Save((FrameworkElement)sw.Content, Path.Combine(dir, name + ".png"));
                var scroll = All<System.Windows.Controls.ScrollViewer>(sw).First(s => s.Content is System.Windows.Controls.Border);
                Save((FrameworkElement)scroll.Content, Path.Combine(dir, name + "-page.png"));
                if (page == "Dock et barre")
                {
                    // L'autre style, comme un clic sur sa vignette (aperçu seulement : « Fermer » revient comme avant)
                    var other = All<System.Windows.Controls.Button>(sw).First(b => b.Content is System.Windows.Controls.Border bd && bd.Child is System.Windows.Controls.DockPanel
                        && All<System.Windows.Controls.TextBlock>(bd).Any(t => t.Text == Services.L.T(BarWindow.IsBarMode ? "Dock" : "Barre")));
                    other.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    await Task.Delay(1500);
                    Save((FrameworkElement)sw.Content, Path.Combine(dir, "5-barre.png"));
                    Save((FrameworkElement)scroll.Content, Path.Combine(dir, "5-barre-page.png"));
                }
                sw.Close();
                await Task.Delay(800);
            }
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(dir, "erreur.txt"), ex.ToString()); }
        Quit();
    }

    private async Task RunShowcaseAsync(string dir)
    {
        Directory.CreateDirectory(dir);
        var minimized = new List<IntPtr>();
        var before = Settings.Widgets.Select(w => w.Id).ToHashSet();
        var demoDir = Path.Combine(Path.GetTempPath(), "Nacre-vitrine");
        List<string>? shelf = null;
        try
        {
            // Le bureau seul : les fenêtres sont réduites (et rouvertes à la fin)
            minimized = MinimizeAppWindows();
            _bar!.TestFreeze = true;
            _bar.Reveal(instant: true);
            await Task.Delay(9000);

            // Rien de personnel à l'écran : un morceau et des notifications de démonstration
            Services.NowPlaying.SetDemo("Lumière d'été", "Les Rêveurs");
            Services.Notifications.Demo = DemoNotifications();

            // Des widgets de démonstration, de formes et de tailles variées, si le bureau est vide (retirés à la fin)
            if (Settings.Widgets.Count == 0)
                foreach (var (type, w, h, x, y, data) in new (string, double, double, double, double, Dictionary<string, string>?)[]
                {
                    ("weather", 388, 184, 0.17, 0.42, new() { ["city"] = "Paris" }),
                    ("music", 210, 410, 0.07, 0.62, null),
                    ("calendar", 388, 388, 0.2, 0.75, null),
                    ("games", 660, 300, 0.8, 0.4, null),
                    ("system", 220, 400, 0.71, 0.75, null),
                    ("worldclock", 420, 184, 0.86, 0.64, null),
                    ("timer", 184, 184, 0.9, 0.85, null),
                })
                { _desktop!.TestAddWidget(type, w, h, new Point(x, y), data); await Task.Delay(300); }
            _desktop!.TestStopEditing();
            await Task.Delay(2500);
            Grab(dir, "1-bureau");

            // Les widgets en mode disposition : bords et coin à tirer
            _desktop.TestStartEditing();
            await Task.Delay(900);
            Grab(dir, "10-widgets-taille");
            _desktop.TestStopEditing();
            await Task.Delay(800);

            // Dynamic Island, avec des fichiers de démonstration sur l'étagère
            Directory.CreateDirectory(demoDir);
            foreach (var name in new[] { "Photo plage.jpg", "Rapport annuel.pdf", "Présentation.pptx" }) File.WriteAllText(Path.Combine(demoDir, name), "");
            shelf = Settings.IslandShelf.ToList();
            Settings.IslandShelf.Clear();
            Settings.IslandShelf.AddRange(Directory.GetFiles(demoDir));
            _island ??= new IslandWindow();
            _island.TestHold = true;
            _island.Open();
            await Task.Delay(1800);
            Grab(dir, "11-ile");
            _island.TestHold = false;
            _island.Close_();
            await Task.Delay(900);

            // Le volet des notifications
            OpenNotifications();
            await Task.Delay(1500);
            Grab(dir, "12-notifications");
            _notifs?.Close_();
            await Task.Delay(700);

            _bar.TestHoverDock();
            await Task.Delay(260);
            Grab(dir, "2-dock");
            await Task.Delay(800);

            foreach (var (kind, name) in new[] { ("sound", "3-son"), ("net", "4-reglages-rapides"), ("tray", "5-icones-cachees") })
            {
                _bar.TestOpenFlyout(kind);
                await Task.Delay(1500);
                Grab(dir, name);
                _bar.TestCloseFlyout();
                await Task.Delay(400);
            }

            ((System.Windows.Controls.RadioButton)_desktop.FindName("TabApps")).IsChecked = true;
            _desktop.Expand(focusSearch: false);
            await Task.Delay(1600);
            Grab(dir, "6-applis");
            ((System.Windows.Controls.RadioButton)_desktop.FindName("TabGames")).IsChecked = true;
            await Task.Delay(1600);
            Grab(dir, "7-jeux");
            _desktop.Collapse();
            await Task.Delay(1000);

            var sw = SettingsWindow.Open(show: false, customTab: true);
            sw.Show();
            await Task.Delay(1200);
            Grab(dir, "8-personnaliser");
            sw.Close();
            await Task.Delay(500);
            sw = SettingsWindow.Open(show: false, page: "Île et notifications");
            sw.Show();
            await Task.Delay(1200);
            Grab(dir, "13-parametres-ile");
            sw.Close();
            await Task.Delay(500);

            // Le style « Barre » façon Windows : disposition par défaut (météo à gauche) et un 2e mini-widget (système),
            // en aperçu seulement (rien n'est enregistré), puis le mode d'origine revient
            var themeBefore = Services.Theme.Current.Copy();
            try
            {
                var t = themeBefore.Copy();
                t.BarMode = "bar";
                var items = Services.BarLayout.Default();
                var weather = items.FirstOrDefault(i => i.Type == Services.BarTypes.Widget);
                if (weather != null) weather.Data["city"] = "Paris";
                var system = new Services.BarItem { Type = Services.BarTypes.Widget, Anchor = "left", Gap = 1, Span = 5 };
                system.Data["kind"] = "system";
                items.Insert(weather != null ? items.IndexOf(weather) + 1 : 0, system);
                _bar.PreviewItems = items;
                Services.Theme.Apply(t);
                _bar.RebuildBar();
                _bar.Reveal(instant: true);
                await Task.Delay(6000);
                Grab(dir, "14-barre");
            }
            finally
            {
                _bar.PreviewItems = null;
                Services.Theme.Apply(themeBefore);
                if (BarWindow.IsBarMode) _bar.RebuildBar();
                _bar.Reveal(instant: true);
                await Task.Delay(1500);
            }

            OpenGameMenu();
            await Task.Delay(3500);
            Grab(dir, "9-menu-jeux");
            _gameMenu!.HideMenu();
            await Task.Delay(800);
        }
        catch (Exception ex) { Log(ex); File.WriteAllText(Path.Combine(dir, "erreur.txt"), ex.ToString()); }
        finally
        {
            Services.NowPlaying.SetDemo(null, null);
            Services.Notifications.Demo = null;
            if (shelf != null) { Settings.IslandShelf.Clear(); Settings.IslandShelf.AddRange(shelf); Settings.Save(); }
            try { if (Directory.Exists(demoDir)) Directory.Delete(demoDir, true); } catch { }
            try { _desktop?.TestRemoveWidgets(Settings.Widgets.Where(w => !before.Contains(w.Id)).Select(w => w.Id).ToList()); } catch { }
            await Task.Delay(800);
            // Rouvertes de la plus basse à la plus haute : celle qui était devant revient devant
            for (int i = minimized.Count - 1; i >= 0; i--) { ShowWindow(minimized[i], 9 /* SW_RESTORE */); await Task.Delay(60); }
            Quit();
        }
    }

    /// <summary>
    /// <c>Nacre.exe --ambiances dossier [fond]</c> : photographie chaque ambiance en mode Dock et en mode Barre
    /// (bureau, île, notifications, fichiers). Essais en mémoire seulement : rien n'est enregistré dans les réglages. Puis quitte.
    /// </summary>
    private async Task RunAmbianceShotsAsync(string dir, string? only = null)
    {
        Directory.CreateDirectory(dir);
        var minimized = new List<IntPtr>();
        var before = Services.Theme.Current.Copy();
        var root = Path.Combine(Path.GetTempPath(), "nacre-ambiances-" + Environment.ProcessId);
        var files = Path.Combine(root, "Mes fichiers");
        try
        {
            minimized = MinimizeAppWindows();
            // Un faux dossier pour la fenêtre des fichiers (jamais les vrais)
            foreach (var d in new[] { "Musique", "Projets", "Vacances" }) Directory.CreateDirectory(Path.Combine(files, d));
            foreach (var f in new[] { "Liste de courses.txt", "Notes.txt", "Recette.txt" }) File.WriteAllText(Path.Combine(files, f), "Un exemple de texte.");
            _bar!.TestFreeze = true;
            _bar.Reveal(instant: true);
            await Task.Delay(7000);
            Services.NowPlaying.SetDemo("Lumière d'été", "Les Rêveurs");
            Services.Notifications.Demo = DemoNotifications();
            foreach (var a in Services.Styles.Ambiances.Where(x => only == null || x.Theme.Backdrop == only))
                foreach (var mode in new[] { "dock", "bar" })
                {
                    var t = Services.Styles.MergeTheme(a, before);
                    t.BarMode = mode;
                    Services.Theme.Apply(t);
                    _bar.RebuildBar();
                    _bar.Reveal(instant: true);
                    await Task.Delay(2500);
                    string name = $"{Services.Styles.Ambiances.ToList().IndexOf(a) + 1}-{(t.Backdrop.Length > 0 ? t.Backdrop : "nacre")}-{mode}";
                    Grab(dir, name);
                    _island ??= new IslandWindow();
                    _island.TestHold = true;
                    _island.Open();
                    OpenNotifications();
                    await Task.Delay(1800);
                    Grab(dir, name + "-volets");
                    _notifs?.Close_();
                    _island.TestHold = false;
                    _island.Close_();
                    await Task.Delay(1200);
                    Services.Files.Open(files, new[] { Path.Combine(files, "Notes.txt") }, newWindow: true);
                    await Task.Delay(1800);
                    Grab(dir, name + "-fichiers");
                    Services.Files.CloseAll();
                    await Task.Delay(500);
                }
        }
        catch (Exception ex) { Log(ex); File.WriteAllText(Path.Combine(dir, "erreur.txt"), ex.ToString()); }
        finally
        {
            Services.NowPlaying.SetDemo(null, null);
            Services.Notifications.Demo = null;
            Services.Theme.Apply(before);
            try { Services.Files.CloseAll(); Directory.Delete(root, true); } catch { }
            for (int i = minimized.Count - 1; i >= 0; i--) { ShowWindow(minimized[i], 9 /* SW_RESTORE */); await Task.Delay(60); }
            Quit();
        }
    }

    /// <summary>
    /// <c>Nacre.exe --menus dossier [fond]</c> : photographie les menus clic droit (bureau, fichier, vide d'un dossier, dock ou
    /// barre) dans chaque ambiance, en mode Dock et en mode Barre. Rien n'est enregistré dans les réglages. Puis quitte.
    /// </summary>
    private async Task RunMenuShotsAsync(string dir, string? only = null)
    {
        Directory.CreateDirectory(dir);
        var minimized = new List<IntPtr>();
        var before = Services.Theme.Current.Copy();
        var root = Path.Combine(Path.GetTempPath(), "nacre-menus-" + Environment.ProcessId);
        var files = Path.Combine(root, "Mes fichiers");
        async Task Shot(System.Windows.Controls.ContextMenu menu, string name, string? open = null, int wait = 700)
        {
            await Task.Delay(500);
            if (open != null && menu.Items.OfType<System.Windows.Controls.MenuItem>().FirstOrDefault(m => (m.Header as string) == T(open)) is { } sub)
            {
                sub.IsSubmenuOpen = true;
                await Task.Delay(wait);
            }
            if (!menu.IsOpen) name += "-REFERME";
            Grab(dir, name);
            menu.IsOpen = false;
            await Task.Delay(250);
        }
        try
        {
            minimized = MinimizeAppWindows();
            Directory.CreateDirectory(Path.Combine(files, "Projets"));
            foreach (var f in new[] { "Liste de courses.txt", "Notes.txt", "Recette.txt" }) File.WriteAllText(Path.Combine(files, f), "Un exemple de texte.");
            _bar!.TestFreeze = true;
            await Task.Delay(5000);
            foreach (var a in Services.Styles.Ambiances.Where(x => only == null || x.Theme.Backdrop == only))
                foreach (var mode in new[] { "dock", "bar" })
                {
                    var t = Services.Styles.MergeTheme(a, before);
                    t.BarMode = mode;
                    Services.Theme.Apply(t);
                    _bar.RebuildBar();
                    _bar.Reveal(instant: true);
                    await Task.Delay(2000);
                    string name = $"{Services.Styles.Ambiances.ToList().IndexOf(a) + 1}-{(t.Backdrop.Length > 0 ? t.Backdrop : "nacre")}-{mode}";
                    var menu = _desktop!.BuildMenu();
                    menu.Show(_desktop, new Rect(500, 250, 1, 1));
                    await Shot(menu, name + "-bureau", "Ambiance");
                    menu = _bar.TestMenu();
                    await Shot(menu, name + "-appli");
                    Services.Files.Open(files, new[] { Path.Combine(files, "Notes.txt") }, newWindow: true);
                    await Task.Delay(1500);
                    if (Windows.OfType<FilesWindow>().LastOrDefault() is { } w)
                    {
                        await Shot(w.TestMenu(false), name + "-fichier", "Autres applis", 4000);
                        await Shot(w.TestMenu(false), name + "-avec", "Ouvrir avec", 1500);
                        await Shot(w.TestMenu(true), name + "-vide", "Nouveau", 1500);
                    }
                    Services.Files.CloseAll();
                    await Task.Delay(400);
                }
        }
        catch (Exception ex) { Log(ex); File.WriteAllText(Path.Combine(dir, "erreur.txt"), ex.ToString()); }
        finally
        {
            Services.Theme.Apply(before);
            try { Services.Files.CloseAll(); Directory.Delete(root, true); } catch { }
            for (int i = minimized.Count - 1; i >= 0; i--) { ShowWindow(minimized[i], 9 /* SW_RESTORE */); await Task.Delay(60); }
            Quit();
        }
    }

    /// <summary>Des notifications inventées pour les captures (jamais les vraies).</summary>
    private static List<Services.NotificationItem> DemoNotifications()
    {
        var now = DateTime.Now;
        Services.NotificationItem N(string key, string app, string title, string body, int minutes, string glyph) =>
            new() { Key = "demo:" + key, App = app, Title = title, Body = body, Time = now.AddMinutes(-minutes), Glyph = glyph };
        return new()
        {
            N("1", "Nacre", "Nouveau jeu installé", "Hollow Knight est prêt à jouer.", 1, "\uE7FC"),
            N("2", "Nacre", "C'est l'heure !", "Le minuteur de 25 min est terminé.", 14, "\uE916"),
            N("3", "Steam", "Téléchargement terminé", "Ton jeu est à jour.", 38, "\uE896"),
            N("4", "Calendrier", "Rendez-vous demain", "Dentiste à 10:00", 75, "\uE787"),
            N("5", "Courrier", "Nouveau message", "Ta commande a été expédiée.", 130, "\uE715"),
        };
    }

    /// <summary>Réduit les fenêtres d'applis visibles (dans l'ordre où elles sont empilées, la plus haute d'abord).</summary>
    private static List<IntPtr> MinimizeAppWindows()
    {
        var list = new List<IntPtr>();
        uint own = (uint)Environment.ProcessId;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || IsIconic(h) || GetWindowTextLength(h) == 0 || GetWindow(h, 4 /* GW_OWNER */) != IntPtr.Zero) return true;
            long ex = GetWindowLongPtr(h, -20).ToInt64();
            if ((ex & 0x80 /* TOOLWINDOW */) != 0 && (ex & 0x40000 /* APPWINDOW */) == 0) return true;
            if (DwmGetWindowAttribute(h, 14 /* CLOAKED */, out int cloaked, 4) == 0 && cloaked != 0) return true;
            GetWindowThreadProcessId(h, out uint pid);
            if (pid == own) return true;
            list.Add(h);
            return true;
        }, IntPtr.Zero);
        foreach (var h in list) ShowWindow(h, 6 /* SW_MINIMIZE */);
        return list;
    }

    /// <summary>Photographie l'écran principal tel qu'on le voit (le verre flouté par Windows compris).</summary>
    private static void Grab(string dir, string name)
    {
        int w = GetSystemMetrics(0), h = GetSystemMetrics(1);
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), bmp = CreateCompatibleBitmap(screen, w, h);
        try
        {
            var old = SelectObject(mem, bmp);
            BitBlt(mem, 0, 0, w, h, screen, 0, 0, 0x00CC0020 | 0x40000000 /* SRCCOPY | CAPTUREBLT */);
            SelectObject(mem, old);
            var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(src));
            using var fs = File.Create(Path.Combine(dir, name + ".png"));
            enc.Save(fs);
        }
        finally { DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen); }
    }

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int i);
    private delegate bool EnumProc(IntPtr h, IntPtr p);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc f, IntPtr p);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
}

public partial class App
{
    /// <summary>Mode <c>--tests fichier</c> : écrit PASS / FAIL par test puis TOTAL x/y, sans fenêtre ni réglages touchés.</summary>
    private void RunSelfTests(string reportPath)
    {
        var lines = new List<string>();
        int ok = 0, n = 0;
        try
        {
            foreach (var (name, pass, detail) in Services.SelfTests.Run())
            {
                n++;
                if (pass) ok++;
                lines.Add(pass ? "PASS " + name : $"FAIL {name} : {detail}");
            }
        }
        catch (Exception ex) { lines.Add("FAIL (exécution) : " + ex.Message); }
        lines.Add($"TOTAL {ok}/{n}");
        File.WriteAllLines(reportPath, lines);
        Shutdown(ok == n ? 0 : 1);
    }
}
