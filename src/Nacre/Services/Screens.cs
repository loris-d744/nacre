using System.Runtime.InteropServices;
using System.Windows.Threading;
using static Nacre.Native.NativeMethods;

namespace Nacre.Services;

/// <summary>
/// Plusieurs écrans et mise à l'échelle. Nacre vit sur l'écran principal, celui qui commence en (0, 0) ; un autre écran peut être
/// à gauche ou au-dessus (coordonnées négatives), plus grand, ou à une autre échelle. Les autres écrans gardent le bureau et la barre de Windows.
/// </summary>
internal static class Screens
{
    private static int W => GetSystemMetrics(SM_CXSCREEN);
    private static int H => GetSystemMetrics(SM_CYSCREEN);
    /// <summary>Forme de l'écran principal : largeur / hauteur (1,78 en 16:9, 2,39 en 21:9, 3,56 en 32:9).</summary>
    public static double Ratio => W > 0 && H > 0 ? (double)W / H : 16 / 9.0;
    public static bool Several => GetSystemMetrics(80 /* SM_CMONITORS */) > 1;

    // ------------------------------------------------------------ calculs purs, testés

    /// <summary>La souris touche le bord du haut de l'écran principal (et non un écran placé au-dessus ou à côté).</summary>
    internal static bool AtTop(int x, int y, int w) => x >= 0 && x < w && y is 0 or 1;

    /// <summary>La souris touche le bord du bas de l'écran principal.</summary>
    internal static bool AtBottom(int x, int y, int w, int h) => x >= 0 && x < w && y >= h - 2 && y < h;

    /// <summary>
    /// Bord visible d'une fenêtre dans nos coordonnées. Windows le donne en vrais pixels, mais convertit tout le reste pour un écran
    /// à une autre échelle que le principal : on le remet à la même échelle que <paramref name="ours"/>.
    /// </summary>
    internal static RECT ToOurs(RECT visible, RECT real, RECT ours)
    {
        double k = real.Right > real.Left ? (double)(ours.Right - ours.Left) / (real.Right - real.Left) : 1;
        int C(int v) => (int)Math.Round(v * k);
        return new RECT
        {
            Left = ours.Left + C(visible.Left - real.Left), Top = ours.Top + C(visible.Top - real.Top),
            Right = ours.Right - C(real.Right - visible.Right), Bottom = ours.Bottom - C(real.Bottom - visible.Bottom),
        };
    }

    // ------------------------------------------------------------ Windows

    public static bool MouseAtTop(int x, int y) => AtTop(x, y, W);
    public static bool MouseAtBottom(int x, int y) => AtBottom(x, y, W, H);

    /// <summary>La fenêtre est sur l'écran principal (là où elle prend le plus de place).</summary>
    public static bool OnPrimary(IntPtr h) => !Several || MonitorFromWindow(h, 2) == MonitorFromWindow(IntPtr.Zero, 1);

    /// <summary>Bord visible d'une fenêtre, sans son ombre ni sa poignée invisible.</summary>
    public static bool VisibleRect(IntPtr h, out RECT r)
    {
        if (DwmGetWindowAttribute(h, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out r, Marshal.SizeOf<RECT>()) != 0) return false;
        if (!Several || !GetWindowRect(h, out var ours)) return true;
        var was = SetThreadDpiAwarenessContext(PerMonitor);
        bool ok = GetWindowRect(h, out var real);
        SetThreadDpiAwarenessContext(was);
        if (ok && !real.Equals(ours)) r = ToOurs(r, real, ours);
        return true;
    }

    /// <summary>Échelle réelle de l'écran principal, en points par pouce (96 = 100 %).</summary>
    public static int RealDpi()
    {
        var was = SetThreadDpiAwarenessContext(PerMonitor);
        try { return GetDpiForMonitor(MonitorFromWindow(IntPtr.Zero, 1), 0, out uint x, out _) == 0 ? (int)x : (int)GetDpiForSystem(); }
        finally { SetThreadDpiAwarenessContext(was); }
    }

    private static DispatcherTimer? _settle;
    private static int _askedDpi;

    /// <summary>
    /// L'échelle a changé (paramètres de Windows, autre écran principal) : une appli garde celle de son lancement et serait
    /// étirée, donc floue. Nacre se relance quand l'écran s'est calmé, jamais pendant un plein écran, et une seule fois par changement.
    /// </summary>
    public static void Watch()
    {
        _askedDpi = RealDpi();
        _settle = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _settle.Tick += (_, _) =>
        {
            if (FullScreen.Active) return;
            _settle.Stop();
            int real = RealDpi();
            if (real == _askedDpi) return;
            _askedDpi = real;
            if (real != GetDpiForSystem()) App.Current.Restart();
        };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => _settle.Dispatcher.BeginInvoke(() => { _settle.Stop(); _settle.Start(); });
    }

    /// <summary>
    /// Nouvelle résolution : <paramref name="place"/> est appelé tout de suite, puis encore une fois un peu après. WPF relit la
    /// taille de l'écran en même temps que nous : au premier appel, il donne parfois encore l'ancienne.
    /// </summary>
    public static void OnResize(Dispatcher ui, Action place)
    {
        var again = new DispatcherTimer(DispatcherPriority.Normal, ui) { Interval = TimeSpan.FromMilliseconds(700) };
        again.Tick += (_, _) => { again.Stop(); place(); };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => ui.BeginInvoke(() => { place(); again.Stop(); again.Start(); });
    }

    private static readonly IntPtr PerMonitor = new(-4);
    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT value, int size);
}
