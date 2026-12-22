using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Nacre.Services;
using static Nacre.Native.NativeMethods;

namespace Nacre.Views;

/// <summary>
/// Les zones d'accrochage, posées sur la zone de travail pendant qu'on glisse une fenêtre avec Maj : chaque zone en verre
/// discret, celle visée à la couleur de l'ambiance (elle glisse d'une zone à l'autre). Sert aussi à montrer un instant la
/// place choisie avec Windows + flèches. La souris la traverse, elle ne prend jamais la main.
/// </summary>
internal sealed class SnapOverlay : Window
{
    private const double Gap = 8; // espace entre les zones dessinées (les fenêtres, elles, se touchent)
    private readonly Canvas _canvas = new();
    private readonly List<Border> _zones = new();
    private readonly Border _target = new() { BorderThickness = new Thickness(3), Opacity = 0, IsHitTestVisible = false };
    private IntPtr _hwnd;
    private RECT _work;
    private RECT[] _shown = Array.Empty<RECT>();
    private RECT? _aim;
    private IntPtr _below;
    private bool _open;
    private readonly System.Windows.Threading.DispatcherTimer _flashEnd = new();

    public SnapOverlay()
    {
        Title = "Nacre — zones";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        // Pas de « AllowsTransparency » : une fenêtre de tout l'écran serait alors redessinée sans la carte graphique à chaque
        // image (mesuré : 0,35 s de processeur par glisser, 95 Mo). Le fond transparent vient de DWM (MakeSeeThrough).
        ShowInTaskbar = false;
        ShowActivated = false;
        Background = Brushes.Transparent;
        IsHitTestVisible = false;
        _target.SetResourceReference(Border.BorderBrushProperty, "Accent");
        _target.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
        _target.SetResourceReference(Border.CornerRadiusProperty, "PanelRadius");
        _canvas.Children.Add(_target);
        Content = _canvas;
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            const long WS_EX_TRANSPARENT = 0x20;
            SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64() | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT));
            var source = HwndSource.FromHwnd(_hwnd);
            MakeSeeThrough(source);
            // Un clic ne lui donne jamais la main
            source.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) =>
            {
                if (msg != 0x21 /* WM_MOUSEACTIVATE */) return IntPtr.Zero;
                handled = true;
                return new IntPtr(3) /* MA_NOACTIVATE */;
            });
        };
        _flashEnd.Tick += (_, _) => { _flashEnd.Stop(); HideZones(); };
    }

    /// <summary>
    /// Pendant l'éclair, la fenêtre se limite à un cadre fin autour de la place choisie : le calque n'est pas « traversable »
    /// (WPF refuse WS_EX_LAYERED sans « AllowsTransparency », trop coûteux), un clic dans la fenêtre rangée l'atteint donc quand même.
    /// Null : toute la zone de travail (pendant un glissement, la souris appartient de toute façon à Windows).
    /// </summary>
    private void Shape(RECT? ring)
    {
        if (ring is not RECT r) { if (_shaped) SetWindowRgn(_hwnd, IntPtr.Zero, true); _shaped = false; return; }
        int band = (int)Math.Ceiling(12 * Scale);
        int l = r.Left - _work.Left, t = r.Top - _work.Top, w = r.Right - _work.Left, b = r.Bottom - _work.Top;
        var outer = CreateRectRgn(l, t, w, b);
        var inner = CreateRectRgn(l + band, t + band, w - band, b - band);
        CombineRgn(outer, outer, inner, 4 /* RGN_DIFF */);
        DeleteObject(inner);
        SetWindowRgn(_hwnd, outer, true); // Windows garde la région et la libérera
        _shaped = true;
    }

    private bool _shaped;

    /// <summary>Visible, ou en train d'apparaître.</summary>
    public bool IsOpen => _open;

    private double Scale => _hwnd != IntPtr.Zero ? VisualTreeHelper.GetDpi(this).DpiScaleX : 1;

    /// <summary>Montre les zones (en pixels de l'écran) et celle visée (null : aucune), juste derrière la fenêtre <paramref name="below"/>.</summary>
    public void ShowZones(RECT work, RECT[] zones, RECT? aim, IntPtr below)
    {
        _flashEnd.Stop();
        Open(work, below);
        Shape(null);
        if (!ReferenceEquals(_shown, zones) && !_shown.SequenceEqual(zones))
        {
            _shown = zones;
            foreach (var z in _zones) _canvas.Children.Remove(z);
            _zones.Clear();
            foreach (var z in zones)
            {
                var b = new Border { BorderThickness = new Thickness(1.5), Background = new SolidColorBrush(Color.FromArgb(0x38, 0x10, 0x12, 0x18)) };
                b.SetResourceReference(Border.BorderBrushProperty, "PanelEdge");
                b.SetResourceReference(Border.CornerRadiusProperty, "PanelRadius");
                Put(b, z);
                _zones.Add(b);
                _canvas.Children.Insert(0, b);
                Motion.Run(b, OpacityProperty, Motion.Fade, 1, from: 0);
            }
        }
        Aim(aim);
    }

    /// <summary>Montre un instant la place où une fenêtre vient d'être rangée (Windows + flèches).</summary>
    public void Flash(RECT target, IntPtr below)
    {
        var (work, _) = WindowSnap.WorkArea(MonitorFromRect(ref target, 2));
        if (!_open) _aim = null;
        Open(work, below);
        Shape(target);
        foreach (var z in _zones) _canvas.Children.Remove(z);
        _zones.Clear();
        _shown = Array.Empty<RECT>();
        Aim(target);
        _flashEnd.Interval = Motion.Time(Motion.FadeSlow) + TimeSpan.FromMilliseconds(120);
        _flashEnd.Start();
    }

    public void HideZones()
    {
        if (!_open) return;
        _open = false;
        _aim = null;
        _shown = Array.Empty<RECT>();
        Motion.Run(_canvas, OpacityProperty, Motion.Fade, 0, then: () =>
        {
            if (_open) return;
            foreach (var z in _zones) _canvas.Children.Remove(z);
            _zones.Clear();
            _target.BeginAnimation(OpacityProperty, null);
            _target.Opacity = 0;
            Hide();
        });
    }

    private void Open(RECT work, IntPtr below)
    {
        if (!IsVisible) { _canvas.BeginAnimation(OpacityProperty, null); _canvas.Opacity = 0; Show(); }
        if (!_open || !work.Equals(_work) || below != _below)
        {
            _work = work;
            _below = below;
            // Juste derrière la fenêtre rangée : elle reste nette, les zones autour. Taille posée en pixels par Windows :
            // WPF compterait autrement sur un écran agrandi (125 %, 150 %…)
            SetWindowPos(_hwnd, below != IntPtr.Zero ? below : HWND_TOPMOST, work.Left, work.Top, work.Right - work.Left, work.Bottom - work.Top, SWP_NOACTIVATE | SWP_SHOWWINDOW | 0x200 /* NOOWNERZORDER */);
        }
        if (!_open) { _open = true; Motion.Run(_canvas, OpacityProperty, Motion.FadeFast, 1); }
    }

    private void Aim(RECT? aim)
    {
        if (Nullable.Equals(aim, _aim)) return;
        bool from = _aim == null;
        _aim = aim;
        if (aim is not RECT r) { Motion.Run(_target, OpacityProperty, Motion.FadeFast, 0); return; }
        double s = Scale;
        double x = (r.Left - _work.Left) / s + Gap / 2, y = (r.Top - _work.Top) / s + Gap / 2;
        double w = Math.Max(0, (r.Right - r.Left) / s - Gap), h = Math.Max(0, (r.Bottom - r.Top) / s - Gap);
        if (from)
        {
            // Première zone visée : elle apparaît sur place, en grandissant un peu
            foreach (var p in new[] { Canvas.LeftProperty, Canvas.TopProperty, WidthProperty, HeightProperty }) _target.BeginAnimation(p, null);
            const double grow = 0.04;
            Canvas.SetLeft(_target, x + w * grow / 2); Canvas.SetTop(_target, y + h * grow / 2);
            _target.Width = w * (1 - grow); _target.Height = h * (1 - grow);
            Motion.Run(_target, OpacityProperty, Motion.FadeFast, 1);
        }
        // Puis elle glisse d'une zone à l'autre, avec le mouvement de l'ambiance
        Motion.Run(_target, Canvas.LeftProperty, Motion.Settle, x);
        Motion.Run(_target, Canvas.TopProperty, Motion.Settle, y);
        Motion.Run(_target, WidthProperty, Motion.Settle, w);
        Motion.Run(_target, HeightProperty, Motion.Settle, h);
    }

    private void Put(FrameworkElement e, RECT r)
    {
        double s = Scale;
        Canvas.SetLeft(e, (r.Left - _work.Left) / s + Gap / 2);
        Canvas.SetTop(e, (r.Top - _work.Top) / s + Gap / 2);
        e.Width = Math.Max(0, (r.Right - r.Left) / s - Gap);
        e.Height = Math.Max(0, (r.Bottom - r.Top) / s - Gap);
    }

    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hwnd, IntPtr rgn, bool redraw);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
    [DllImport("gdi32.dll")] private static extern int CombineRgn(IntPtr dest, IntPtr a, IntPtr b, int mode);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr o);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr MonitorFromRect(ref RECT r, uint flags);
}
