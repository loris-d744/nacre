using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Nacre.Models;
using Nacre.Services;
using static Nacre.Native.NativeMethods;

namespace Nacre.Views;

/// <summary>
/// Le dock, à la place de la barre des tâches : les applis épinglées, puis les applis ouvertes,
/// puis la flèche qui déplie le panneau. C'est une « AppBar » Windows : les fenêtres agrandies
/// s'arrêtent au-dessus.
/// </summary>
public partial class BarWindow : Window
{
    public const double DockBottom = 12;
    /// <summary>Taille des icônes, choisie dans l'onglet « Personnaliser » (58 par défaut).</summary>
    public static double IconSize => Math.Clamp(Theme.Current.DockIcon, 40, 80);
    public static double DockSlot => IconSize + 18;
    public static double DockHeight => IconSize + 38;
    /// <summary>Place réservée en bas de l'écran (les fenêtres agrandies s'arrêtent au-dessus).</summary>
    public static double Reserve => AutoHide ? 0 : Band + (IsBarMode ? BarGap : 0);
    /// <summary>Mode Barre : un petit espace entre la barre et les fenêtres agrandies, pour bien les séparer.</summary>
    private const double BarGap = 6;
    /// <summary>Hauteur de la bande du dock (sa fenêtre), qu'elle soit réservée ou non. En mode Barre : la barre et sa marge.</summary>
    public static double Band => IsBarMode ? BarBand : DockHeight + DockBottom + 10;
    /// <summary>Place que la barre ou le dock prend en bas de l'écran sans être réservée (masquage auto) : à laisser libre en bas. 0 si la barre est en haut.</summary>
    public static double ClearBottom => Reserve > 0 || (IsBarMode && BarOnTop) ? 0 : Band;
    /// <summary>Pareil en haut : la barre en haut sans être réservée (masquage auto).</summary>
    public static double ClearTop => Reserve > 0 || !(IsBarMode && BarOnTop) ? 0 : Band;
    /// <summary>Marge au-dessus du dock, dans la fenêtre, pour le grossissement et le rebond des icônes.</summary>
    private const double Headroom = 40;

    private readonly ObservableCollection<DockEntry> _pinned = new();
    private readonly ObservableCollection<DockEntry> _running = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly Dictionary<IntPtr, (string key, AppItem? app, string? exe, string? aumid)> _windowInfo = new();
    private IntPtr _hwnd;
    private int _callbackMsg;
    private bool _registered;
    private IntPtr _lastForeground;
    private bool _ready;

    private Library Lib => App.Current.Library;

    public BarWindow()
    {
        InitializeComponent();
        ExpandButton.ContextMenu = BuildAppsMenu();
        // Clic droit sur un endroit libre de la barre : le même menu (avec « Modifier la barre »), là où est la souris
        var barMenu = BuildAppsMenu();
        barMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        BarRoot.ContextMenu = barMenu;
        PinnedList.ItemsSource = _pinned;
        RunningList.ItemsSource = _running;
        SourceInitialized += OnSourceInitialized;
        foreach (var s in new[] { LeftShadow, RightShadow, ShellShadow, BarShadow }) Glass.HollowShadow(s);
        BuildCorners();
        DesksHost.Content = _elements.Create(BarTypes.Desktops, IconSize);
        Desks.Changed += () => { DesksHost.Visibility = ShowDesksButton ? Visibility.Visible : Visibility.Collapsed; if (!IsBarMode) ResizeShell(); };
        InitAutoHide();
        ApplyTheme();
        Theme.Changed += ApplyTheme;
        FullScreen.Changed += OnFullScreen;
        // Nouvelle résolution ou nouvelle mise à l'échelle : le dock et les petits docks se replacent
        Screens.OnResize(Dispatcher, () => { if (_hwnd != IntPtr.Zero) SetAppBarPos(); ApplyTheme(); });
        // La liste des applis vient d'arriver (ou a changé) : on reconnaît à nouveau chaque fenêtre
        Lib.Changed += () => Dispatcher.BeginInvoke(() => { _windowInfo.Clear(); RefreshDock(); });
        _timer.Tick += (_, _) => RefreshDock();
        _timer.Start();
        Loaded += (_, _) =>
        {
            RefreshDock();
            Shell.Width = _targetWidth = TargetWidth();
            _ready = true;
        };
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        var ex = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr((ex | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW));
        HwndSource.FromHwnd(_hwnd).AddHook(WndProc);
        RegisterAppBar();
    }

    // ------------------------------------------------------------ onglet « Personnaliser »

    private double _lastReserve;
    private string _lastPlace = "";
    /// <summary>Ce qui décide de la place réservée et de la fenêtre : s'il change, l'AppBar se replace.</summary>
    private static string PlaceKey => $"{Reserve}|{Band}|{IsBarMode}|{BarOnTop}";

    /// <summary>Taille des icônes et arrondi : le dock se redessine (et sa largeur suit, avec le ressort).</summary>
    private void ApplyTheme()
    {
        Resources["DockIconSize"] = IconSize;
        Resources["DockSlotSize"] = DockSlot;
        Resources["DockButtonHeight"] = IconSize + 26;
        Shell.Height = DockHeight;
        OverviewButton.Visibility = ShowOverviewButton ? Visibility.Visible : Visibility.Collapsed;
        DesksHost.Visibility = ShowDesksButton ? Visibility.Visible : Visibility.Collapsed;
        ShellShadow.CornerRadius = new CornerRadius(30 * Glass.Roundness);
        ApplyCornerTheme();
        // Dock ou barre : l'un ou l'autre s'affiche (les réglages des deux restent gardés)
        ApplyBarTheme();
        // La place réservée ne change que si la taille, le style ou la position changent (les fenêtres se replacent alors)
        if (_hwnd != IntPtr.Zero && (Math.Abs(Reserve - _lastReserve) > 0.5 || PlaceKey != _lastPlace))
        {
            bool moved = PlaceKey != _lastPlace;
            SetAppBarPos();
            // Style, position ou taille changés : la barre (ou le dock) revient tout de suite à sa nouvelle place
            if (moved) Reveal(instant: true);
        }
        _targetWidth = -1;
        if (IsLoaded) ResizeShell();
    }

    // ------------------------------------------------------------ AppBar

    private void RegisterAppBar()
    {
        _callbackMsg = RegisterWindowMessage("Nacre.AppBar");
        var abd = NewAbd();
        abd.uCallbackMessage = _callbackMsg;
        SHAppBarMessage(ABM_NEW, ref abd);
        _registered = true;
        SetAppBarPos();
    }

    private APPBARDATA NewAbd() => new() { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = _hwnd };

    private void SetAppBarPos()
    {
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
        _lastReserve = Reserve;
        int reserve = (int)Math.Round(Reserve * scale);
        // Mode Barre : la fenêtre garde juste la place de l'ombre ; en haut de l'écran si la barre y est
        bool top = IsBarMode && BarOnTop;
        int winH = (int)Math.Round((Band + (IsBarMode ? BarShadowRoom : Headroom)) * scale);
        int sw = GetSystemMetrics(SM_CXSCREEN), sh = GetSystemMetrics(SM_CYSCREEN);
        var abd = NewAbd();
        abd.uEdge = top ? ABE_TOP : ABE_BOTTOM;
        abd.rc = top ? new RECT { Left = 0, Top = 0, Right = sw, Bottom = reserve } : new RECT { Left = 0, Top = sh - reserve, Right = sw, Bottom = sh };
        SHAppBarMessage(ABM_QUERYPOS, ref abd);
        if (top) abd.rc.Bottom = abd.rc.Top + reserve;
        else abd.rc.Top = abd.rc.Bottom - reserve;
        SHAppBarMessage(ABM_SETPOS, ref abd);
        _lastPlace = PlaceKey;
        if (top) { MoveWindow(_hwnd, 0, abd.rc.Top, sw, winH, true); return; }
        // La fenêtre est centrée (zone utile de l'écran ultra-large) et dépasse un peu vers le haut :
        // cette marge est transparente, donc les clics la traversent.
        // Toute la largeur : le dock reste centré, les petits docks peuvent aller plus loin sur les côtés
        MoveWindow(_hwnd, 0, abd.rc.Bottom - winH, sw, winH, true);
    }

    public void RemoveAppBar()
    {
        if (!_registered) return;
        var abd = NewAbd();
        SHAppBarMessage(ABM_REMOVE, ref abd);
        _registered = false;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == _callbackMsg && _callbackMsg != 0)
        {
            switch (wParam.ToInt32())
            {
                case ABN_POSCHANGED:
                    SetAppBarPos();
                    break;
                case ABN_FULLSCREENAPP:
                    FullScreen.Check(); // Windows prévient : on vérifie tout de suite
                    break;
            }
        }
        return IntPtr.Zero;
    }

    /// <summary>Un jeu ou une vidéo passe en plein écran sur l'écran du dock : le dock passe derrière, puis revient devant.</summary>
    private void OnFullScreen()
    {
        bool full = FullScreen.OnPrimary;
        if (Topmost == !full) return;
        Topmost = !full;
        if (full) SetWindowPos(_hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        else PutInFront(_hwnd);
        Glass.SyncFloating(restack: true); // le flou suit tout de suite : il restait jusqu'à une seconde sur la vidéo
    }

    /// <summary>
    /// Sécurité : hors plein écran, le dock ou la barre doit être devant les fenêtres. Si Windows (ou une autre appli) l'a
    /// laissé derrière, il revient tout seul au lieu de rester invisible. Ne fait que lire un état tant que tout va bien.
    /// </summary>
    private void KeepInFront()
    {
        if (_hwnd == IntPtr.Zero || FullScreen.OnPrimary) return;
        if ((GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64() & 0x8 /* WS_EX_TOPMOST */) != 0) return;
        Topmost = true;
        PutInFront(_hwnd);
        Glass.SyncFloating(restack: true);
    }

    // ------------------------------------------------------------ contenu : épinglées + ouvertes

    private void RefreshDock()
    {
        var fg = GetForegroundWindow();
        GetWindowThreadProcessId(fg, out uint fgPid);
        if (fgPid != (uint)Environment.ProcessId || WindowTracker.IsOwn(fg)) _lastForeground = fg;

        // 1. Applis épinglées, dans l'ordre du dock
        var dock = Lib.Dock;
        if (!dock.Select(a => a.Id).SequenceEqual(_pinned.Select(p => p.Key)))
        {
            var old = _pinned.ToDictionary(p => p.Key);
            _pinned.Clear();
            foreach (var a in dock)
                _pinned.Add(old.TryGetValue(a.Id, out var e) ? e : new DockEntry { Key = a.Id, App = a, Pinned = true, Name = a.Name, Icon = a.Icon, IsNew = _ready });
        }
        foreach (var p in _pinned) { p.Windows.Clear(); if (p.App?.Icon != null) p.Icon = p.App.Icon; }

        // 2. Fenêtres ouvertes, regroupées par appli
        var windows = WindowTracker.Enumerate();
        var alive = windows.Select(w => w.hwnd).ToHashSet();
        foreach (var gone in _windowInfo.Keys.Where(h => !alive.Contains(h)).ToList()) { _windowInfo.Remove(gone); WindowTracker.Forget(gone); }
        var groups = new List<(string key, AppItem? app, string? exe, string? aumid, List<(IntPtr h, string title)> wins)>();
        foreach (var (h, title) in windows)
        {
            if (!_windowInfo.TryGetValue(h, out var info))
            {
                var exe = WindowTracker.ProcessPath(h);
                var aumid = WindowTracker.AppUserModelId(h);
                var app = Lib.FindApp(exe, aumid);
                info = (app?.Id ?? (!string.IsNullOrEmpty(aumid) ? "aumid:" + aumid.ToLowerInvariant() : exe != null ? "exe:" + exe.ToLowerInvariant() : "hwnd:" + h), app, exe, aumid);
                if (app != null || Lib.AllApps.Count > 0) _windowInfo[h] = info; // pas de mémoire tant que la liste n'est pas chargée
            }
            var g = groups.FirstOrDefault(x => x.key == info.key);
            if (g.key == null) groups.Add((info.key, info.app, info.exe, info.aumid, new() { (h, title) }));
            else g.wins.Add((h, title));
        }

        var runningKeys = new HashSet<string>();
        foreach (var g in groups)
        {
            var entry = _pinned.FirstOrDefault(p => p.Key == g.key) ?? _running.FirstOrDefault(r => r.Key == g.key);
            if (entry == null)
            {
                entry = new DockEntry
                {
                    Key = g.key, App = g.app, Name = g.app?.Name ?? AppNameOf(g.exe, g.wins[0].title),
                    Icon = g.app?.Icon
                        ?? (string.IsNullOrEmpty(g.aumid) ? null : Native.ShellIcons.FromAppsFolder(g.aumid)) // appli du Store : sa vraie icône
                        ?? WindowTracker.GetIcon(g.wins[0].h),
                    IsNew = _ready,
                };
                _running.Add(entry);
            }
            if (!entry.Pinned) runningKeys.Add(entry.Key);
            entry.Windows.Clear();
            entry.Windows.AddRange(g.wins.Select(w => w.h));
            entry.ExePath = g.exe;
            entry.Aumid = g.aumid;
            entry.App ??= g.app;
        }
        foreach (var e in _pinned.Concat(_running))
        {
            e.IsRunning = e.Windows.Count > 0;
            e.IsActive = e.Windows.Contains(_lastForeground) && !WindowTracker.IsMinimized(_lastForeground);
        }

        // 3. Les applis fermées quittent le dock (en rétrécissant)
        foreach (var gone in _running.Where(r => !runningKeys.Contains(r.Key)).ToList()) RemoveEntry(gone);

        RunningSep.Visibility = _running.Any(r => !_removing.Contains(r)) ? Visibility.Visible : Visibility.Collapsed;
        if (IsBarMode) LayoutBar();
        else ResizeShell();
    }

    private static string AppNameOf(string? exe, string title)
    {
        // Les applis du Store s'affichent dans « ApplicationFrameHost » : le titre de la fenêtre est leur vrai nom
        if (exe != null && !exe.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var desc = FileVersionInfo.GetVersionInfo(exe).FileDescription;
                if (!string.IsNullOrWhiteSpace(desc)) return desc.Trim();
            }
            catch { }
            return Path.GetFileNameWithoutExtension(exe);
        }
        return title;
    }

    // ------------------------------------------------------------ largeur du dock, à ressort

    private readonly HashSet<DockEntry> _removing = new();
    private double _targetWidth;

    /// <summary>Le bouton de la vue d'ensemble, à côté de la flèche des applis.</summary>
    private static bool ShowOverviewButton => Theme.Current is { Overview: true, OverviewButton: true };
    /// <summary>Les points des bureaux virtuels, juste avant ce bouton.</summary>
    private static bool ShowDesksButton => Theme.Current.DesktopsButton && Desks.Enabled;

    private double TargetWidth()
    {
        int running = _running.Count(r => !_removing.Contains(r));
        double w = 24 + _pinned.Count * DockSlot + (running > 0 ? 17 + running * DockSlot : 0) + 17 + DockSlot + (ShowOverviewButton ? DockSlot : 0) + (ShowDesksButton ? BarElements.DesksWidth(IconSize) : 0);
        return w;
    }

    private double _fit = 1;

    /// <summary>
    /// Beaucoup d'applis ouvertes sur un écran étroit : plutôt que de passer sous les petits docks,
    /// le dock se réduit d'un bloc (icônes plus petites) pour tenir dans la place libre.
    /// </summary>
    private void FitShell(double w)
    {
        double room = ActualWidth > 0 ? ActualWidth - 2 * CornerReserve - 16 : double.MaxValue;
        double fit = w > room ? Math.Max(0.45, room / w) : 1;
        if (Math.Abs(fit - _fit) < 0.01) return;
        _fit = fit;
        Shell.LayoutTransform = fit < 1 ? new ScaleTransform(fit, fit) : null;
    }

    private void ResizeShell()
    {
        double w = TargetWidth();
        FitShell(w);
        if (Math.Abs(w - _targetWidth) < 0.5) return;
        _targetWidth = w;
        if (!_ready) { Shell.Width = w; return; }
        // Comme sur macOS : le dock s'allonge ou se resserre avec un léger rebond
        Motion.Run(Shell, WidthProperty, Motion.Grow, w);
    }

    private void RemoveEntry(DockEntry e)
    {
        if (!_removing.Add(e)) return;
        if (RunningList.ItemContainerGenerator.ContainerFromItem(e) is FrameworkElement c)
        {
            Motion.Run(c, WidthProperty, Motion.Exit, 0, from: DockSlot, then: () => { _running.Remove(e); _removing.Remove(e); });
            Motion.Run(c, OpacityProperty, Motion.FadeFast, 0);
        }
        else { _running.Remove(e); _removing.Remove(e); }
    }

    /// <summary>Une appli qui s'ouvre arrive avec un petit rebond.</summary>
    private void DockIcon_Loaded(object sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is not DockEntry entry || !entry.IsNew) return;
        entry.IsNew = false;
        if (IsBarMode) return; // dans la barre, pas de rebond (l'icône sortirait de la barre)
        if (DockFx.Transforms(sender) is not var (scale, _)) return;
        Motion.Scale(scale, Motion.Pop, 1, from: 0.2);
        Motion.Run((UIElement)sender, OpacityProperty, Motion.Fade, 1, from: 0);
    }

    // ------------------------------------------------------------ clics

    private static DockEntry? EntryOf(object sender) => (sender as FrameworkElement)?.DataContext as DockEntry;

    /// <summary>La place d'un élément à l'écran, en pixels (transformations comprises : loupe, dock qui glisse).</summary>
    private static Rect? IconScreenRect(FrameworkElement? el)
    {
        if (el == null || !el.IsVisible || el.ActualWidth < 1 || PresentationSource.FromVisual(el) == null) return null;
        return new Rect(el.PointToScreen(new Point(0, 0)), el.PointToScreen(new Point(el.ActualWidth, el.ActualHeight)));
    }

    /// <summary>
    /// L'icône d'une fenêtre dans le dock ou la barre, en pixels : là où elle va quand on la réduit
    /// (<see cref="WindowAnimations"/>). Le premier élément rencontré qui porte son entrée est l'icône entière.
    /// </summary>
    public Rect? IconRectOf(IntPtr h)
    {
        if (!IsVisible) return null;
        FrameworkElement? found = null;
        Walk(this);
        return IconScreenRect(found);

        void Walk(DependencyObject o)
        {
            for (int i = 0, n = VisualTreeHelper.GetChildrenCount(o); i < n && found == null; i++)
            {
                var child = VisualTreeHelper.GetChild(o, i);
                if (child is FrameworkElement { DataContext: DockEntry d } fe && d.Windows.Contains(h) && fe.IsVisible && fe.ActualWidth > 0) { found = fe; return; }
                Walk(child);
            }
        }
    }

    private DockPreview? _preview;

    private void DockIcon_MouseEnter(object sender, MouseEventArgs e)
    {
        // Dans la barre, pas de loupe : l'icône sortirait de la barre
        if (!IsBarMode) DockFx.Magnify(sender, Theme.Current.Magnify);
        if (!Theme.Current.DockPreviews || EntryOf(sender) is not DockEntry d || sender is not FrameworkElement el) return;
        Rect r;
        try { r = new Rect(el.PointToScreen(new Point(0, 0)), el.PointToScreen(new Point(el.ActualWidth, el.ActualHeight))); }
        catch { return; }
        // L'aperçu montre déjà le titre : pas de bulle en plus
        ToolTipService.SetIsEnabled(el, d.Windows.Count == 0);
        _preview ??= new DockPreview();
        _preview.Hover(d.Windows.ToList(), r);
    }

    private void DockIcon_MouseLeave(object sender, MouseEventArgs e)
    {
        DockFx.Magnify(sender, 1.0);
        _preview?.Leave();
    }

    private void DockIcon_Click(object sender, RoutedEventArgs e)
    {
        _preview?.Close_();
        if (EntryOf(sender) is not DockEntry d) return;
        if (d.Windows.Count == 0)
        {
            // Pas ouverte : on la lance (l'icône saute, comme sur macOS)
            if (!IsBarMode) DockFx.Bounce(sender);
            if (IconScreenRect(sender as FrameworkElement) is Rect icon) WindowAnimations.Launched(icon); // option « Jaillir de l'icône »
            LaunchNew(d);
            return;
        }
        // Ouverte : premier plan, ou réduite si elle y est déjà
        bool front = d.Windows.Contains(_lastForeground) && !WindowTracker.IsMinimized(_lastForeground);
        if (front)
        {
            foreach (var h in d.Windows) WindowTracker.Minimize(h);
            return;
        }
        foreach (var h in d.Windows.Where(WindowTracker.IsMinimized)) { WindowAnimations.Restoring(h); ShowWindow(h, SW_RESTORE); }
        SetForegroundWindow(d.Windows[^1]);
        _lastForeground = d.Windows[^1];
    }

    private DockEntry? _middleDown;

    private void DockIcon_MiddleDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return;
        _middleDown = EntryOf(sender);
        e.Handled = true;
    }

    /// <summary>Clic molette : ferme l'appli (toutes ses fenêtres).</summary>
    private void DockIcon_MiddleUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return;
        if (EntryOf(sender) is DockEntry d && d == _middleDown)
            foreach (var h in d.Windows.ToList()) WindowTracker.Close(h);
        _middleDown = null;
        e.Handled = true;
    }

    private static void LaunchNew(DockEntry d)
    {
        try
        {
            if (d.App != null) { App.Current.Library.Launch(d.App); return; }
            if (Files.On && (Files.IsExplorer(d.Aumid) || Files.IsExplorer(d.ExePath))) { Files.Open(newWindow: true); return; }
            if (!string.IsNullOrEmpty(d.Aumid)) { Process.Start("explorer.exe", @"shell:AppsFolder\" + d.Aumid); return; }
            if (d.ExePath != null) Process.Start(new ProcessStartInfo(d.ExePath) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(d.ExePath) });
        }
        catch (Exception ex) { App.Log(ex); }
    }

    // ------------------------------------------------------------ clic droit : menu complet

    private void DockIcon_MenuOpening(object sender, ContextMenuEventArgs e)
    {
        _preview?.Close_();
        if (sender is not FrameworkElement el || EntryOf(sender) is not DockEntry d || el.ContextMenu is not ContextMenu menu) return;
        menu.Items.Clear();
        foreach (var item in BuildMenu(d)) menu.Items.Add(item);
        // Au-dessus de l'icône grossie par la loupe : sinon le bas du menu passe sous le dock et ne se clique pas
        double icon = TryFindResource("DockIconSize") is double sz ? sz : 48;
        menu.VerticalOffset = IsBarMode ? 0 : -(icon * (Math.Max(1.18, Theme.Current.Magnify) - 1) + 6);
        if (IsBarMode) menu.Placement = BarOnTop ? System.Windows.Controls.Primitives.PlacementMode.Bottom : System.Windows.Controls.Primitives.PlacementMode.Top;
    }

    private IEnumerable<Control> BuildMenu(DockEntry d)
    {
        MenuItem Item(string header, string glyph, Action action, bool enabled = true)
        {
            var m = new MenuItem
            {
                Header = header, IsEnabled = enabled,
                Icon = new TextBlock { Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 14, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center },
            };
            m.Click += (_, _) =>
            {
                try { action(); }
                catch (Exception ex) { App.Log(ex); }
            };
            return m;
        }

        var app = d.App;
        var wins = d.Windows.ToList();
        yield return Item(wins.Count > 0 ? T("Nouvelle fenêtre de {0}", MenuMath.Plain(d.Name)) : T("Ouvrir {0}", MenuMath.Plain(d.Name)), "", () => LaunchNew(d));
        if (app != null)
        {
            bool docked = Lib.InDock(app);
            yield return Item(docked ? "Retirer du dock" : "Épingler au dock", docked ? "" : "", () => Lib.SetInDock(app, !docked));
            if (docked)
            {
                yield return Item("Déplacer vers la gauche", "", () => Lib.MoveInDock(app, -1));
                yield return Item("Déplacer vers la droite", "", () => Lib.MoveInDock(app, 1));
            }
            yield return Item(app.IsHome ? "Retirer de Mes applis" : "Ajouter à Mes applis", app.IsHome ? "" : "", () => Lib.SetHome(app, !app.IsHome));
        }
        var exe = d.ExePath ?? (app != null ? KnownFolders.Resolve(app.AppPath) : null);
        if (exe != null && File.Exists(exe))
            yield return Item("Ouvrir l'emplacement du fichier", "", () => Files.Reveal(exe));
        if (wins.Count == 0) yield break;

        yield return new Separator();
        bool anyMin = wins.Any(WindowTracker.IsMinimized), anyMax = wins.Any(WindowTracker.IsMaximized), allMin = wins.All(WindowTracker.IsMinimized);
        yield return Item("Restaurer", "", () => wins.ForEach(WindowTracker.Restore), anyMin || anyMax);
        yield return Item("Réduire", "", () => wins.ForEach(WindowTracker.Minimize), !allMin);
        yield return Item("Agrandir", "", () => wins.ForEach(WindowTracker.Maximize), wins.Any(w => !WindowTracker.IsMaximized(w)));
        yield return new Separator();
        yield return Item(wins.Count > 1 ? T("Fermer les {0} fenêtres", wins.Count) : T("Fermer la fenêtre"), "", () => wins.ForEach(WindowTracker.Close));
        if (WindowTracker.CanKill(wins))
            yield return Item("Terminer la tâche", "", () => WindowTracker.Kill(wins));
    }

    // ------------------------------------------------------------ dépliage (le panneau est dessiné par le bureau)

    private void Expand_Click(object sender, RoutedEventArgs e) => App.Current.ExpandPanel(focusSearch: false);

    private void Overview_Click(object sender, RoutedEventArgs e)
    {
        _preview?.Close_();
        App.Current.ToggleOverview();
    }

    /// <summary>Le nom et l'icône de l'appli d'une fenêtre, tels que le dock les montre (null : pas encore dans le dock).</summary>
    internal (string name, ImageSource? icon)? FaceOf(IntPtr hwnd) =>
        _pinned.Concat(_running).FirstOrDefault(d => d.Windows.Contains(hwnd)) is { } d ? (d.Name, d.Icon) : null;

    /// <summary>Rectangle du dock à l'écran, en pixels. En mode Barre : la place d'où part le panneau des applis (au-dessus de la barre).</summary>
    public Rect DockScreenRect()
    {
        if (IsBarMode) return PanelOrigin();
        var tl = Shell.PointToScreen(new Point(0, 0));
        var br = Shell.PointToScreen(new Point(Shell.ActualWidth, Shell.ActualHeight));
        return new Rect(tl, br);
    }

    /// <summary>Le dock s'efface pendant que le bureau le déplie en panneau, puis revient.</summary>
    public void SetDockVisible(bool visible, int ms = 140)
    {
        ShellGlass.Suspended = !visible;
        Shell.IsHitTestVisible = visible;
        Motion.Run(Shell, OpacityProperty, Motion.Fade with { Ms = ms }, visible ? 1 : 0);
    }

    /// <summary>
    /// Le menu clic droit du bouton « applis et jeux » : construit ici, une seule fois, pour le dock et pour la barre.
    /// </summary>
    internal ContextMenu BuildAppsMenu()
    {
        var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
        menu.Add("Afficher le bureau", "\uE7F4", WindowTracker.MinimizeAll);
        menu.Add("Menu jeux", "\uE7FC", () => App.Current.OpenGameMenu());
        var all = menu.Add("Vue d'ensemble des fenêtres", "\uE7C4", () => App.Current.ToggleOverview());
        menu.Items.Add(new Separator());
        // Seulement en mode Barre (le dock n'a pas de disposition à modifier)
        var edit = menu.Add("Modifier la barre", "\uE70F", () => BarEditor.Open(this));
        menu.Opened += (_, _) => { edit.Visibility = IsBarMode && !BarEditor.IsOpen ? Visibility.Visible : Visibility.Collapsed; all.Visibility = Theme.Current.Overview ? Visibility.Visible : Visibility.Collapsed; };
        menu.Add("Paramètres de Nacre", "\uE713", () => App.Current.OpenSettings());
        menu.Add("Actualiser les applis et les jeux", "\uE72C", () => _ = App.Current.Library.LoadAsync());
        menu.Add("Gestionnaire des tâches", "\uE9D9", () => Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true }));
        menu.Items.Add(new Separator());
        menu.Add("Quitter Nacre (remettre le bureau Windows)", "\uE7E8", () => App.Current.Quit());
        return menu;
    }

    // ------------------------------------------------------------ mode test (--capture)

    /// <summary>Captures (<c>--menus</c>) : le menu d'une appli du dock ou de la barre, au milieu.</summary>
    internal ContextMenu TestMenu()
    {
        var menu = new ContextMenu { Placement = IsBarMode && BarOnTop ? System.Windows.Controls.Primitives.PlacementMode.Bottom : System.Windows.Controls.Primitives.PlacementMode.Top, PlacementTarget = Shell };
        if (_pinned.FirstOrDefault() is { } d) foreach (var item in BuildMenu(d)) menu.Items.Add(item);
        menu.IsOpen = true;
        return menu;
    }

    internal IEnumerable<string> TestDock()
    {
        yield return "Épinglées : " + string.Join(", ", _pinned.Select(p => p.Name + (p.IsRunning ? " (ouverte)" : "")));
        yield return "Ouvertes : " + string.Join(", ", _running.Select(r => $"{r.Name} ({r.Windows.Count})"));
        foreach (var r in _running) yield return $"  [{r.Name}] clé={r.Key} exe={r.ExePath} aumid={r.Aumid}";
        foreach (var p in _pinned) yield return $"  épinglée [{p.Name}] clé={p.Key} chemin={p.App?.AppPath}";
        foreach (var d in _pinned.Concat(_running).Where(x => x.IsRunning).Take(3))
            yield return $"Menu [{d.Name}] " + string.Join(" | ", BuildMenu(d).OfType<MenuItem>().Select(m => (m.IsEnabled ? "" : "(grisé) ") + m.Header));
    }

    internal void TestHoverDock()
    {
        if (IsBarMode) return; // la barre n’a pas les icônes du dock
        var c = PinnedList.ItemContainerGenerator.ContainerFromIndex(0) as DependencyObject;
        var b = c == null ? null : DockFx.FindButton(c);
        if (b == null) throw new InvalidOperationException("Aucune icône dans le dock");
        DockFx.Magnify(b, Math.Max(1.18, Theme.Current.Magnify));
        DockFx.Bounce(b);
    }
}

/// <summary>Animations des icônes du dock (grossissement au survol, rebond au lancement).</summary>
internal static class DockFx
{
    private static T? Find<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t && t.Name == name) return t;
            if (Find<T>(c, name) is T found) return found;
        }
        return null;
    }

    public static Button? FindButton(DependencyObject d)
    {
        if (d is Button b) return b;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            if (FindButton(VisualTreeHelper.GetChild(d, i)) is Button f) return f;
        return null;
    }

    public static (ScaleTransform scale, TranslateTransform move)? Transforms(object sender)
    {
        if (sender is not DependencyObject d || Find<Grid>(d, "art") is not Grid art) return null;
        // Transformations neuves (celles d'un modèle XAML sont gelées et ne s'animent pas)
        if (art.RenderTransform is not TransformGroup g || g.IsFrozen || g.Children.Count < 2)
            art.RenderTransform = g = new TransformGroup { Children = { new ScaleTransform(), new TranslateTransform() } };
        return ((ScaleTransform)g.Children[0], (TranslateTransform)g.Children[1]);
    }

    public static void Magnify(object sender, double to)
    {
        if (Transforms(sender) is not var (scale, _)) return;
        Nacre.Services.Motion.Scale(scale, Nacre.Services.Motion.Settle, to);
    }

    /// <summary>L'icône saute deux fois au lancement, comme sur macOS.</summary>
    public static void Bounce(object sender)
    {
        if (Nacre.Services.Theme.NoSpring) return; // pas de rebond en animations réduites ou absentes
        if (Transforms(sender) is not var (_, move)) return;
        var k = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(900) };
        var up = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        var down = new QuadraticEase { EasingMode = EasingMode.EaseIn };
        k.KeyFrames.Add(new EasingDoubleKeyFrame(-24, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200)), up));
        k.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(420)), down));
        k.KeyFrames.Add(new EasingDoubleKeyFrame(-12, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(600)), up));
        k.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(780)), down));
        move.BeginAnimation(TranslateTransform.YProperty, k);
    }
}
