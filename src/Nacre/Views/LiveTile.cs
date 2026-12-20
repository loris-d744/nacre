using System.Runtime.InteropServices;
using System.Windows;

namespace Nacre.Views;

/// <summary>
/// L'image en direct d'une fenêtre (vignette de Windows, comme celles de la barre des tâches), posée au-dessus d'une fenêtre
/// de Nacre. Windows la dessine et l'arrondit lui-même : on peut la faire glisser à chaque image pour presque rien.
/// Elle laisse passer la souris vers la fenêtre de Nacre. À libérer dès qu'elle n'est plus à l'écran.
/// </summary>
internal sealed class LiveTile : IDisposable
{
    private IntPtr _hwnd, _thumb;
    private (int x, int y, int w, int h, byte a) _last;
    private bool _shown;

    /// <param name="owner">La fenêtre de Nacre : la vignette reste toujours juste au-dessus d'elle.</param>
    public LiveTile(IntPtr owner, IntPtr source)
    {
        Register();
        _hwnd = CreateWindowEx(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST | WS_EX_NOREDIRECTIONBITMAP, ClassName, "", WS_POPUP,
            0, 0, 1, 1, owner, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
        if (_hwnd == IntPtr.Zero) return;
        int corner = Glass.Roundness < 0.4 ? 1 /* coins droits */ : 2 /* arrondis */, noBorder = unchecked((int)0xFFFFFFFE), on = 1;
        DwmSetWindowAttribute(_hwnd, 33, ref corner, 4);
        DwmSetWindowAttribute(_hwnd, 34, ref noBorder, 4);
        DwmSetWindowAttribute(_hwnd, 3 /* pas d'animation d'ouverture de Windows */, ref on, 4);
        DwmRegisterThumbnail(_hwnd, source, out _thumb);
    }

    /// <summary>Place l'image à l'écran, en pixels. Opacité nulle : elle est cachée et ne coûte plus rien.</summary>
    public void Place(Rect r, double opacity)
    {
        if (_hwnd == IntPtr.Zero) return;
        byte a = (byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255);
        if (a == 0 || r.Width < 2 || r.Height < 2) { Hide(); return; }
        int x = (int)Math.Round(r.X), y = (int)Math.Round(r.Y);
        var now = (x, y, w: (int)Math.Round(r.Right) - x, h: (int)Math.Round(r.Bottom) - y, a);
        if (_shown && now == _last) return;
        if (_thumb != IntPtr.Zero && (!_shown || (now.w, now.h, now.a) != (_last.w, _last.h, _last.a)))
        {
            var p = new Properties
            {
                flags = 0x1 | 0x4 | 0x8 | 0x10, // place, opacité, visible, toute la fenêtre
                right = now.w, bottom = now.h, opacity = a, visible = 1,
            };
            DwmUpdateThumbnailProperties(_thumb, ref p);
        }
        SetWindowPos(_hwnd, IntPtr.Zero, now.x, now.y, now.w, now.h, SWP_NOACTIVATE | SWP_NOZORDER | SWP_NOOWNERZORDER | SWP_SHOWWINDOW);
        _last = now;
        _shown = true;
    }

    /// <summary>Passe devant les autres images.</summary>
    public void Raise() => SetWindowPos(_hwnd, new IntPtr(-1), 0, 0, 0, 0, SWP_NOACTIVATE | SWP_NOOWNERZORDER | 0x3 /* ni place ni taille */);

    private void Hide()
    {
        if (!_shown) return;
        ShowWindow(_hwnd, 0);
        _shown = false;
    }

    public void Dispose()
    {
        if (_thumb != IntPtr.Zero) DwmUnregisterThumbnail(_thumb);
        if (_hwnd != IntPtr.Zero) DestroyWindow(_hwnd);
        _thumb = _hwnd = IntPtr.Zero;
        _shown = false;
    }

    // ------------------------------------------------------------ Windows

    private const string ClassName = "NacreLiveTile";
    private const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOPMOST = 0x8, WS_EX_NOREDIRECTIONBITMAP = 0x00200000;
    private const uint WS_POPUP = 0x80000000, SWP_NOACTIVATE = 0x10, SWP_NOZORDER = 0x4, SWP_NOOWNERZORDER = 0x200, SWP_SHOWWINDOW = 0x40;

    private static WndProc? _proc; // gardé en vie : Windows l'appelle

    private static void Register()
    {
        if (_proc != null) return;
        _proc = (h, m, w, l) => m switch
        {
            0x84 /* WM_NCHITTEST */ => -1 /* la souris traverse, vers la fenêtre de Nacre dessous */,
            0x21 /* WM_MOUSEACTIVATE */ => 3,
            _ => DefWindowProc(h, m, w, l),
        };
        var c = new WNDCLASSEX { cbSize = Marshal.SizeOf<WNDCLASSEX>(), lpfnWndProc = _proc, hInstance = GetModuleHandle(null), lpszClassName = ClassName };
        RegisterClassEx(ref c);
    }

    private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public int cbSize; public uint style; public WndProc lpfnWndProc; public int cbClsExtra; public int cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground; public string? lpszMenuName; public string lpszClassName; public IntPtr hIconSm;
    }

    /// <summary>DWM_THUMBNAIL_PROPERTIES (alignée sur 1 octet).</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Properties
    {
        public int flags, left, top, right, bottom, srcLeft, srcTop, srcRight, srcBottom;
        public byte opacity;
        public int visible, clientOnly;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassEx(ref WNDCLASSEX c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(int ex, string cls, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref Properties props);
}
