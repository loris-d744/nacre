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
/// <para>Pour les bureaux virtuels (tâche 3) : la bande du haut (<see cref="_header"/>) leur est réservée,
/// <see cref="ListWindows"/> choisit les fenêtres à montrer (celles d'un seul bureau) et <see cref="Sync"/> passe en douceur
/// d'une liste à l'autre.</para>
/// </summary>
public sealed class OverviewWindow : Window
{
    private const double HeaderH = 84, CaptionH = 34, Gap = 30;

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
    }

    private static OverviewWindow? _current;

    private readonly Grid _root = new() { Opacity = 0 };
    private readonly Canvas _canvas = new() { Background = Brushes.Transparent };
    /// <summary>La bande du haut : la recherche pour l'instant, les bureaux virtuels plus tard.</summary>
    private readonly Grid _header = new() { Height = HeaderH, VerticalAlignment = VerticalAlignment.Top };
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
        _header.Children.Add(_pill);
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
        Deactivated += (_, _) => { if (_ready) Leave(null, refocus: false); };
        PreviewKeyDown += OnKey;
        PreviewTextInput += (_, e) =>
        {
            if (!_closing && e.Text.Length > 0 && !char.IsControl(e.Text[0]) && (_text.Length > 0 || e.Text != " ")) Search(_text + e.Text);
            e.Handled = true;
        };
        _canvas.MouseMove += (_, e) =>
        {
            var c = Hit(e.GetPosition(_canvas));
            _canvas.Cursor = c != null ? Cursors.Hand : null;
            // Un aperçu qui glisse sous une souris immobile ne change pas le choix
            var at = PointToScreen(e.GetPosition(this));
            if (c != null && _mouse is { } last && (at - last).Length > 2) Select(c);
            if (_mouse is not { } m || (at - m).Length > 2) _mouse = at;
        };
        _canvas.MouseLeftButtonUp += (_, e) => Leave(Hit(e.GetPosition(_canvas)));
        _canvas.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle && Hit(e.GetPosition(_canvas)) is { } c) Shut(c); };
        _refresh.Tick += (_, _) => Sync();
        Closed += (_, _) =>
        {
            _closing = true;
            _refresh.Stop();
            Animate(false);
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

    /// <summary>Les fenêtres à montrer. Les bureaux virtuels (tâche 3) donneront ici celles du bureau regardé.</summary>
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
        foreach (var c in _cards.Where(c => now.All(w => w.Handle != c.Window.Handle)).ToList()) { Remove(c); changed = true; }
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
        foreach (var c in _cards) c.Leaving = !Matches(c);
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
        foreach (var c in _cards.Where(c => c.Leaving)) (c.From, c.To, c.FadeFrom, c.FadeTo) = (c.Now, c.Now, c.Fade, 0);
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
        _ring.Visibility = _selected != null && !_closing ? Visibility.Visible : Visibility.Collapsed;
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
