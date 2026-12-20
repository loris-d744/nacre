using System.Runtime.InteropServices;

namespace Nacre.Views;

/// <summary>
/// Une petite fenêtre Windows posée juste sous un verre flottant (dock, petits docks, volets) :
/// Windows y floute ce qu'il y a vraiment derrière (une appli, une boîte de dialogue, le bureau…),
/// comme le verre de la barre des tâches. Le verre WPF pose ensuite son voile et ses reflets dessus.
/// </summary>
internal sealed class BlurBehind : IDisposable
{
    private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public int cbSize; public uint style; public WndProc lpfnWndProc; public int cbClsExtra; public int cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground; public string? lpszMenuName; public string lpszClassName; public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Margins { public int Left, Right, Top, Bottom; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassEx(ref WNDCLASSEX c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(int ex, string cls, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hwnd, IntPtr rgn, bool redraw);
    [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins m);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);
    [DllImport("gdi32.dll")] private static extern IntPtr GetStockObject(int obj);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);

    private const string ClassName = "NacreBlurBehind";
    private const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20;
    private const uint WS_POPUP = 0x80000000;
    private const uint SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_NOMOVE = 0x2, SWP_NOSIZE = 0x1, SWP_NOOWNERZORDER = 0x200;
    private const int WM_NCACTIVATE = 0x86;
    private const int WS_EX_NOREDIRECTIONBITMAP = 0x00200000;
    private const int WM_NCHITTEST = 0x84, HTTRANSPARENT = -1, WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;

    private static WndProc? _proc;
    private static bool _registered;

    private IntPtr _hwnd;
    private (int x, int y, int w, int h, int r) _last;
    private bool _shown;

    public BlurBehind()
    {
        Register();
        // Sans surface de dessin classique : seul le flou (arrondi) est visible, le reste est transparent
        _hwnd = CreateWindowEx(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST | WS_EX_TRANSPARENT | WS_EX_NOREDIRECTIONBITMAP, ClassName, "", WS_POPUP,
            0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
        if (_hwnd == IntPtr.Zero) return;
        try { InitComposition(); return; }
        catch (Exception ex) { App.Log(ex); DestroyWindow(_hwnd); }
        // Repli : acrylique de Windows sur toute la fenêtre (coins carrés)
        _hwnd = CreateWindowEx(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST | WS_EX_TRANSPARENT, ClassName, "", WS_POPUP,
            0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
        if (_hwnd == IntPtr.Zero) return;
        // Flou « acrylique » de Windows 11 sur toute la fenêtre (le fond noir peint est transparent pour lui)
        var m = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        DwmExtendFrameIntoClientArea(_hwnd, ref m);
        int dark = 1, none = 1, noBorder = unchecked((int)0xFFFFFFFE), acrylic = 3;
        DwmSetWindowAttribute(_hwnd, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref dark, 4);
        DwmSetWindowAttribute(_hwnd, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE : pas d'arrondi de Windows */, ref none, 4);
        DwmSetWindowAttribute(_hwnd, 34 /* DWMWA_BORDER_COLOR : pas de liseré */, ref noBorder, 4);
        DwmSetWindowAttribute(_hwnd, 38 /* DWMWA_SYSTEMBACKDROP_TYPE */, ref acrylic, 4);
    }

    private static void Register()
    {
        if (_registered) return;
        _proc = (h, m, w, l) => m switch
        {
            WM_NCHITTEST => HTTRANSPARENT,
            WM_MOUSEACTIVATE => MA_NOACTIVATE,
            // Toujours « active » : sinon Windows remplace le flou par une couleur unie
            WM_NCACTIVATE => DefWindowProc(h, m, (IntPtr)1, l),
            _ => DefWindowProc(h, m, w, l),
        };
        var c = new WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<WNDCLASSEX>(), lpfnWndProc = _proc, hInstance = GetModuleHandle(null),
            hbrBackground = GetStockObject(4 /* BLACK_BRUSH */), lpszClassName = ClassName,
        };
        RegisterClassEx(ref c);
        _registered = true;
    }

    /// <summary>
    /// Place le flou à l'écran (en pixels), arrondi comme le verre, juste sous la fenêtre <paramref name="above"/>.
    /// </summary>
    public void Place(IntPtr above, int x, int y, int w, int h, int radius, bool restack)
    {
        if (_hwnd == IntPtr.Zero || w <= 2 || h <= 2) { Hide(); return; }
        var now = (x, y, w, h, radius);
        bool moved = now != _last || !_shown;
        if (!moved && !restack) return;
        uint flags = SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_NOOWNERZORDER;
        if (!moved) flags |= SWP_NOMOVE | SWP_NOSIZE;
        SetWindowPos(_hwnd, above, x, y, w, h, flags);
        if (!_shown) SendMessage(_hwnd, WM_NCACTIVATE, (IntPtr)1, IntPtr.Zero);
        if (moved && (now.w, now.h, now.radius) != (_last.w, _last.h, _last.r) || !_shown)
        {
            if (_shape != null)
            {
                // Flou arrondi et lissé, à la taille du verre
                var size = new System.Numerics.Vector2(w, h);
                _sprite!.Size = size;
                _shape.Size = size;
                _shape.CornerRadius = new System.Numerics.Vector2(radius, radius);
                _last = now; _shown = true;
                return;
            }
            // Un pixel en retrait : le bord du flou reste caché sous le liseré du verre
            int d = Math.Max(0, radius * 2 - 2);
            SetWindowRgn(_hwnd, CreateRoundRectRgn(1, 1, w, h, d, d), true);
        }
        _last = now;
        _shown = true;
    }

    // ------------------------------------------------------------ moteur d'effets de Windows (coins arrondis lissés)

    private static Windows.UI.Composition.Compositor? _compositor;
    private static IntPtr _queue;
    private Windows.UI.Composition.Desktop.DesktopWindowTarget? _target;
    private Windows.UI.Composition.SpriteVisual? _sprite;
    private Windows.UI.Composition.CompositionRoundedRectangleGeometry? _shape;

    [StructLayout(LayoutKind.Sequential)] private struct DispatcherQueueOptions { public int Size, ThreadType, ApartmentType; }
    [DllImport("CoreMessaging.dll")] private static extern int CreateDispatcherQueueController(DispatcherQueueOptions o, out IntPtr controller);

    [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICompositorDesktopInterop
    {
        void CreateDesktopWindowTarget(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool topmost, out IntPtr target);
        void EnsureOnThread(uint threadId);
    }

    /// <summary>Opacité du flou (1 = plein).</summary>
    public double Opacity { set { if (_sprite != null) _sprite.Opacity = (float)Math.Clamp(value, 0, 1); } }

    private void InitComposition()
    {
        if (_compositor == null)
        {
            // Le moteur d'effets a besoin d'une file de messages sur ce fil (celui de l'interface)
            if (Windows.System.DispatcherQueue.GetForCurrentThread() == null)
                Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(new DispatcherQueueOptions { Size = Marshal.SizeOf<DispatcherQueueOptions>(), ThreadType = 2, ApartmentType = 2 }, out _queue));
            _compositor = new Windows.UI.Composition.Compositor();
        }
        int on = 1;
        DwmSetWindowAttribute(_hwnd, 17 /* DWMWA_USE_HOSTBACKDROPBRUSH */, ref on, 4);
        var unk = ((WinRT.IWinRTObject)_compositor).NativeObject.ThisPtr;
        var interop = (ICompositorDesktopInterop)Marshal.GetObjectForIUnknown(unk);
        interop.CreateDesktopWindowTarget(_hwnd, false, out var raw);
        _target = Windows.UI.Composition.Desktop.DesktopWindowTarget.FromAbi(raw);
        Marshal.Release(raw);
        _sprite = _compositor.CreateSpriteVisual();
        _sprite.Brush = _compositor.CreateHostBackdropBrush();
        _shape = _compositor.CreateRoundedRectangleGeometry();
        _sprite.Clip = _compositor.CreateGeometricClip(_shape);
        _target.Root = _sprite;
    }

    public void Hide()
    {
        if (!_shown || _hwnd == IntPtr.Zero) return;
        ShowWindow(_hwnd, 0);
        _shown = false;
    }

    public void Dispose()
    {
        if (_hwnd == IntPtr.Zero) return;
        _target?.Dispose(); _sprite?.Dispose(); _shape?.Dispose();
        _target = null; _sprite = null; _shape = null;
        DestroyWindow(_hwnd);
        _hwnd = IntPtr.Zero;
        _shown = false;
    }
}
