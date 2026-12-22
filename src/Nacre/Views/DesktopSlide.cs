using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Nacre.Services;

namespace Nacre.Views;

/// <summary>
/// Le passage d'un bureau virtuel à l'autre : l'écran glisse comme une page qu'on tourne.
/// <para>On photographie l'écran, on le pose par-dessus tout, on change de bureau dessous (instantanément), on photographie le
/// nouveau bureau à travers cette fenêtre (elle est exclue des captures), puis les deux images glissent côte à côte.
/// Le dock, la barre et les autres fenêtres de Nacre (présentes sur tous les bureaux) restent immobiles au-dessus.</para>
/// Réglage « Animations : aucune », ou photo impossible : on change de bureau tout de suite, sans rien montrer.
/// </summary>
internal sealed class DesktopSlide : Window
{
    private const uint WDA_NONE = 0, WDA_EXCLUDEFROMCAPTURE = 0x11;
    private const double Gutter = 36; // la petite ombre entre les deux pages

    private static DesktopSlide? _running;

    private readonly Canvas _strip = new();
    private readonly TranslateTransform _move = new();
    private readonly int _dir;
    private IntPtr _hwnd;
    private volatile bool _done;

    /// <summary>Change de bureau avec le glissement. <paramref name="dir"/> : +1 = le nouveau arrive par la droite.</summary>
    public static void Run(int dir, Func<bool> change)
    {
        _running?.Finish();
        Desks.Trace($"Slide sens={dir} sansAnim={Theme.NoAnimation}");
        if (dir == 0 || Theme.NoAnimation) { change(); return; }
        var keep = OwnWindowsOnTop();
        BitmapSource? before = null;
        try
        {
            Exclude(keep, true);
            before = Capture();
        }
        finally { if (before == null) Exclude(keep, false); }
        Desks.Trace($"photo avant : {(before == null ? "ratée" : "ok")}, {keep.Count} fenêtres de Nacre devant");
        if (before == null) { change(); return; }

        var slide = new DesktopSlide(before, dir) { _change = change, _keep = keep };
        _running = slide;
        // On ne change de bureau qu'une fois l'image vraiment à l'écran : sinon le nouveau bureau se verrait un instant
        slide.ContentRendered += (_, _) =>
        {
            DwmFlush();
            if (slide._done) return;
            // Le dock et les petits docks restent au-dessus de l'image
            foreach (var h in Enumerable.Reverse(keep)) SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, 0x213 /* NOSIZE | NOMOVE | NOACTIVATE | NOOWNERZORDER */);
            if (!slide.Change()) { slide.Finish(); return; }
            Then(slide, keep);
        };
        slide.Show();
    }

    private Func<bool>? _change;
    private List<IntPtr> _keep = new();

    /// <summary>Change de bureau, une seule fois (même si le glissement est interrompu avant).</summary>
    private bool Change()
    {
        var c = _change;
        _change = null;
        try { return c?.Invoke() ?? true; }
        catch (Exception ex) { App.Log(ex); return false; }
    }

    private static void Then(DesktopSlide slide, List<IntPtr> keep)
    {
        // Laisser au nouveau bureau le temps de se dessiner, puis le photographier à travers l'image
        var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70) };
        wait.Tick += (_, _) =>
        {
            wait.Stop();
            if (slide._done) return;
            BitmapSource? after = null;
            try { DwmFlush(); after = Capture(); }
            catch (Exception ex) { App.Log(ex); }
            finally { Exclude(keep, false); }
            Desks.Trace($"photo après : {(after == null ? "ratée" : "ok")}");
            if (after == null) slide.Finish();
            else slide.Go(after);
        };
        wait.Start();
    }

    private DesktopSlide(BitmapSource before, int dir)
    {
        _dir = dir;
        Title = "Nacre — bureaux";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Background = Brushes.Black;
        (Left, Top, Width, Height) = (0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
        _strip.RenderTransform = _move;
        _strip.Children.Add(Page(before, 0));
        Content = _strip;
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            const long WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
            SetWindowLongPtr(_hwnd, -20, new IntPtr(GetWindowLongPtr(_hwnd, -20).ToInt64() | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
            SetWindowDisplayAffinity(_hwnd, WDA_EXCLUDEFROMCAPTURE);
        };
        Closed += (_, _) => { if (ReferenceEquals(_running, this)) _running = null; Memory.TrimSoon(); };
    }

    private UIElement Page(BitmapSource image, double x)
    {
        var page = new Image { Source = image, Width = Width, Height = Height, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(page, BitmapScalingMode.LowQuality); // même taille que l'écran : rien à lisser
        Canvas.SetLeft(page, x);
        return page;
    }

    /// <summary>
    /// Les deux pages côte à côte, la nouvelle du côté où l'on va ; puis tout glisse.
    /// <para>Chaque page est une fenêtre dessinée une seule fois ; c'est Windows qui les déplace, à chaque rafraîchissement de
    /// l'écran, depuis un fil à part (comme une fenêtre qu'on traîne). Redessiner tout l'écran à chaque image saccadait :
    /// des trous de 20 à 40 ms sur un écran 3440×1440 à 165 Hz.</para>
    /// Plusieurs écrans : les pages déborderaient sur l'écran voisin ; on les fait glisser dans la fenêtre (moins fluide).
    /// </summary>
    private void Go(BitmapSource after)
    {
        if (_done) return;
        // Les deux photos sont prises : le glissement peut se voir dans un enregistrement de l'écran
        SetWindowDisplayAffinity(_hwnd, WDA_NONE);
        if (GetSystemMetrics(80 /* SM_CMONITORS */) > 1) { SlideInside(after); return; }

        int w = GetSystemMetrics(0), h = GetSystemMetrics(1);
        int gutter = (int)Math.Round(Gutter * w / Width);
        _next = new PageWindow(after, _dir, Width, Height, w, h, gutter);
        _next.ContentRendered += (_, _) =>
        {
            if (_done) return;
            DwmFlush();
            foreach (var k in Enumerable.Reverse(_keep)) SetWindowPos(k, new IntPtr(-1), 0, 0, 0, 0, 0x213); // le dock reste devant
            var pages = (old: _hwnd, next: _next.Handle);
            int distance = w + gutter, start = _dir > 0 ? w : -distance;
            var (curve, character, animations) = (Motion.Slide, Motion.CharacterOf(Theme.Current.Motion), Theme.Animations);
            double ms = Motion.Time(curve).TotalMilliseconds;
            var thread = new Thread(() => Move(pages, distance, start, ms, p => Motion.Progress(curve, p, character, animations)))
            {
                IsBackground = true, Priority = ThreadPriority.Highest, Name = "Nacre — glissement",
            };
            thread.Start();
        };
        _next.Show();
    }

    /// <summary>Le fil du glissement : une position par rafraîchissement de l'écran (DwmFlush attend le suivant).</summary>
    private void Move((IntPtr old, IntPtr next) pages, int distance, int start, double ms, Func<double, double> curve)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int frames = 0;
        double worst = 0, last = 0;
        int previous = 0;
        while (!_done)
        {
            DwmFlush();
            double now = clock.Elapsed.TotalMilliseconds, t = Math.Min(1, now / ms);
            if (frames > 0) worst = Math.Max(worst, now - last);
            last = now;
            frames++;
            int shift = (int)Math.Round(curve(t) * distance) * -_dir;
            if (shift == previous && t < 1) continue; // au départ et à l'arrivée, plusieurs images au même pixel
            previous = shift;
            // La nouvelle page d'abord : entre les deux appels, elles se chevauchent un instant au lieu de laisser voir un trou
            const uint flags = 0x1 | 0x4 | 0x10 | 0x200 | 0x4000; // NOSIZE, NOZORDER, NOACTIVATE, NOOWNERZORDER, ASYNCWINDOWPOS (ne pas attendre)
            SetWindowPos(pages.next, IntPtr.Zero, start + shift, 0, 0, 0, flags);
            SetWindowPos(pages.old, IntPtr.Zero, shift, 0, 0, 0, flags);
            if (t >= 1) break;
        }
        Desks.Trace($"images : {frames} en {last:0} ms, pire écart {worst:0.0} ms");
        Dispatcher.BeginInvoke(Finish);
    }

    private PageWindow? _next;

    /// <summary>La nouvelle page, avec la petite ombre du côté de l'ancienne. Taille et position en pixels de l'écran.</summary>
    private sealed class PageWindow : Window
    {
        public IntPtr Handle { get; private set; }

        public PageWindow(BitmapSource image, int dir, double width, double height, int w, int h, int gutter)
        {
            Title = "Nacre — bureaux";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            Background = Brushes.Black;
            double g = Gutter;
            (Left, Top, Width, Height) = (dir > 0 ? width : -width - g, 0, width + g, height);
            var shade = new Border
            {
                Width = g,
                Background = new LinearGradientBrush(Color.FromArgb(0xC0, 0, 0, 0), Color.FromArgb(0x40, 0, 0, 0), dir > 0 ? 0 : 180),
            };
            var page = new Image { Source = image, Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(page, BitmapScalingMode.LowQuality);
            var panel = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(shade, dir > 0 ? Dock.Left : Dock.Right);
            panel.Children.Add(shade);
            panel.Children.Add(page);
            Content = panel;
            SourceInitialized += (_, _) =>
            {
                Handle = new WindowInteropHelper(this).Handle;
                const long WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
                SetWindowLongPtr(Handle, -20, new IntPtr(GetWindowLongPtr(Handle, -20).ToInt64() | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
                // Au pixel près : la photo fait exactement la taille de l'écran
                SetWindowPos(Handle, IntPtr.Zero, dir > 0 ? w : -w - gutter, 0, w + gutter, h, 0x4 | 0x10);
            };
        }
    }

    /// <summary>Plusieurs écrans : les deux pages glissent dans la fenêtre, qui reste sur l'écran principal.</summary>
    private void SlideInside(BitmapSource after)
    {
        double offset = _dir * (Width + Gutter);
        var shade = new Border
        {
            Width = Gutter, Height = Height,
            Background = new LinearGradientBrush(Color.FromArgb(0xC0, 0, 0, 0), Color.FromArgb(0x40, 0, 0, 0), _dir > 0 ? 0 : 180),
        };
        Canvas.SetLeft(shade, _dir > 0 ? Width : -Gutter);
        _strip.Children.Add(shade);
        _strip.Children.Add(Page(after, offset));
        var slide = Motion.To(Motion.Slide, -offset, from: 0);
        slide.Completed += (_, _) => Finish();
        _move.BeginAnimation(TranslateTransform.XProperty, slide);
    }

    private void Finish()
    {
        if (_done) return;
        _done = true;
        Desks.Trace("glissement fini");
        Change(); // interrompu avant d'avoir changé de bureau : on change quand même
        Exclude(_keep, false);
        _move.BeginAnimation(TranslateTransform.XProperty, null);
        _next?.Close();
        Close();
    }

    // ------------------------------------------------------------ photos de l'écran

    /// <summary>Les fenêtres de Nacre toujours devant (dock, petits docks, île…), de la plus haute à la plus basse.</summary>
    private static List<IntPtr> OwnWindowsOnTop()
    {
        var list = new List<IntPtr>();
        uint me = (uint)Environment.ProcessId;
        EnumWindows((h, _) =>
        {
            if (IsWindowVisible(h) && GetWindowThreadProcessId(h, out uint pid) != 0 && pid == me && (GetWindowLongPtr(h, -20).ToInt64() & 0x8 /* TOPMOST */) != 0)
                list.Add(h);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>Le temps des deux photos, les fenêtres de Nacre n'y apparaissent pas : elles ne glissent pas avec le bureau.</summary>
    private static void Exclude(List<IntPtr> windows, bool on)
    {
        foreach (var h in windows) SetWindowDisplayAffinity(h, on ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);
    }

    /// <summary>L'écran principal tel qu'on le voit (null si Windows refuse).</summary>
    private static BitmapSource? Capture()
    {
        int w = GetSystemMetrics(0), h = GetSystemMetrics(1);
        IntPtr screen = GetDC(IntPtr.Zero), dc = IntPtr.Zero, bmp = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            dc = CreateCompatibleDC(screen);
            bmp = CreateCompatibleBitmap(screen, w, h);
            old = SelectObject(dc, bmp);
            if (!BitBlt(dc, 0, 0, w, h, screen, 0, 0, 0x00CC0020 /* SRCCOPY */ | 0x40000000 /* CAPTUREBLT */)) return null;
            SelectObject(dc, old);
            old = IntPtr.Zero;
            var image = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        catch (Exception ex) { App.Log(ex); return null; }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(dc, old);
            if (bmp != IntPtr.Zero) DeleteObject(bmp);
            if (dc != IntPtr.Zero) DeleteDC(dc);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc fn, IntPtr l);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
}
