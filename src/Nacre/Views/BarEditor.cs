using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Nacre.Services;
using static Nacre.Native.NativeMethods;

namespace Nacre.Views;

/// <summary>
/// Le mode disposition de la barre : un volet (la palette) liste les éléments à poser ; on les fait glisser sur la barre,
/// où ils se calent sur la grille invisible (<see cref="BarGrid.DropAt"/>). Glisser un élément hors de la barre le retire,
/// la poignée du bord droit d'un mini-widget ou d'un séparateur change sa largeur case par case.
/// Tout se fait sur une copie : « Terminé » l'enregistre, « Annuler » remet la barre comme avant.
/// Pendant l'édition, la barre ne se cache pas.
/// </summary>
internal sealed class BarEditor
{
    private static BarEditor? _current;

    /// <summary>Le mode disposition est ouvert.</summary>
    public static bool IsOpen => _current != null;

    /// <summary>L'éditeur ouvert (pour le mode test), ou null.</summary>
    internal static BarEditor? Current => _current;

    /// <summary>
    /// Les mini-widgets proposés dans la palette : ceux qui savent s'afficher sur une ligne dans la barre
    /// (leur BuildBar ne renvoie pas null, voir <see cref="Widget.BarKinds"/>).
    /// </summary>
    internal static Func<WidgetKind, bool> BarWidgetAvailable { get; set; } = k => Widget.BarKinds.Contains(k.Type);

    /// <summary>Ouvre le mode disposition sur la barre (sans effet en mode Dock ou s'il est déjà ouvert).
    /// Règle : l'éditeur et les paramètres ne sont jamais ouverts ensemble (sinon l'un enregistrerait des valeurs que l'autre a changées).
    /// Si les paramètres sont ouverts, l'éditeur ne s'ouvre pas : on ramène les paramètres devant. Ouvrir les paramètres pendant l'édition annule l'éditeur.
    /// </summary>
    public static void Open(BarWindow bar)
    {
        if (SettingsWindow.Current is { } settings)
        {
            try { if (settings.WindowState == WindowState.Minimized) settings.WindowState = WindowState.Normal; settings.Activate(); } catch { }
            return;
        }
        if (_current != null || !BarWindow.IsBarMode) return;
        _current = new BarEditor(bar);
        try { _current.Start(); }
        catch (Exception ex) { App.Log(ex); _current?.Close(); }
    }

    // ------------------------------------------------------------ état

    /// <summary>Un glisser en cours : un élément de la palette (nouveau), un élément de la barre, ou la poignée de largeur.</summary>
    private sealed class Drag
    {
        public required BarItem Item;
        public bool IsNew, Resize, Moved;
        /// <summary>Où on a saisi l'élément, depuis son bord gauche (en pixels de la toile).</summary>
        public double GrabX;
        public Point StartScreen;
        public double StartX;
        public int StartSpan;
        public UIElement? Captured;
        /// <summary>Case visée (bord gauche de l'élément), ou null hors de la barre.</summary>
        public int? Cell;
    }

    private readonly BarWindow _bar;
    private readonly List<BarItem> _work;
    private readonly ThemeSettings _themeBefore;
    private ThemeSettings _theme;
    private Popup? _palette, _ghost;
    private TextBlock? _ghostText;
    private Grid? _paletteFrame;
    private readonly Dictionary<string, Border> _tiles = new();
    private readonly List<UIElement> _marks = new();
    private string _marksKey = "";
    private readonly Border _shadow;
    private Drag? _drag;
    private bool _closed;

    private static double Cell => BarWindow.Cell;
    private Canvas Surface => _bar.BarSurface;

    private BarEditor(BarWindow bar)
    {
        _bar = bar;
        // La copie de travail : la disposition enregistrée, nettoyée (les éléments gardent leurs identifiants)
        _work = BarLayout.Sanitize(App.Current.Settings?.BarItems);
        _themeBefore = Theme.Current.Copy();
        _theme = Theme.Current.Copy();
        _shadow = new Border
        {
            IsHitTestVisible = false, Visibility = Visibility.Collapsed,
            // La place où l'élément tombera : un voile léger cerclé de la couleur du thème
            Background = new SolidColorBrush(Color.FromArgb(0x1A, 255, 255, 255)),
            BorderThickness = new Thickness(1),
        };
        _shadow.SetResourceReference(Border.BorderBrushProperty, "Accent");
        Panel.SetZIndex(_shadow, 20);
    }

    private void Start()
    {
        _bar.CloseFlyout();
        _bar.EditingItems = _work;
        _bar.BarLaidOut += DrawMarks;
        _bar.Reveal(instant: true);
        var s = Surface;
        // Fond transparent : toute la barre prend les clics (même là où il n'y a rien)
        s.Background = Brushes.Transparent;
        s.PreviewMouseLeftButtonDown += Surface_Down;
        s.PreviewMouseMove += Surface_Move;
        s.PreviewMouseLeftButtonUp += Surface_Up;
        s.PreviewMouseRightButtonUp += Surface_RightUp;
        s.PreviewMouseRightButtonDown += Swallow;
        s.LostMouseCapture += Captured_Lost;
        Theme.Changed += OnTheme;
        _bar.RebuildBar();
        OpenPalette();
    }

    private static void Swallow(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private void OnTheme()
    {
        if (_closed) return;
        // Passé en mode Dock pendant l'édition : on abandonne les changements
        if (!BarWindow.IsBarMode) { Cancel(); return; }
        _bar.Dispatcher.BeginInvoke(PlacePalette);
    }

    // ------------------------------------------------------------ boutons

    /// <summary>« Terminé » : la disposition (nettoyée) et les réglages des applis sont enregistrés.</summary>
    internal void Done()
    {
        if (_closed) return;
        var settings = App.Current.Settings;
        settings.BarItems = BarLayout.Sanitize(_work);
        settings.Theme.BarLabels = _theme.BarLabels;
        settings.Theme.BarGroupWindows = _theme.BarGroupWindows;
        settings.Save();
        Close();
    }

    /// <summary>« Annuler » : la barre redevient exactement comme avant.</summary>
    internal void Cancel()
    {
        if (_closed) return;
        bool themeChanged = _theme.BarLabels != _themeBefore.BarLabels || _theme.BarGroupWindows != _themeBefore.BarGroupWindows;
        Close();
        if (themeChanged && BarWindow.IsBarMode)
        {
            var t = Theme.Current.Copy();
            t.BarLabels = _themeBefore.BarLabels;
            t.BarGroupWindows = _themeBefore.BarGroupWindows;
            Theme.Apply(t);
        }
    }

    /// <summary>« Disposition par défaut » : la copie de travail repart de la disposition de départ (enregistrée avec « Terminé »).</summary>
    internal void ResetToDefault()
    {
        // Les mini-widgets de même type gardent leur identifiant et leurs données (ville, note…)
        var merged = Styles.MergeItems(new NacreStyle { BarItems = BarLayout.Default() }, _work);
        _work.Clear();
        _work.AddRange(merged);
        Rebuild();
    }

    private void Close()
    {
        if (_closed) return;
        _closed = true;
        _current = null;
        Theme.Changed -= OnTheme;
        StopFrontWatch();
        EndDrag();
        if (_palette != null) _palette.IsOpen = false;
        if (_ghost != null) _ghost.IsOpen = false;
        var s = Surface;
        s.PreviewMouseLeftButtonDown -= Surface_Down;
        s.PreviewMouseMove -= Surface_Move;
        s.PreviewMouseLeftButtonUp -= Surface_Up;
        s.PreviewMouseRightButtonUp -= Surface_RightUp;
        s.PreviewMouseRightButtonDown -= Swallow;
        s.LostMouseCapture -= Captured_Lost;
        s.Background = null;
        s.Cursor = null;
        _bar.BarLaidOut -= DrawMarks;
        ClearMarks();
        _bar.EditingItems = null;
        _bar.RebuildBar();
    }

    /// <summary>La copie de travail a changé : la barre se reconstruit, la palette grise les éléments uniques déjà posés.</summary>
    private void Rebuild()
    {
        _marksKey = "";
        _bar.RebuildBar();
        RefreshTiles();
    }

    // ------------------------------------------------------------ premier plan et touche Échap

    // La palette est un Popup : Windows la met au-dessus de toutes les fenêtres. Elle ne se montre que tant que Nacre est
    // devant : quand une autre appli passe au premier plan (Alt-Tab, clic dans une fenêtre), la palette se cache ;
    // un clic sur la barre la fait revenir. Tant que Nacre est devant, Échap annule comme « Annuler ».
    // (Pas de jeu sur l'ordre des fenêtres : la palette appartient à la fenêtre de la barre, et la passer « non topmost »
    // ferait passer la barre elle-même derrière le bureau — vu à l'écran.)

    private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    private delegate IntPtr KeyProc(int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int id, KeyProc proc, IntPtr mod, uint tid);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);

    private const uint EVENT_SYSTEM_FOREGROUND = 3;
    private const int WH_KEYBOARD_LL = 13, VK_ESCAPE = 0x1B, WM_KEYDOWN = 0x0100;

    // Gardés en vie : sinon le ramasse-miettes libère les rappels et Windows plante le crochet
    private WinEventProc? _fgProc;
    private KeyProc? _keyProc;
    private IntPtr _fgHook, _keyHook;
    /// <summary>Nacre est devant : la palette se montre et Échap annule.</summary>
    private bool _front;

    private IntPtr PaletteHwnd => _paletteFrame != null && PresentationSource.FromVisual(_paletteFrame) is HwndSource src ? src.Handle : IntPtr.Zero;

    private void StartFrontWatch()
    {
        try
        {
            _fgProc = OnForeground;
            _fgHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _fgProc, 0, 0, 0);
            _keyProc = OnKey;
            _keyHook = SetWindowsHookEx(WH_KEYBOARD_LL, _keyProc, GetModuleHandle(null), 0);
            // Nacre passe devant : un clic dans une autre fenêtre la fera ensuite passer au premier plan (et cachera la palette)
            var h = PaletteHwnd;
            if (h != IntPtr.Zero) SetForegroundWindow(h);
            // Windows peut refuser de nous mettre devant : on part de qui est vraiment au premier plan
            var fg = GetForegroundWindow();
            uint fgPid = 0;
            if (fg != IntPtr.Zero) GetWindowThreadProcessId(fg, out fgPid);
            SetFront(fgPid == (uint)Environment.ProcessId);
        }
        catch (Exception ex) { App.Log(ex); }
    }

    private void StopFrontWatch()
    {
        if (_fgHook != IntPtr.Zero) { UnhookWinEvent(_fgHook); _fgHook = IntPtr.Zero; }
        if (_keyHook != IntPtr.Zero) { UnhookWindowsHookEx(_keyHook); _keyHook = IntPtr.Zero; }
    }

    private void OnForeground(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (_closed || hwnd == IntPtr.Zero) return;
        GetWindowThreadProcessId(hwnd, out uint pid);
        SetFront(pid == (uint)Environment.ProcessId);
    }

    private void SetFront(bool front)
    {
        if (_closed) return;
        _front = front;
        if (_palette == null || _palette.IsOpen == front) return;
        if (front) PlacePalette();
        _palette.IsOpen = front;
    }

    private IntPtr OnKey(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && !_closed && _front && wParam.ToInt32() == WM_KEYDOWN)
        {
            int vk = Marshal.ReadInt32(lParam);
            if (vk == VK_ESCAPE)
            {
                _bar.Dispatcher.BeginInvoke(Cancel);
                return (IntPtr)1; // Échap est pour Nacre : l'appli de derrière ne la reçoit pas
            }
        }
        return CallNextHookEx(_keyHook, code, wParam, lParam);
    }

    // ------------------------------------------------------------ palette

    private static readonly (string type, string name, string glyph)[] Types =
    {
        (BarTypes.Apps, "Applis et jeux", ""),
        (BarTypes.Search, "Recherche", ""),
        (BarTypes.Overview, "Vue d'ensemble", "\uE7C4"),
        (BarTypes.Desktops, "Bureaux virtuels", "\uE8A9"),
        (BarTypes.Pinned, "Applis épinglées", ""),
        (BarTypes.Running, "Fenêtres ouvertes", ""),
        (BarTypes.Clock, "Heure et date", ""),
        (BarTypes.Tray, "Icônes cachées", ""),
        (BarTypes.Lang, "Langue", ""),
        (BarTypes.Network, "Réseau", ""),
        (BarTypes.Sound, "Son", ""),
        (BarTypes.Bell, "Notifications", ""),
        (BarTypes.Bin, "Corbeille", ""),
        (BarTypes.Power, "Alimentation", ""),
        (BarTypes.ShowDesktop, "Afficher le bureau", ""),
        (BarTypes.Separator, "Séparateur", ""),
        (BarTypes.Flex, "Espace flexible", ""),
    };

    /// <summary>Le nom d'un élément (pour la bulle qui suit la souris et les repères).</summary>
    private static string NameOf(BarItem i)
    {
        if (i.Type == BarTypes.Widget)
            return L.T(Widget.KindOf(i.Data.GetValueOrDefault("kind") ?? "")?.Title ?? "Mini-widget");
        return L.T(Types.FirstOrDefault(t => t.type == i.Type).name ?? i.Type);
    }

    private static string GlyphOf(BarItem i)
    {
        if (i.Type == BarTypes.Widget)
            return Widget.KindOf(i.Data.GetValueOrDefault("kind") ?? "")?.Glyph ?? "";
        return Types.FirstOrDefault(t => t.type == i.Type).glyph ?? "";
    }

    private static readonly Brush Dim = new SolidColorBrush(Color.FromArgb(0xB3, 255, 255, 255));

    private void OpenPalette()
    {
        var panel = new StackPanel { Width = 640, Margin = new Thickness(18, 16, 18, 16) };
        panel.Children.Add(new TextBlock { Text = L.T("Modifier la barre"), FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });
        panel.Children.Add(new TextBlock
        {
            Text = L.T("Fais glisser un élément sur la barre : il se cale sur la grille. Pour le retirer, fais-le glisser hors de la barre."),
            FontSize = 12, Foreground = Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 12),
        });

        var tiles = new WrapPanel();
        foreach (var (type, name, glyph) in Types)
            tiles.Children.Add(MakeTile(type, name, glyph, null));
        panel.Children.Add(tiles);

        // Mini-widgets : ceux qui savent s'afficher dans la barre (section cachée s'il n'y en a aucun)
        var kinds = Widget.Kinds.Where(k => BarWidgetAvailable(k)).ToList();
        if (kinds.Count > 0)
        {
            panel.Children.Add(new TextBlock { Text = L.T("Mini-widgets"), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(0, 12, 0, 8) });
            var widgets = new WrapPanel();
            foreach (var k in kinds) widgets.Children.Add(MakeTile(BarTypes.Widget, k.Title, k.Glyph, k.Type));
            panel.Children.Add(widgets);
        }

        var buttons = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false };
        buttons.Children.Add(ShellUi.Docked(ShellUi.Pill("", "Disposition par défaut", ResetToDefault), Dock.Left));
        var done = ShellUi.Pill("", "Terminé", Done);
        done.Margin = new Thickness(0);
        if (done.Content is Border face) face.SetResourceReference(Border.BackgroundProperty, "Accent");
        buttons.Children.Add(ShellUi.Docked(done, Dock.Right));
        buttons.Children.Add(ShellUi.Docked(ShellUi.Pill("", "Annuler", Cancel), Dock.Right));
        panel.Children.Add(buttons);

        var glass = new Glass { CornerRadius = 26, Body = panel };
        var shadow = new Border
        {
            CornerRadius = new CornerRadius(26 * Glass.Roundness), Background = new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0)),
            Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 8, Direction = 270, Opacity = 0.35 },
        };
        Glass.HollowShadow(shadow);
        _paletteFrame = new Grid { Margin = new Thickness(Pad), Children = { shadow, glass } };
        _palette = new Popup
        {
            AllowsTransparency = true, StaysOpen = true, PopupAnimation = Services.Theme.Flyout,
            Placement = PlacementMode.Absolute, PlacementTarget = _bar, Child = _paletteFrame,
        };
        _paletteFrame.SizeChanged += (_, _) => PlacePalette();
        RefreshTiles();
        PlacePalette();
        _palette.IsOpen = true;
        StartFrontWatch();
    }

    /// <summary>Place gardée autour du verre de la palette pour son ombre.</summary>
    private const double Pad = 30;

    /// <summary>La palette se centre au-dessus de la barre (en dessous si la barre est en haut de l'écran).</summary>
    private void PlacePalette()
    {
        if (_palette == null || _paletteFrame == null || _closed) return;
        _paletteFrame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double w = _paletteFrame.DesiredSize.Width, h = _paletteFrame.DesiredSize.Height;
        var dpi = VisualTreeHelper.GetDpi(_bar);
        Rect bar;
        try { bar = _bar.BarScreenRect(); }
        catch { return; }
        double top = bar.Top / dpi.DpiScaleY, bottom = bar.Bottom / dpi.DpiScaleY;
        double cx = (bar.Left + bar.Right) / 2 / dpi.DpiScaleX;
        _palette.HorizontalOffset = Math.Clamp(cx - w / 2, -Pad + 4, Math.Max(-Pad + 4, SystemParameters.PrimaryScreenWidth - w + Pad - 4));
        // Mêmes décalages que les volets de la barre (BarWindow.OpenFlyout, vérifiés à l'écran) : le verre s'arrête à 14 px de la barre
        _palette.VerticalOffset = (top + bottom) / 2 < SystemParameters.PrimaryScreenHeight / 2 ? bottom + 14 : top - h + 2 * Pad - 14;
    }

    private Border MakeTile(string type, string name, string glyph, string? kind)
    {
        var content = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(new TextBlock { Text = glyph, FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = 18, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center });
        content.Children.Add(new TextBlock { Text = L.T(name), FontSize = 11, Foreground = Dim, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 5, 4, 0), HorizontalAlignment = HorizontalAlignment.Center });
        var tile = new Border
        {
            Width = 76, Height = 68, Margin = new Thickness(0, 0, 8, 8), CornerRadius = new CornerRadius(12 * Glass.Roundness),
            Background = new SolidColorBrush(Color.FromArgb(0x14, 255, 255, 255)), Child = content, Cursor = Cursors.Hand,
        };
        var rest = tile.Background;
        var lit = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255));
        tile.MouseEnter += (_, _) => { if (tile.IsEnabled) tile.Background = lit; };
        tile.MouseLeave += (_, _) => tile.Background = rest;
        tile.MouseLeftButtonDown += (_, e) =>
        {
            if (!tile.IsEnabled || _drag != null) return;
            var item = NewItem(type, kind);
            int span = Math.Max(0, item.Span);
            BeginDrag(new Drag { Item = item, IsNew = true, GrabX = span * Cell / 2, StartScreen = CursorNow(), Captured = tile }, tile);
            e.Handled = true;
        };
        tile.MouseMove += (_, _) => { if (_drag?.Captured == tile) Track(); };
        tile.MouseLeftButtonUp += (_, e) => { if (_drag?.Captured == tile) { Finish(); e.Handled = true; } };
        tile.LostMouseCapture += Captured_Lost;
        if (type != BarTypes.Widget) _tiles[type] = tile;
        ToolTipService.SetToolTip(tile, name);
        return tile;
    }

    /// <summary>Un élément neuf, avec sa largeur par défaut (le champ de recherche et l'heure gardent leur réglage par défaut).</summary>
    private static BarItem NewItem(string type, string? kind)
    {
        var item = new BarItem { Type = type, Anchor = "center", Span = BarTypes.DefaultSpan(type) };
        if (kind != null) item.Data["kind"] = kind;
        return item;
    }

    /// <summary>Les éléments uniques déjà posés sont grisés (on ne peut pas en mettre deux).</summary>
    private void RefreshTiles()
    {
        foreach (var (type, tile) in _tiles)
        {
            bool used = BarTypes.IsUnique(type) && _work.Any(i => i.Type == type);
            tile.IsEnabled = !used;
            tile.Opacity = used ? 0.35 : 1;
            tile.Cursor = used ? Cursors.Arrow : Cursors.Hand;
        }
    }

    // ------------------------------------------------------------ repères de grille

    private void ClearMarks()
    {
        foreach (var m in _marks) Surface.Children.Remove(m);
        _marks.Clear();
        Surface.Children.Remove(_shadow);
    }

    /// <summary>
    /// Traits très discrets à chaque case, contour de chaque élément (les places vides montrent leur nom), poignée de largeur
    /// des mini-widgets et séparateurs, repère des espaces flexibles. Redessinés seulement quand la barre a bougé.
    /// </summary>
    private void DrawMarks()
    {
        if (_closed) return;
        // Une fenêtre s'est ouverte ou fermée pendant un glisser : l'ombre suit la nouvelle disposition
        if (_drag is { Moved: true, Resize: false, Cell: not null } moving) ShowShadow(moving);
        var s = Surface;
        double cell = Cell, h = 2 * cell;
        int cells = (int)Math.Round(s.Width / cell);
        var hosts = _bar.BarHosts.ToList();
        string key = cells + "|" + cell + "|" + string.Join(";", hosts.Select(x => $"{x.Item.Id}:{Canvas.GetLeft(x.Host)}:{x.Host.Width}:{x.Host.Visibility}:{Filled(x.Host)}"));
        if (key == _marksKey && _marks.Count > 0 && s.Children.Contains(_marks[0])) { EnsureShadow(); return; }
        _marksKey = key;
        ClearMarks();
        // Pas de bulles d'aide pendant l'édition (elles cachent les menus et l'ombre)
        foreach (var (_, host) in hosts) NoTips(host);

        // La grille : un petit point discret à chaque case libre (rien sous les éléments posés), un peu plus marqué toutes les 4 cases
        var taken = hosts.Where(x => x.Item.Type != BarTypes.Flex && x.Host.Visibility == Visibility.Visible && x.Host.Width > 0 && !double.IsNaN(Canvas.GetLeft(x.Host)))
                         .Select(x => (L: Canvas.GetLeft(x.Host), R: Canvas.GetLeft(x.Host) + x.Host.Width)).ToList();
        var dot = new SolidColorBrush(Color.FromArgb(0x2E, 255, 255, 255));
        var dotStrong = new SolidColorBrush(Color.FromArgb(0x55, 255, 255, 255));
        dot.Freeze(); dotStrong.Freeze();
        for (int k = 0; k < cells; k++)
        {
            double cx = (k + 0.5) * cell;
            if (taken.Any(t => cx > t.L && cx < t.R)) continue;
            bool strong = k % 4 == 0;
            double d = strong ? 3 : 2;
            var e = new Ellipse { Width = d, Height = d, Fill = strong ? dotStrong : dot, IsHitTestVisible = false };
            Canvas.SetLeft(e, cx - d / 2);
            Canvas.SetTop(e, h / 2 - d / 2);
            Panel.SetZIndex(e, -1);
            Add(e);
        }

        var soft = new SolidColorBrush(Color.FromArgb(0x10, 255, 255, 255));
        var dashed = new SolidColorBrush(Color.FromArgb(0x4D, 255, 255, 255));
        soft.Freeze(); dashed.Freeze();
        foreach (var (item, host) in hosts)
        {
            double left = Canvas.GetLeft(host);
            if (double.IsNaN(left)) continue;
            if (item.Type == BarTypes.Flex)
            {
                // Un espace flexible : un fin trait discret à sa place
                var flex = new Border
                {
                    Width = 2, Height = h * 0.5, CornerRadius = new CornerRadius(1), IsHitTestVisible = false,
                    Background = dashed,
                };
                Canvas.SetLeft(flex, left - 1);
                Canvas.SetTop(flex, h * 0.25);
                Panel.SetZIndex(flex, 10);
                Add(flex);
                continue;
            }
            if (host.Visibility != Visibility.Visible || host.Width <= 0) continue;
            // Chaque élément : un léger voile arrondi, sans contour (le contour en pointillés est gardé pour les places vides)
            bool empty = !Filled(host) && item.Type is BarTypes.Widget or BarTypes.Pinned or BarTypes.Running;
            double radius = Math.Min((h - 6) / 2, 8 * Glass.Roundness);
            var box = new Grid { Width = Math.Max(2, host.Width - 4), Height = h - 6, IsHitTestVisible = false };
            box.Children.Add(empty
                ? new Rectangle { RadiusX = radius, RadiusY = radius, Stroke = dashed, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 3 } }
                : new Rectangle { RadiusX = radius, RadiusY = radius, Fill = soft });
            if (empty)
            {
                var label = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                label.Children.Add(new TextBlock { Text = GlyphOf(item), FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = 13, Foreground = Dim, VerticalAlignment = VerticalAlignment.Center });
                if (host.Width >= 3 * cell)
                    label.Children.Add(new TextBlock { Text = NameOf(item), FontSize = 11, Foreground = Dim, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                box.Children.Add(label);
            }
            Canvas.SetLeft(box, left + 2);
            Canvas.SetTop(box, 3);
            Panel.SetZIndex(box, 5);
            Add(box);

            if (Resizable(item))
            {
                var grip = new Border
                {
                    Width = 3, Height = cell * 0.7, CornerRadius = new CornerRadius(1.5), IsHitTestVisible = false,
                    Background = new SolidColorBrush(Color.FromArgb(0x8C, 255, 255, 255)),
                };
                Canvas.SetLeft(grip, left + host.Width - 6);
                Canvas.SetTop(grip, (h - cell * 0.7) / 2);
                Panel.SetZIndex(grip, 10);
                Add(grip);
            }
        }
        EnsureShadow();

        void Add(UIElement e) { _marks.Add(e); s.Children.Add(e); }
    }

    private static void NoTips(DependencyObject d)
    {
        if (d is FrameworkElement fe) ToolTipService.SetIsEnabled(fe, false);
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) NoTips(VisualTreeHelper.GetChild(d, i));
    }

    /// <summary>La case a un contenu visible (une liste d'applis vide n'en a pas).</summary>
    private static bool Filled(FrameworkElement host) => host is Border { Child: FrameworkElement c } && c.ActualWidth > 1;

    private void EnsureShadow()
    {
        if (!Surface.Children.Contains(_shadow)) Surface.Children.Add(_shadow);
    }

    // ------------------------------------------------------------ glisser sur la barre

    private static bool Resizable(BarItem i) => i.Type is BarTypes.Widget or BarTypes.Separator;
    private static (int min, int max) SpanLimits(BarItem i) => i.Type == BarTypes.Widget ? (3, 8) : (1, 4);

    /// <summary>L'élément sous ce point de la toile (les espaces flexibles d'abord : ils n'ont pas de largeur), et si c'est sa poignée.</summary>
    private (BarItem? item, bool grip) HitTest(Point p)
    {
        double cell = Cell;
        if (p.Y < -2 || p.Y > 2 * cell + 2) return (null, false);
        var hosts = _bar.BarHosts.ToList();
        foreach (var (item, host) in hosts)
            if (item.Type == BarTypes.Flex && Math.Abs(p.X - Canvas.GetLeft(host)) <= cell / 3) return (item, false);
        foreach (var (item, host) in hosts)
        {
            if (item.Type == BarTypes.Flex || host.Visibility != Visibility.Visible) continue;
            double left = Canvas.GetLeft(host), right = left + host.Width;
            if (p.X < left || p.X >= right) continue;
            return (item, Resizable(item) && p.X >= right - Math.Min(10, host.Width / 3));
        }
        return (null, false);
    }

    private void Surface_Down(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // les boutons de la barre ne réagissent pas pendant l'édition
        SetFront(true); // un clic sur la barre ramène la palette (cachée quand une autre appli était devant)
        if (_drag != null) return;
        var p = e.GetPosition(Surface);
        var (item, grip) = HitTest(p);
        if (item == null) return;
        var host = _bar.BarHosts.First(x => x.Item == item).Host;
        BeginDrag(new Drag
        {
            Item = item, Resize = grip, GrabX = p.X - Canvas.GetLeft(host), StartScreen = CursorNow(),
            StartX = p.X, StartSpan = item.Span, Captured = Surface,
        }, Surface);
    }

    private void Surface_Move(object sender, MouseEventArgs e)
    {
        if (_drag?.Captured == Surface) { Track(); return; }
        if (_drag != null) return;
        // Survol : la poignée de largeur montre la flèche double, un élément la main de déplacement
        var (item, grip) = HitTest(e.GetPosition(Surface));
        Surface.Cursor = grip ? Cursors.SizeWE : item != null ? Cursors.SizeAll : null;
    }

    private void Surface_Up(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_drag?.Captured == Surface) Finish();
    }

    private void Captured_Lost(object sender, MouseEventArgs e)
    {
        // La souris a été reprise (autre fenêtre, Échap…) : le glisser est abandonné sans rien changer
        if (_drag != null && ReferenceEquals(sender, _drag.Captured) && !_finishing) EndDrag();
    }

    private void BeginDrag(Drag d, UIElement capture)
    {
        _drag = d;
        capture.CaptureMouse();
    }

    private static Point CursorNow() => GetCursorPos(out var c) ? new Point(c.X, c.Y) : new Point();

    /// <summary>La souris en coordonnées de la toile de la barre (échelle et position comprises).</summary>
    private Point CursorOnSurface()
    {
        var c = CursorNow();
        try { return Surface.PointFromScreen(c); }
        catch { return new Point(double.NaN, double.NaN); }
    }

    /// <summary>Le point est sur la barre (avec une marge d'une case au-dessus et en dessous).</summary>
    private bool OnBar(Point p)
    {
        double cell = Cell;
        return !double.IsNaN(p.X) && p.Y >= -cell * 1.5 && p.Y <= 2 * cell + cell * 1.5 && p.X >= -cell && p.X <= Surface.Width + cell;
    }

    private void Track()
    {
        var d = _drag;
        if (d == null) return;
        var now = CursorNow();
        if (!d.Moved)
        {
            if (Math.Abs(now.X - d.StartScreen.X) < 4 && Math.Abs(now.Y - d.StartScreen.Y) < 4) return;
            d.Moved = true;
            Mouse.OverrideCursor = d.Resize ? Cursors.SizeWE : Cursors.SizeAll;
            if (!d.IsNew && !d.Resize) SetHostOpacity(d.Item, 0.3);
        }
        var p = CursorOnSurface();
        if (d.Resize)
        {
            var (min, max) = SpanLimits(d.Item);
            int span = Math.Clamp(d.StartSpan + (int)Math.Round((p.X - d.StartX) / Cell), min, max);
            if (span != d.Item.Span)
            {
                BarGrid.Resize(_work, d.Item, span);
                Rebuild();
            }
            return;
        }
        if (OnBar(p))
        {
            d.Cell = Math.Max(0, (int)Math.Round((p.X - d.GrabX) / Cell));
            ShowShadow(d);
            ShowGhost(d, null);
        }
        else
        {
            d.Cell = null;
            _shadow.Visibility = Visibility.Collapsed;
            ShowGhost(d, d.IsNew ? null : d.Item.Type == BarTypes.Apps ? L.T("Le bouton des applis reste sur la barre") : L.T("Lâcher pour retirer"));
        }
    }

    private bool _finishing;

    private void Finish()
    {
        var d = _drag;
        if (d == null) return;
        _finishing = true;
        try
        {
            if (d.Moved && !d.Resize)
            {
                if (d.Cell is int cell) Drop(d.Item, d.IsNew, cell);
                else if (!d.IsNew) Remove(d.Item);
            }
        }
        catch (Exception ex) { App.Log(ex); }
        finally
        {
            EndDrag();
            _finishing = false;
        }
    }

    private void EndDrag()
    {
        var d = _drag;
        _drag = null;
        Mouse.OverrideCursor = null;
        _shadow.Visibility = Visibility.Collapsed;
        if (_ghost != null) _ghost.IsOpen = false;
        if (d != null)
        {
            if (!d.IsNew) SetHostOpacity(d.Item, 1);
            if (d.Captured?.IsMouseCaptured == true) d.Captured.ReleaseMouseCapture();
        }
    }

    private void SetHostOpacity(BarItem item, double opacity)
    {
        foreach (var (i, host) in _bar.BarHosts)
            if (i == item) host.Opacity = opacity;
    }

    /// <summary>La liste avec l'élément déplacé (un élément neuf est ajouté au bout : DropAt l'écarte de toute façon).</summary>
    private List<BarItem> WithMoving(BarItem item, bool isNew) => isNew ? _work.Append(item).ToList() : _work.ToList();

    /// <summary>
    /// La largeur d'un élément pour le calcul : celle que la barre a comptée pour lui (les copies d'aperçu renvoient
    /// à l'élément d'origine par leur identifiant, pour que l'heure garde sa largeur mesurée).
    /// </summary>
    private Func<BarItem, int> SpanOf(IEnumerable<BarItem> originals)
    {
        var spanOf = _bar.BarSpanOf;
        var byId = originals.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
        return i => spanOf(byId.TryGetValue(i.Id, out var o) ? o : i);
    }

    /// <summary>L'ombre arrondie montre exactement où l'élément se posera : on simule le dépôt sur une copie.</summary>
    private void ShowShadow(Drag d)
    {
        int cell = d.Cell ?? 0, total = _bar.BarCells;
        var all = WithMoving(d.Item, d.IsNew);
        var spanOf = SpanOf(all);
        var drop = BarGrid.DropAt(all, d.Item.Id, cell, spanOf, total, _bar.BarCellsPerWindow);
        var copy = _work.Select(Clone).ToList();
        var moving = d.IsNew ? Clone(d.Item) : copy.First(i => i.Id == d.Item.Id);
        BarGrid.ApplyDrop(copy, moving, drop);
        var arr = BarGrid.Arrange(copy, spanOf, total, _bar.BarCellsPerWindow);
        var place = arr.Places.FirstOrDefault(pl => pl.Id == moving.Id);
        double c = Cell, h = 2 * c;
        double w = place.Span > 0 ? place.Span * c : c / 2;
        double x = place.Span > 0 ? place.Start * c : place.Start * c - c / 4;
        _shadow.Width = Math.Max(4, w - 2);
        _shadow.Height = h - 2;
        _shadow.CornerRadius = new CornerRadius(Math.Min(h / 2, 8 * Glass.Roundness));
        Canvas.SetLeft(_shadow, x + 1);
        Canvas.SetTop(_shadow, 1);
        EnsureShadow();
        _shadow.Visibility = Visibility.Visible;
    }

    /// <summary>Une petite bulle qui suit la souris : ce qu'on fait glisser (ou ce qui arrivera si on lâche ici).</summary>
    private void ShowGhost(Drag d, string? hint)
    {
        if (_ghost == null)
        {
            _ghostText = new TextBlock { FontSize = 12, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
            _ghost = new Popup
            {
                AllowsTransparency = true, Placement = PlacementMode.Absolute, IsHitTestVisible = false, PlacementTarget = _bar,
                Child = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x18, 0x1A, 0x21)), CornerRadius = new CornerRadius(10),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), BorderThickness = new Thickness(1),
                    Padding = new Thickness(10, 5, 10, 5), Child = _ghostText, IsHitTestVisible = false,
                },
            };
        }
        _ghostText!.Text = hint ?? NameOf(d.Item);
        var dpi = VisualTreeHelper.GetDpi(_bar);
        var c = CursorNow();
        Rect bar;
        try { bar = _bar.BarScreenRect(); }
        catch (Exception ex) { App.Log(ex); return; }
        bool top = (bar.Top + bar.Bottom) / 2 < SystemParameters.PrimaryScreenHeight * dpi.DpiScaleY / 2;
        _ghost.HorizontalOffset = c.X / dpi.DpiScaleX + 14;
        _ghost.VerticalOffset = c.Y / dpi.DpiScaleY + (top ? 18 : -36);
        _ghost.IsOpen = true;
    }

    private static BarItem Clone(BarItem i) => new()
    {
        Id = i.Id, Type = i.Type, Anchor = i.Anchor, Gap = i.Gap, Span = i.Span, Data = new Dictionary<string, string>(i.Data),
    };

    // ------------------------------------------------------------ changements

    /// <summary>Pose l'élément (neuf ou déplacé) dont le bord gauche vise la case <paramref name="cell"/>.</summary>
    internal void Drop(BarItem item, bool isNew, int cell)
    {
        if (isNew && BarTypes.IsUnique(item.Type) && _work.Any(i => i.Type == item.Type)) return;
        var all = WithMoving(item, isNew);
        var drop = BarGrid.DropAt(all, item.Id, Math.Max(0, cell), SpanOf(all), _bar.BarCells, _bar.BarCellsPerWindow);
        BarGrid.ApplyDrop(_work, item, drop);
        Rebuild();
    }

    /// <summary>Retire un élément (le bouton des applis reste : on garde toujours un accès aux applis).</summary>
    internal void Remove(BarItem item)
    {
        // Le trou se referme : l'élément suivant garde son propre écart (BarGrid.Remove)
        if (BarGrid.Remove(_work, item)) Rebuild();
    }

    // ------------------------------------------------------------ clic droit : retirer et réglages propres

    private void Surface_RightUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // pas les menus habituels des boutons pendant l'édition
        if (_drag != null) return;
        var (item, _) = HitTest(e.GetPosition(Surface));
        if (item == null) return;
        var menu = new ContextMenu { Placement = PlacementMode.MousePoint, PlacementTarget = Surface };
        MenuItem Add(string header, Action action, bool? check = null, bool enabled = true)
        {
            var m = new MenuItem { Header = header, IsEnabled = enabled };
            if (check != null)
            {
                // Le style des menus n'affiche pas de coche : on la dessine devant le texte
                m.Header = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children =
                    {
                        new TextBlock { Text = check.Value ? "" : "", Width = 22, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, FontFamily = (FontFamily)Application.Current.Resources["IconFont"] },
                        new TextBlock { Text = header },
                    },
                };
            }
            m.Click += (_, _) => { try { action(); } catch (Exception ex) { App.Log(ex); } };
            menu.Items.Add(m);
            return m;
        }
        switch (item.Type)
        {
            case BarTypes.Pinned:
            case BarTypes.Running:
                Add("Icônes seules", () => SetTheme(t => t.BarLabels = false), !_theme.BarLabels);
                Add("Icônes et nom", () => SetTheme(t => t.BarLabels = true), _theme.BarLabels);
                menu.Items.Add(new Separator());
                Add("Regrouper les fenêtres d'une même appli", () => SetTheme(t => t.BarGroupWindows = !t.BarGroupWindows), _theme.BarGroupWindows);
                menu.Items.Add(new Separator());
                break;
            case BarTypes.Clock:
                bool one = item.Data.GetValueOrDefault("lines") == "1";
                Add("Sur une ligne", () => SetData(item, "lines", "1"), one);
                Add("Sur deux lignes", () => SetData(item, "lines", null), !one);
                menu.Items.Add(new Separator());
                break;
            case BarTypes.Search:
                bool field = item.Data.GetValueOrDefault("style") == "field";
                Add("Bouton loupe", () => SetSearchStyle(item, false), !field);
                Add("Champ de recherche", () => SetSearchStyle(item, true), field);
                menu.Items.Add(new Separator());
                break;
        }
        Add("Retirer", () => Remove(item), enabled: item.Type != BarTypes.Apps);
        menu.IsOpen = true;
    }

    /// <summary>Un réglage d'affichage des applis : appliqué tout de suite (aperçu), enregistré avec « Terminé ».</summary>
    private void SetTheme(Action<ThemeSettings> change)
    {
        change(_theme);
        var t = Theme.Current.Copy();
        t.BarLabels = _theme.BarLabels;
        t.BarGroupWindows = _theme.BarGroupWindows;
        Theme.Apply(t);
        _marksKey = "";
    }

    private void SetData(BarItem item, string key, string? value)
    {
        if (value == null) item.Data.Remove(key);
        else item.Data[key] = value;
        Rebuild();
    }

    /// <summary>Bouton loupe (2 cases) ou champ de saisie (8 cases) ; l'élément suivant garde sa place tant qu'il le peut.</summary>
    private void SetSearchStyle(BarItem item, bool field)
    {
        if (field) item.Data["style"] = "field";
        else item.Data.Remove("style");
        BarGrid.Resize(_work, item, field ? 8 : 2);
        Rebuild();
    }

    // ------------------------------------------------------------ mode test

    /// <summary>Résumé de la copie de travail (type@ancre+écart/largeur).</summary>
    internal string TestWork() => string.Join(" ", _work.Select(i => $"{i.Type}@{i.Anchor}+{i.Gap}/{i.Span}"));

    /// <summary>Le premier élément de ce type dans la copie de travail.</summary>
    internal BarItem? TestItem(string type) => _work.FirstOrDefault(i => i.Type == type);

    /// <summary>Pose un élément neuf de la palette sur la case donnée.</summary>
    internal void TestAdd(string type, int cell, string? kind = null) => Drop(NewItem(type, kind), true, cell);
}
