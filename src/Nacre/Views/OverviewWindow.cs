using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Nacre.Services;
using static Nacre.Native.NativeMethods;

namespace Nacre.Views;

/// <summary>
/// La vue d'ensemble : toutes les fenêtres ouvertes glissent de leur vraie place vers une grille où rien ne se chevauche.
/// Clic ou Entrée : y aller. Croix, clic molette ou Suppr : fermer. Taper : ne garder que les fenêtres qui correspondent.
/// <para>Bureaux virtuels (tâche 3) : la bande du haut (<see cref="_header"/>) montre une vignette par bureau et « + ».
/// Clic sur une vignette : on y passe (les fenêtres arrivent par le côté, <see cref="Rebuild"/>). Glisser une fenêtre sur une
/// vignette, ou clic droit « Déplacer vers », l'y envoie. <see cref="ListWindows"/> ne donne que le bureau affiché.</para>
/// </summary>
public sealed class OverviewWindow : Window
{
    private const double CaptionH = 34, Gap = 30, DeskW = 150, DeskH = 84;
    /// <summary>La bande du haut : la recherche, plus les bureaux virtuels quand ils sont allumés.</summary>
    private double HeaderH => _desks ? 160 : 84;

    private sealed class Card
    {
        public required SwitchWindow Window;
        public required Size Size;       // taille réelle, en unités WPF
        public required string App;
        public required FrameworkElement Caption;
        public required TextBlock Label;
        public required UIElement Cross;
        public LiveTile? Tile;
        public Rect From, Now, To;
        public double FadeFrom, Fade, FadeTo;
        public bool Leaving;             // ne correspond pas à la recherche
        public bool Moved;               // envoyée sur un autre bureau : elle file vers sa vignette
    }

    private static OverviewWindow? _current;

    private readonly Grid _root = new() { Opacity = 0 };
    private readonly Canvas _canvas = new() { Background = Brushes.Transparent };
    /// <summary>La bande du haut : la recherche pour l'instant, les bureaux virtuels plus tard.</summary>
    private readonly Grid _header = new() { VerticalAlignment = VerticalAlignment.Top };
    private readonly Border _pill = new() { Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(18, 9, 20, 10), BorderThickness = new Thickness(1) };
    private readonly TextBlock _query = new() { FontSize = 18, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _empty = new() { FontSize = 20, Opacity = 0.75, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    private readonly Border _ring = new() { BorderThickness = new Thickness(3), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Glass _glass = new() { CornerRadius = 0, RimStyle = "none" };
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly List<Card> _cards = new();
    private IntPtr _before = GetForegroundWindow(); // la fenêtre qui était devant, pour y revenir
    private IntPtr _hwnd;
    private Card? _selected;
    private Point? _mouse;           // où était la souris, en pixels de l'écran
    private string _text = "";
    private bool _closing, _ready;
    /// <summary>Bureaux virtuels allumés à l'ouverture : la bande du haut les montre.</summary>
    private readonly bool _desks = Desks.Enabled;
    private double _dpi = 1;

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private MotionStep _step = Motion.Arrive;
    private double _start;
    private bool _moving;

    /// <summary>Ouvre la vue d'ensemble, ou la referme.</summary>
    public static void Toggle()
    {
        if (_current is { _closing: false }) { _current.Leave(null); return; }
        Dismiss();
        _current = new OverviewWindow();
        _current.Open();
    }

    /// <summary>Referme tout de suite, sans mouvement.</summary>
    public static void Dismiss() => _current?.Close();

    private OverviewWindow()
    {
        Title = T("Nacre — vue d'ensemble");
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Transparent;
        Foreground = (Brush)FindResource("TextMain");
        SetResourceReference(FontFamilyProperty, "UiFont");
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        (Left, Top, Width, Height) = (0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);

        _ring.SetResourceReference(Border.BorderBrushProperty, "Accent");
        _ring.CornerRadius = new CornerRadius(Glass.Roundness < 0.4 ? 0 : 13);
        _pill.SetResourceReference(Border.BackgroundProperty, "PanelBack");
        _pill.SetResourceReference(Border.BorderBrushProperty, "PanelEdge");
        _pill.SetResourceReference(Border.CornerRadiusProperty, "ButtonRadius");
        var lens = Glyph("\uE721", 16);
        lens.Margin = new Thickness(0, 2, 12, 0);
        _pill.Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { lens, _query } };
        _header.Height = HeaderH;
        _header.Children.Add(_pill);
        _header.Children.Add(_strip);
        _canvas.Children.Add(_ring);
        var shade = new Border { Background = new SolidColorBrush(Color.FromArgb(0x66, 0x08, 0x0A, 0x10)) };
        foreach (var e in new UIElement[] { _glass, shade, _canvas, _header, _empty }) _root.Children.Add(e);
        Content = _root;

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64() | WS_EX_TOOLWINDOW));
            MakeSeeThrough(HwndSource.FromHwnd(_hwnd));
        };
        // Juste après un changement de bureau, Windows donne la main à une fenêtre du nouveau : on la reprend
        Deactivated += (_, _) => { if (_ready && Environment.TickCount64 > _holdUntil) Leave(null, refocus: false); };
        PreviewKeyDown += OnKey;
        PreviewTextInput += (_, e) =>
        {
            if (!_closing && e.Text.Length > 0 && !char.IsControl(e.Text[0]) && (_text.Length > 0 || e.Text != " ")) Search(_text + e.Text);
            e.Handled = true;
        };
        _canvas.MouseLeftButtonDown += (_, e) => { _pressAt = e.GetPosition(_canvas); _pressed = Hit(_pressAt); };
        _canvas.MouseMove += (_, e) =>
        {
            var p = e.GetPosition(_canvas);
            if (_drag != null) { Drag(p); return; }
            if (_pressed != null && e.LeftButton == MouseButtonState.Pressed && _desks && (p - _pressAt).Length > 8) { StartDrag(_pressed, p); return; }
            var c = Hit(p);
            _canvas.Cursor = c != null ? Cursors.Hand : null;
            // Un aperçu qui glisse sous une souris immobile ne change pas le choix
            var at = PointToScreen(e.GetPosition(this));
            if (c != null && _mouse is { } last && (at - last).Length > 2) Select(c);
            if (_mouse is not { } m || (at - m).Length > 2) _mouse = at;
        };
        _canvas.MouseLeftButtonUp += (_, e) =>
        {
            var p = e.GetPosition(_canvas);
            if (_drag != null) Drop(p);
            else Leave(Hit(p));
            _pressed = null;
        };
        _canvas.MouseRightButtonUp += (_, e) => { if (_desks && Hit(e.GetPosition(_canvas)) is { } c) { MoveMenu(c); e.Handled = true; } };
        Desks.Changed += OnDesks;
        _canvas.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle && Hit(e.GetPosition(_canvas)) is { } c) Shut(c); };
        _refresh.Tick += (_, _) => Sync();
        Closed += (_, _) =>
        {
            _closing = true;
            _refresh.Stop();
            Animate(false);
            Desks.Changed -= OnDesks;
            foreach (var c in _cards) c.Tile?.Dispose(); // plus aucune image en direct dès que la vue est fermée
            _cards.Clear();
            if (ReferenceEquals(_current, this)) _current = null;
            Memory.TrimSoon();
        };
    }

    private TextBlock Glyph(string glyph, double size) => new()
    {
        Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = size, Opacity = 0.85,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    // ------------------------------------------------------------ fenêtres montrées

    /// <summary>Les fenêtres à montrer : celles du bureau virtuel affiché (Windows cache les autres).</summary>
    private static List<SwitchWindow> ListWindows() => WindowOrder.Current();

    private void Open()
    {
        new WindowInteropHelper(this).EnsureHandle();
        _dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        _glass.BlurOpacity = 0;
        var windows = ListWindows();
        // Ouverte par le bouton du dock : c'est lui qui est devant ; on reviendra à la dernière fenêtre utilisée
        if (windows.All(w => w.Handle != _before) && windows.FirstOrDefault(w => !w.Minimized) is { } last) _before = last.Handle;
        foreach (var w in windows) _cards.Add(MakeCard(w));
        _selected = _cards.FirstOrDefault(c => c.Window.Handle == _before);
        _shownDesk = Desks.CurrentId;
        BuildDesks();
        Relayout(Motion.Arrive);
        Show();
        // Chaque image part exactement de sa vraie fenêtre ; la plus récente est créée en dernier, au-dessus des autres
        foreach (var c in Enumerable.Reverse(_cards)) c.Tile = new LiveTile(_hwnd, c.Window.Handle);
        _start = _clock.Elapsed.TotalMilliseconds;
        Tick();
        Motion.Run(_root, OpacityProperty, Motion.Fade, 1);
        Motion.Run(_glass, Glass.BlurOpacityProperty, Motion.Fade, 1);
        WindowOrder.Activate(_hwnd);
        Focus();
        _ready = true;
        _refresh.Start();
    }

    private Card MakeCard(SwitchWindow w)
    {
        var (name, icon) = App.Current.FaceOf(w.Handle, w.Title);
        var real = RealPlace(w.Handle);
        var label = new TextBlock { Text = w.Title, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var cross = new Button
        {
            Style = (Style)FindResource("Flat"), Width = 26, Height = 26, Margin = new Thickness(6, 0, 0, 0), ToolTip = T("Fermer la fenêtre"),
            Visibility = Visibility.Hidden, Focusable = false,
            Content = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), Child = Glyph("\uE711", 11) },
        };
        var image = new Image { Source = icon, Width = 22, Height = 22, Margin = new Thickness(6, 0, 8, 0) };
        var caption = new DockPanel { Height = CaptionH - 5, RenderTransform = new TranslateTransform(), Background = Brushes.Transparent };
        DockPanel.SetDock(image, Dock.Left);
        DockPanel.SetDock(cross, Dock.Right);
        foreach (var e in new UIElement[] { image, cross, label }) caption.Children.Add(e);
        _canvas.Children.Add(caption);

        var card = new Card
        {
            Window = w, App = name, Size = real.Size, Caption = caption, Label = label, Cross = cross,
            // Une fenêtre réduite n'a pas de place à l'écran : elle apparaîtra directement dans la grille
            Now = w.Minimized ? Rect.Empty : real, Fade = w.Minimized ? 0 : 1,
        };
        cross.Click += (_, _) => Shut(card);
        return card;
    }

    private Rect RealPlace(IntPtr h)
    {
        var b = WindowOrder.Bounds(h);
        return new Rect(b.X / _dpi, b.Y / _dpi, b.Width / _dpi, b.Height / _dpi);
    }

    private IEnumerable<Card> Shown => _cards.Where(c => !c.Leaving);

    /// <summary>Suit ce qui change pendant que la vue est ouverte : fenêtres fermées, nouvelles, titres.</summary>
    private void Sync()
    {
        if (_closing) return;
        var now = ListWindows();
        bool changed = false;
        if (_desks && ++_syncs % 4 == 0) BuildDesks();
        // Une fenêtre envoyée sur un autre bureau finit d'abord de filer vers sa vignette
        foreach (var c in _cards.Where(c => now.All(w => w.Handle != c.Window.Handle) && !(c.Moved && _moving)).ToList()) { Remove(c); changed = true; }
        foreach (var w in now)
        {
            if (_cards.FirstOrDefault(c => c.Window.Handle == w.Handle) is { } known)
            {
                if (known.Window.Title != w.Title) { known.Window = w; known.Label.Text = w.Title; }
                continue;
            }
            var c = MakeCard(w);
            (c.Now, c.Fade, c.Tile) = (Rect.Empty, 0, new LiveTile(_hwnd, w.Handle));
            _cards.Add(c);
            changed = true;
        }
        if (changed) Relayout(Motion.Settle);
    }

    private void Remove(Card c)
    {
        c.Tile?.Dispose();
        _canvas.Children.Remove(c.Caption);
        int at = Shown.ToList().IndexOf(c);
        _cards.Remove(c);
        if (_selected != c) return;
        var left = Shown.ToList();
        _selected = left.Count == 0 ? null : left[Math.Clamp(at, 0, left.Count - 1)];
    }

    private static void Shut(Card c) => WindowTracker.Close(c.Window.Handle); // Sync la retire une fois vraiment fermée

    // ------------------------------------------------------------ disposition et mouvement

    private Rect Area()
    {
        // La zone confortable au milieu d'un écran ultra-large, un peu élargie : il y a beaucoup à montrer
        double side = Math.Max(Width * 0.04, SafeArea.Side() * 0.5);
        return new Rect(side, HeaderH, Width - 2 * side, Math.Max(80, Height - HeaderH - 34));
    }

    private void Relayout(MotionStep step)
    {
        foreach (var c in _cards) c.Leaving = c.Moved || !Matches(c);
        var shown = Shown.ToList();
        double least = 150;
        var rects = WindowLayout.Grid(shown.Select(c => c.Size).ToList(), Area(), Gap, CaptionH, ref least);
        for (int i = 0; i < shown.Count; i++)
        {
            var (c, r) = (shown[i], rects[i]);
            if (c.Now.IsEmpty) c.Now = new Rect(r.X + r.Width * 0.08, r.Y + r.Height * 0.08, r.Width * 0.84, r.Height * 0.84);
            (c.From, c.To, c.FadeFrom, c.FadeTo) = (c.Now, r, c.Fade, 1);
            c.Caption.Width = Math.Max(least, r.Width);
        }
        foreach (var c in _cards.Where(c => c.Leaving && !c.Moved)) (c.From, c.To, c.FadeFrom, c.FadeTo) = (c.Now, c.Now, c.Fade, 0);
        if (_selected == null || _selected.Leaving) _selected = shown.FirstOrDefault();
        _empty.Text = T(_text.Length > 0 ? "Aucune fenêtre ne correspond" : "Aucune fenêtre ouverte");
        _empty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Go(step);
    }

    private void Go(MotionStep step)
    {
        _step = step;
        _start = _clock.Elapsed.TotalMilliseconds;
        Animate(true);
    }

    private void Animate(bool on)
    {
        if (on == _moving) return;
        _moving = on;
        if (on) CompositionTarget.Rendering += OnRendering;
        else CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? s, EventArgs e) => Tick();

    /// <summary>Une image du mouvement ; s'arrête tout seul une fois tout posé.</summary>
    private void Tick()
    {
        double t = (_clock.Elapsed.TotalMilliseconds - _start) / Motion.Time(_step).TotalMilliseconds;
        double p = Motion.Progress(_step, t), f = Math.Clamp(t * 1.6, 0, 1);
        foreach (var c in _cards)
        {
            if (c == _drag) continue; // elle suit la souris
            double M(double a, double b) => a + (b - a) * p;
            c.Now = new Rect(M(c.From.X, c.To.X), M(c.From.Y, c.To.Y), Math.Max(1, M(c.From.Width, c.To.Width)), Math.Max(1, M(c.From.Height, c.To.Height)));
            c.Fade = c.FadeFrom + (c.FadeTo - c.FadeFrom) * f;
            c.Tile?.Place(new Rect(c.Now.X * _dpi, c.Now.Y * _dpi, c.Now.Width * _dpi, c.Now.Height * _dpi), c.Fade * (c.Window.Minimized ? 0.5 : 1));
            var m = (TranslateTransform)c.Caption.RenderTransform;
            (m.X, m.Y) = (c.Now.X + (c.Now.Width - c.Caption.Width) / 2, c.Now.Bottom + 5);
            c.Caption.Opacity = c.Fade;
            c.Caption.IsHitTestVisible = !c.Leaving;
        }
        Mark();
        if (t >= 1) Animate(false);
    }

    /// <summary>Le liseré et la croix suivent la fenêtre choisie.</summary>
    private void Mark()
    {
        foreach (var c in _cards) c.Cross.Visibility = c == _selected ? Visibility.Visible : Visibility.Hidden;
        _ring.Visibility = _selected != null && !_closing && _drag == null ? Visibility.Visible : Visibility.Collapsed;
        if (_selected == null) return;
        var r = _selected.Now;
        (_ring.Width, _ring.Height) = (r.Width + 12, r.Height + 12);
        Canvas.SetLeft(_ring, r.X - 6);
        Canvas.SetTop(_ring, r.Y - 6);
    }

    private void Select(Card c)
    {
        if (c == _selected || _closing) return;
        _selected = c;
        Mark();
    }

    // ------------------------------------------------------------ clavier, souris, recherche

    private Card? Hit(Point p) => _closing ? null : Shown.FirstOrDefault(c => Rect.Inflate(c.Now, 6, 6).Contains(p)
        || new Rect(c.Now.X + (c.Now.Width - c.Caption.Width) / 2, c.Now.Bottom, c.Caption.Width, CaptionH).Contains(p));

    private bool Matches(Card c)
    {
        var q = _text.Trim();
        return q.Length == 0 || SearchWindow.Score(c.Window.Title, q) >= 0 || SearchWindow.Score(c.App, q) >= 0;
    }

    private void Search(string text)
    {
        _text = text;
        _query.Text = text;
        _pill.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _strip.Visibility = text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        _selected = null; // Entrée ouvre la première qui correspond
        Relayout(Motion.Settle);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (_closing) return;
        void Step(int dx, int dy)
        {
            var l = Shown.ToList();
            int i = WindowLayout.Neighbour(l.Select(c => c.To).ToList(), _selected == null ? -1 : l.IndexOf(_selected), dx, dy);
            if (i >= 0) Select(l[i]);
        }
        switch (e.Key)
        {
            case Key.Escape: if (_text.Length > 0) Search(""); else Leave(null); break;
            case Key.Enter: if (_selected != null) Leave(_selected); break;
            case Key.Left: Step(-1, 0); break;
            case Key.Right: Step(1, 0); break;
            case Key.Up: Step(0, -1); break;
            case Key.Down: Step(0, 1); break;
            case Key.Tab: Step((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1, 0); break;
            case Key.Delete: if (_selected != null) Shut(_selected); break;
            case Key.Back: if (_text.Length > 0) Search(_text[..^1]); break;
            default: return;
        }
        e.Handled = true;
    }

    // ------------------------------------------------------------ bureaux virtuels (la bande du haut)

    private readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 18, 0, 0) };
    private readonly List<(Guid id, FrameworkElement face, Border box)> _faces = new();
    private string _facesKey = "";
    private Guid _shownDesk;
    private long _holdUntil;
    private int _syncs;
    // Glisser une fenêtre sur un bureau
    private Card? _pressed, _drag;
    private Point _pressAt, _grab; // _grab : où la fenêtre a été saisie, en fraction de sa taille
    private Border? _target;

    /// <summary>La vue d'ensemble est ouverte : les changements de bureau s'y font, sans le glissement plein écran.</summary>
    public static bool IsOpen => _current is { _closing: false };

    /// <summary>Change de bureau sous la vue d'ensemble : ses fenêtres arrivent par le côté.</summary>
    public static void ShowDesk(Guid id, int dir)
    {
        if (_current is not { _closing: false } o) return;
        o.Hold();
        if (VirtualDesktops.Switch(id)) o.Rebuild(dir);
    }

    /// <summary>Le bureau affiché a changé autrement (bureau fermé) : on montre les fenêtres du nouveau.</summary>
    public static void DeskShown(int dir) => _current?.Rebuild(dir);

    private void Hold() => _holdUntil = Environment.TickCount64 + 800;

    private void OnDesks()
    {
        if (_closing || !_desks) return;
        var now = Desks.CurrentId;
        if (now != _shownDesk && now != Guid.Empty)
        {
            // Changé par Windows (ses raccourcis, une appli) : même chose que par Nacre
            int from = Desks.All.ToList().FindIndex(d => d.Id == _shownDesk);
            Rebuild(DeskMath.Direction(from, Desks.CurrentIndex));
        }
        else BuildDesks();
    }

    private void Rebuild(int dir)
    {
        if (_closing) return;
        Hold();
        _shownDesk = VirtualDesktops.Current();
        foreach (var c in _cards) { c.Tile?.Dispose(); _canvas.Children.Remove(c.Caption); }
        _cards.Clear();
        (_selected, _drag, _pressed) = (null, null, null);
        var windows = ListWindows();
        _before = windows.FirstOrDefault(w => !w.Minimized)?.Handle ?? IntPtr.Zero;
        foreach (var w in windows)
        {
            var c = MakeCard(w);
            (c.Now, c.Fade) = (Rect.Empty, 0);
            _cards.Add(c);
        }
        Relayout(Motion.Arrive);
        // Les fenêtres du nouveau bureau glissent depuis le côté d'où il vient
        double shift = dir * Width * 0.5;
        foreach (var c in _cards) c.Now = c.From = new Rect(c.To.X + shift, c.To.Y, c.To.Width, c.To.Height);
        foreach (var c in Enumerable.Reverse(_cards)) c.Tile = new LiveTile(_hwnd, c.Window.Handle);
        Tick();
        BuildDesks();
        // Windows a donné la main à une fenêtre du nouveau bureau : on la reprend, pour que le clavier marche encore
        var again = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        again.Tick += (_, _) => { again.Stop(); if (!_closing) { WindowOrder.Activate(_hwnd); Focus(); } };
        again.Start();
    }

    /// <summary>Une vignette par bureau (les icônes de ses fenêtres), puis « + ». Refaite seulement si quelque chose a changé.</summary>
    private void BuildDesks()
    {
        if (!_desks) return;
        var byDesk = Desks.WindowsByDesk();
        var desks = Desks.All;
        var key = _shownDesk + "|" + string.Join(";", desks.Select(d => d.Id + d.Name + ":" + string.Join(",", byDesk.GetValueOrDefault(d.Id) ?? new())));
        if (key == _facesKey) return;
        _facesKey = key;
        _strip.Children.Clear();
        _faces.Clear();
        for (int i = 0; i < desks.Count; i++)
        {
            var (face, box) = DeskFace(desks[i], i, desks.Count, byDesk.GetValueOrDefault(desks[i].Id) ?? new());
            _strip.Children.Add(face);
            _faces.Add((desks[i].Id, face, box));
        }
        var (plus, plusBox) = Face(Glyph("\uE710", 22), T("Nouveau bureau"), false, null);
        plus.MouseLeftButtonUp += (_, e) => { e.Handled = true; Desks.New(go: false); };
        _strip.Children.Add(plus);
        _faces.Add((Guid.Empty, plus, plusBox));
    }

    private (FrameworkElement, Border) DeskFace(Desk d, int index, int count, List<IntPtr> windows)
    {
        var icons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = DeskW - 16 };
        foreach (var h in windows.Take(8))
            icons.Children.Add(new Image { Source = App.Current.FaceOf(h, "").icon, Width = 22, Height = 22, Margin = new Thickness(3) });
        if (windows.Count == 0) icons.Children.Add(new TextBlock { Text = T("Aucune fenêtre"), FontSize = 12, Opacity = 0.55 });
        Button? cross = null;
        if (count > 1)
        {
            cross = new Button
            {
                Style = (Style)FindResource("Flat"), Width = 24, Height = 24, Margin = new Thickness(0, -8, -8, 0), ToolTip = T("Fermer ce bureau"),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Hidden, Focusable = false,
                Content = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Color.FromArgb(0xD0, 0x30, 0x30, 0x38)), Child = Glyph("\uE711", 10) },
            };
            cross.Click += (_, _) => Desks.Close(Desks.All.ToList().FindIndex(x => x.Id == d.Id));
        }
        var (face, box) = Face(icons, DeskMath.Name(d.Name, index), d.Id == _shownDesk, cross);
        face.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            int i = Desks.All.ToList().FindIndex(x => x.Id == d.Id);
            if (d.Id != _shownDesk && i >= 0) Desks.GoTo(i);
        };
        return (face, box);
    }

    /// <summary>Une vignette : un cadre aux couleurs de l'ambiance (liseré de couleur pour le bureau affiché) et son nom dessous.</summary>
    private (FrameworkElement, Border) Face(UIElement inside, string name, bool current, Button? cross)
    {
        var box = new Border { Width = DeskW, Height = DeskH, BorderThickness = new Thickness(current ? 2 : 1), Child = inside };
        box.SetResourceReference(Border.BackgroundProperty, "PanelBack");
        box.SetResourceReference(Border.BorderBrushProperty, current ? "Accent" : "PanelEdge");
        box.SetResourceReference(Border.CornerRadiusProperty, "ItemRadius");
        var grid = new Grid { Children = { box } };
        if (cross != null) grid.Children.Add(cross);
        var label = new TextBlock
        {
            Text = name, FontSize = 13, Margin = new Thickness(0, 7, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = DeskW,
            TextTrimming = TextTrimming.CharacterEllipsis, Opacity = current ? 1 : 0.78, FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal,
        };
        var zoom = new ScaleTransform(1, 1);
        var face = new StackPanel
        {
            Margin = new Thickness(9, 0, 9, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand, Children = { grid, label },
            RenderTransform = zoom, RenderTransformOrigin = new Point(0.5, 0.4),
        };
        face.MouseEnter += (_, _) => { Motion.Scale(zoom, Motion.Settle, 1.05); if (cross != null) cross.Visibility = Visibility.Visible; };
        face.MouseLeave += (_, _) => { Motion.Scale(zoom, Motion.Settle, 1); if (cross != null) cross.Visibility = Visibility.Hidden; };
        return (face, box);
    }

    /// <summary>La vignette sous la souris (Guid.Empty = « Nouveau bureau »), avec sa place à l'écran.</summary>
    private (Guid id, Border box, Rect at)? DeskAt(Point p)
    {
        foreach (var (id, face, box) in _faces)
        {
            if (!face.IsVisible) continue;
            var r = box.TransformToAncestor(_root).TransformBounds(new Rect(box.RenderSize));
            if (Rect.Inflate(r, 10, 14).Contains(p)) return (id, box, r);
        }
        return null;
    }

    private void StartDrag(Card c, Point p)
    {
        _drag = c;
        _grab = new Point((p.X - c.Now.X) / Math.Max(1, c.Now.Width), (p.Y - c.Now.Y) / Math.Max(1, c.Now.Height));
        _canvas.CaptureMouse();
        c.Caption.Opacity = 0;
        c.Tile?.Raise();
        Mark();
        Drag(p);
    }

    /// <summary>La fenêtre saisie suit la souris, en petit ; la vignette visée s'éclaire.</summary>
    private void Drag(Point p)
    {
        if (_drag is not { } c) return;
        double s = Math.Min(1, 240 / Math.Max(1, c.To.Width)), w = c.To.Width * s, h = c.To.Height * s;
        c.Now = new Rect(p.X - _grab.X * w, p.Y - _grab.Y * h, w, h);
        c.Tile?.Place(new Rect(c.Now.X * _dpi, c.Now.Y * _dpi, c.Now.Width * _dpi, c.Now.Height * _dpi), 0.92);
        var over = DeskAt(p) is { } t && t.id != _shownDesk ? t.box : null;
        if (over == _target) return;
        _target?.SetResourceReference(Border.BorderBrushProperty, _faces.FirstOrDefault(f => f.box == _target).id == _shownDesk ? "Accent" : "PanelEdge");
        _target = over;
        _target?.SetResourceReference(Border.BorderBrushProperty, "Accent");
    }

    private void Drop(Point p)
    {
        var c = _drag!;
        _drag = null;
        _canvas.ReleaseMouseCapture();
        _target = null;
        if (DeskAt(p) is { } t && t.id != _shownDesk)
        {
            var id = t.id == Guid.Empty ? Desks.New(go: false) : t.id;
            if (SendTo(c, id)) return;
        }
        BuildDesks();
        Relayout(Motion.Settle); // lâchée ailleurs : elle retourne à sa place
    }

    /// <summary>Envoie la fenêtre sur un autre bureau : elle file vers sa vignette et les autres se resserrent.</summary>
    private bool SendTo(Card c, Guid id)
    {
        if (!Desks.Move(c.Window.Handle, id)) return false;
        _facesKey = "";
        BuildDesks();
        _header.UpdateLayout();
        c.Moved = true;
        Relayout(Motion.Settle);
        var face = _faces.FirstOrDefault(f => f.id == id).box;
        var into = face?.IsVisible == true ? face.TransformToAncestor(_root).TransformBounds(new Rect(face.RenderSize)) : new Rect(c.Now.X, -c.Now.Height, c.Now.Width, c.Now.Height);
        var small = new Rect(into.X + into.Width * 0.3, into.Y + into.Height * 0.3, into.Width * 0.4, into.Height * 0.4);
        (c.From, c.To, c.FadeFrom, c.FadeTo) = (c.Now, small, c.Fade, 0);
        return true;
    }

    /// <summary>Clic droit sur une fenêtre : l'envoyer sur un autre bureau, ou la fermer.</summary>
    private void MoveMenu(Card c)
    {
        Select(c);
        var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        var to = new MenuItem { Header = T("Déplacer vers"), Icon = BarWindow.GlyphText("\uE7C4", 14) };
        for (int i = 0; i < Desks.All.Count; i++)
        {
            var d = Desks.All[i];
            if (d.Id == _shownDesk) continue;
            var item = new MenuItem { Header = MenuMath.Plain(DeskMath.Name(d.Name, i)) };
            item.Click += (_, _) => SendTo(c, d.Id);
            to.Items.Add(item);
        }
        if (to.Items.Count > 0) to.Items.Add(new Separator());
        var fresh = new MenuItem { Header = T("Nouveau bureau"), Icon = BarWindow.GlyphText("\uE710", 14) };
        fresh.Click += (_, _) => { var id = Desks.New(go: false); if (id != Guid.Empty) SendTo(c, id); };
        to.Items.Add(fresh);
        var shut = new MenuItem { Header = T("Fermer la fenêtre"), Icon = BarWindow.GlyphText("\uE711", 14) };
        shut.Click += (_, _) => Shut(c);
        menu.Items.Add(to);
        menu.Items.Add(shut);
        menu.IsOpen = true;
    }

    // ------------------------------------------------------------ fermeture

    /// <summary>
    /// Referme la vue : les images retournent à leur place. <paramref name="pick"/> : la fenêtre où aller (null = celle d'avant).
    /// </summary>
    private void Leave(Card? pick, bool refocus = true)
    {
        if (_closing) return;
        _closing = true;
        _refresh.Stop();
        pick?.Tile?.Raise();
        var target = pick?.Window.Handle ?? (refocus && IsWindowVisible(_before) && !IsIconic(_before) ? _before : IntPtr.Zero);
        if (target != IntPtr.Zero) WindowOrder.Activate(target);
        foreach (var c in _cards)
        {
            bool stays = c == pick || !c.Leaving && !c.Window.Minimized;
            (c.From, c.To, c.FadeFrom, c.FadeTo) = (c.Now, stays ? RealPlace(c.Window.Handle) : c.Now, c.Fade, stays ? 1 : 0);
        }
        Go(Motion.Enter);
        Motion.Run(_glass, Glass.BlurOpacityProperty, Motion.Enter, 0);
        Motion.Run(_root, OpacityProperty, Motion.Enter, 0, then: Close);
    }
}
