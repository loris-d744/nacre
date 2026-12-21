using System.Diagnostics;
using System.Runtime.InteropServices;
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
/// Le sélecteur Alt+Tab : un carrousel d'aperçus en direct, la fenêtre choisie en grand au milieu.
/// Il ne prend jamais la main sur le clavier (les touches arrivent par <see cref="KeyHook"/>), donc un jeu ou une vidéo
/// derrière lui n'est pas dérangé tant qu'on n'a pas choisi. Un appui très rapide change de fenêtre sans rien afficher.
/// </summary>
public sealed class SwitcherWindow : Window
{
    /// <summary>Alt relâché avant ce temps (ms) : on change de fenêtre sans montrer le carrousel.</summary>
    private const int QuickMs = 130;
    private const double TitleH = 64, IconsH = 52, Pad = 26, Gap = 22;

    private sealed class Card
    {
        public required SwitchWindow Window;
        public required double Aspect;
        public required FrameworkElement Badge;
        public required ImageSource? Icon;
        public required string App;
        public LiveTile? Tile;
    }

    private readonly Action _stopKeys;
    private readonly DispatcherTimer _delay = new(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(QuickMs) };
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly Canvas _canvas = new() { Background = Brushes.Transparent, ClipToBounds = true };
    private readonly Border _ring = new() { BorderThickness = new Thickness(3), IsHitTestVisible = false };
    private readonly Image _icon = new() { Width = 26, Height = 26, Margin = new Thickness(0, 0, 11, 0) };
    private readonly TextBlock _title = new() { FontSize = 18, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _root = new() { RenderTransformOrigin = new Point(0.5, 0.5) };
    private readonly ScaleTransform _zoom = new(1, 1);

    private List<SwitchWindow> _list = new();
    private readonly List<Card> _cards = new();
    private int _index = -1;
    private Size _area;
    private TilePlace[] _places = Array.Empty<TilePlace>();
    private double[] _aspects = Array.Empty<double>(); // proportions des fenêtres, calculées une fois par ouverture
    private double _dpi = 1;
    private IntPtr _hwnd, _before;   // _before : la fenêtre devant quand le choix a commencé

    // Mouvement en cours : d'une position du carrousel à l'autre, et l'ouverture
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _from, _now, _moveStart, _openStart;
    private bool _moving;

    /// <summary>Un choix est en cours (affiché ou pas encore).</summary>
    private bool _choosing;

    /// <param name="stopKeys">Prévient le crochet clavier que le choix est fini.</param>
    public SwitcherWindow(Action stopKeys)
    {
        _stopKeys = stopKeys;
        Title = T("Nacre — choisir une fenêtre");
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Background = Brushes.Transparent;
        Foreground = (Brush)FindResource("TextMain");
        SetResourceReference(FontFamilyProperty, "UiFont");
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

        var head = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Height = TitleH, IsHitTestVisible = false, Children = { _icon, _title },
        };
        _ring.SetResourceReference(Border.BorderBrushProperty, "Accent");
        // Un voile sombre sur le verre : le titre reste lisible devant une page blanche
        var veil = new Border { Background = new SolidColorBrush(Color.FromArgb(0x59, 0x0C, 0x0E, 0x14)), IsHitTestVisible = false };
        _root.Children.Add(new Glass { CornerRadius = 30, Body = new Grid { Children = { veil, _canvas, head } } });
        _root.RenderTransform = _zoom;
        Content = _root;

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64() | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
            var source = HwndSource.FromHwnd(_hwnd);
            MakeSeeThrough(source);
            // Un clic ne lui donne pas la main
            source.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) =>
            {
                if (msg != 0x21 /* WM_MOUSEACTIVATE */) return IntPtr.Zero;
                handled = true;
                return new IntPtr(3) /* MA_NOACTIVATE */;
            });
        };
        _delay.Tick += (_, _) => Reveal();
        // Sécurité : Alt relâché sans que Nacre l'ait su (écran de verrouillage, fenêtre administrateur) : on abandonne
        _watch.Tick += (_, _) => { if ((GetAsyncKeyState(KeyLogic.Alt) & 0x8000) == 0) Stop(); else Prune(); };
        _canvas.MouseLeftButtonUp += (_, e) => { if (Hit(e.GetPosition(_canvas)) is int i) { _index = i; Pick(); } };
        _canvas.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle && Hit(e.GetPosition(_canvas)) is int i) WindowTracker.Close(_list[i].Handle); };
        _canvas.MouseMove += (_, e) => _canvas.Cursor = Hit(e.GetPosition(_canvas)) != null ? Cursors.Hand : null;
        MouseWheel += (_, e) => Step(e.Delta > 0 ? -1 : 1);
    }

    // ------------------------------------------------------------ commandes

    public void Run(KeyCommand command)
    {
        switch (command)
        {
            case KeyCommand.Begin: Begin(back: false); break;
            case KeyCommand.BeginBack: Begin(back: true); break;
            case KeyCommand.Next: Step(1); break;
            case KeyCommand.Previous: Step(-1); break;
            case KeyCommand.First: GoTo(0); break;
            case KeyCommand.Last: GoTo(_list.Count - 1); break;
            case KeyCommand.Pick: Pick(); break;
            case KeyCommand.Cancel: Stop(); break;
            case KeyCommand.CloseWindow:
                if (!_choosing || _index < 0) break;
                WindowTracker.Close(_list[_index].Handle); // Prune la retire une fois vraiment fermée
                Reveal();
                break;
        }
    }

    private void Begin(bool back)
    {
        Clear();
        _before = GetForegroundWindow();
        _list = WindowOrder.Current();
        _index = WindowOrder.Start(_list, WindowOrder.Foreground(), back);
        _choosing = true;
        _delay.Start();
    }

    private void Step(int by)
    {
        if (_choosing && _list.Count > 0) GoTo((_index + by + _list.Count) % _list.Count);
    }

    private void GoTo(int index)
    {
        if (!_choosing || index < 0 || index >= _list.Count) return;
        _index = index;
        if (!IsVisible) { Reveal(); return; } // un 2e appui : on cherche, le carrousel se montre tout de suite
        ShowTitle();
        Move();
    }

    private void Pick()
    {
        if (!_choosing) return;
        var target = _index >= 0 && _index < _list.Count ? _list[_index].Handle : IntPtr.Zero;
        Stop();
        if (target != IntPtr.Zero) WindowOrder.Activate(target);
    }

    /// <summary>Range tout, sans changer de fenêtre.</summary>
    public void Stop()
    {
        if (_choosing) _stopKeys();
        Clear();
    }

    private void Clear()
    {
        _choosing = false;
        _delay.Stop();
        _watch.Stop();
        Animate(false);
        foreach (var c in _cards) c.Tile?.Dispose(); // plus aucune image en direct dès que rien n'est affiché
        _cards.Clear();
        _canvas.Children.Clear();
        _icon.Source = null;
        _places = Array.Empty<TilePlace>();
        if (!IsVisible) return;
        Hide();
        Memory.TrimSoon(20); // rend la mémoire des aperçus une fois qu'on ne change plus de fenêtre
    }

    /// <summary>Une autre fenêtre est passée devant pendant le choix.</summary>
    public void ForegroundChanged(IntPtr h)
    {
        if (_choosing && h != _before && h != _hwnd) Stop();
    }

    // ------------------------------------------------------------ affichage

    private void Reveal()
    {
        _delay.Stop();
        if (!_choosing || _list.Count == 0 || IsVisible) return;
        new WindowInteropHelper(this).EnsureHandle();
        EnableWindow(_hwnd, true); // une fenêtre « modale » de Nacre (les Paramètres) bloque la souris des autres
        _canvas.Children.Add(_ring);
        foreach (var w in _list) _cards.Add(MakeCard(w));
        _aspects = _cards.Select(c => c.Aspect).ToArray();
        _dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        Arrange();
        ShowTitle();
        _from = _now = _index;
        _openStart = _moveStart = _clock.Elapsed.TotalMilliseconds;
        Tick(); // tout est en place avant la première image
        Show();
        SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        foreach (var c in _cards) c.Tile = new LiveTile(_hwnd, c.Window.Handle);
        Animate(true);
        _watch.Start();
    }

    private Card MakeCard(SwitchWindow w)
    {
        var (name, icon) = App.Current.FaceOf(w.Handle, w.Title);
        var b = WindowOrder.Bounds(w.Handle);
        var badge = new Image { Source = icon, Width = 30, Height = 30, IsHitTestVisible = false, RenderTransform = new TranslateTransform() };
        _canvas.Children.Add(badge);
        return new Card { Window = w, Aspect = b.Width / b.Height, Badge = badge, Icon = icon, App = name };
    }

    /// <summary>Taille du panneau, selon l'écran et les fenêtres (inchangée pendant qu'on fait défiler).</summary>
    private void Arrange()
    {
        double tall = Math.Clamp(SystemParameters.PrimaryScreenHeight * 0.4, 220, 560);
        var room = new Size(Math.Min(SafeArea.Width * 0.9, 2300) - 2 * Pad, tall);
        double needed = WindowLayout.CarouselWidth(_aspects, room, Gap);
        _area = new Size(Math.Max(Math.Min(420, room.Width), needed), tall);
        _root.Width = Width = _area.Width + 2 * Pad;
        _root.Height = Height = TitleH + _area.Height + IconsH;
        Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
        Top = (SystemParameters.PrimaryScreenHeight - Height) / 2;
        _title.MaxWidth = _area.Width - 60;
        _ring.CornerRadius = new CornerRadius(Glass.Roundness < 0.4 ? 0 : 13);
    }

    private void ShowTitle()
    {
        if (_index < 0 || _index >= _cards.Count) return;
        var c = _cards[_index];
        _icon.Source = c.Icon;
        _icon.Visibility = c.Icon == null ? Visibility.Collapsed : Visibility.Visible;
        _title.Text = string.IsNullOrWhiteSpace(c.Window.Title) ? c.App : c.Window.Title;
    }

    // ------------------------------------------------------------ mouvement

    private void Move()
    {
        _from = _now;
        _moveStart = _clock.Elapsed.TotalMilliseconds;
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

    /// <summary>Une image du mouvement ; s'arrête tout seul une fois posé (plus rien ne tourne).</summary>
    private void Tick()
    {
        if (_cards.Count == 0) return;
        double ms = _clock.Elapsed.TotalMilliseconds;
        double Done(double since, MotionStep step) => (ms - since) / Motion.Time(step).TotalMilliseconds;
        double t = Done(_moveStart, Motion.Settle), o = Done(_openStart, Motion.Pop), f = Done(_openStart, Motion.FadeFast);
        _now = _from + (_index - _from) * Motion.Progress(Motion.Settle, t);
        double open = 0.92 + 0.08 * Motion.Progress(Motion.Pop, o), fade = Motion.Progress(Motion.FadeFast, f);
        _zoom.ScaleX = _zoom.ScaleY = open;
        _root.Opacity = fade;
        Draw(open, fade);
        Glass.SyncFloating();
        if (t >= 1 && o >= 1 && f >= 1) Animate(false);
    }

    private void Draw(double open, double fade)
    {
        _places = WindowLayout.Carousel(_aspects, _now, _area, Gap);
        double dpi = _dpi;
        double cx = Width / 2, cy = Height / 2;
        for (int i = 0; i < _cards.Count; i++)
        {
            var (r, opacity) = _places[i];
            r.Offset(Pad, TitleH);
            var c = _cards[i];
            // L'image grandit avec le panneau ; en pixels de l'écran
            c.Tile?.Place(new Rect((Left + cx + (r.X - cx) * open) * dpi, (Top + cy + (r.Y - cy) * open) * dpi, r.Width * open * dpi, r.Height * open * dpi),
                opacity * fade * (c.Window.Minimized ? 0.5 : 1));
            var move = (TranslateTransform)c.Badge.RenderTransform;
            (move.X, move.Y) = (r.X + r.Width / 2 - 15, TitleH + _area.Height + 11);
            c.Badge.Opacity = opacity * (c.Window.Minimized ? 0.55 : 1);
        }
        // Le liseré suit la fenêtre choisie, même entre deux
        int low = Math.Clamp((int)Math.Floor(_now), 0, _cards.Count - 1), high = Math.Min(low + 1, _cards.Count - 1);
        double k = Math.Clamp(_now - low, 0, 1);
        Rect a = _places[low].Rect, b = _places[high].Rect;
        (_ring.Width, _ring.Height) = (a.Width + (b.Width - a.Width) * k + 12, a.Height + (b.Height - a.Height) * k + 12);
        Canvas.SetLeft(_ring, Pad + (_area.Width - _ring.Width) / 2);
        Canvas.SetTop(_ring, TitleH + (_area.Height - _ring.Height) / 2);
    }

    // ------------------------------------------------------------ souris, fermeture d'une fenêtre

    private int? Hit(Point p)
    {
        p.Offset(-Pad, -TitleH);
        for (int i = 0; i < _places.Length; i++)
            if (_places[i].Opacity > 0.1 && _places[i].Rect.Contains(p)) return i;
        return null;
    }

    /// <summary>Les fenêtres fermées pendant le choix quittent le carrousel.</summary>
    private void Prune()
    {
        for (int i = _list.Count - 1; i >= 0; i--)
        {
            if (WindowTracker.IsAlive(_list[i].Handle)) continue;
            _cards[i].Tile?.Dispose();
            _canvas.Children.Remove(_cards[i].Badge);
            _cards.RemoveAt(i);
            _aspects = _cards.Select(c => c.Aspect).ToArray();
            _list.RemoveAt(i);
            if (_list.Count == 0) { Stop(); return; }
            if (i < _index || _index >= _list.Count) _index = Math.Max(0, _index - 1);
            _now = Math.Min(_now, _list.Count - 1);
            ShowTitle();
            Move();
        }
    }

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern bool EnableWindow(IntPtr h, bool on);
}
