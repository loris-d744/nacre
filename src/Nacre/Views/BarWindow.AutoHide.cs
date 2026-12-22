using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Nacre.Services;
using static Nacre.Native.NativeMethods;

namespace Nacre.Views;

/// <summary>
/// Dock masqué automatiquement, comme sur Mac : quand une appli prend tout l'écran ou qu'une fenêtre
/// passe dessous, le dock descend hors de l'écran et remonte quand la souris touche le bas de l'écran.
/// </summary>
public partial class BarWindow
{
    /// <summary>Masquage automatique : celui du dock, ou celui de la barre en mode Barre (toujours visible par défaut).</summary>
    public static bool AutoHide => IsBarMode ? Theme.Current.BarAutoHide : Theme.Current.AutoHideDock;

    private readonly TranslateTransform _slide = new();
    private readonly DispatcherTimer _edgeTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private bool _shown = true;
    private DateTime _leftAt = DateTime.MaxValue;

    /// <summary>Le dock vient d'apparaître (ou de partir) : utile au mode test.</summary>
    public bool DockShown => _shown;

    /// <summary>Mode test : le dock reste en place pour les captures.</summary>
    public bool TestFreeze { get; set; }

    private void InitAutoHide()
    {
        // Seul le grand dock glisse : les petits docks partent et reviennent chacun de leur côté (BarWindow.CornerHide)
        Shell.RenderTransform = _slide;
        _edgeTimer.Tick += (_, _) => WatchEdge();
        _edgeTimer.Start();
        // Au démarrage le dock reste un instant visible, puis se range
        _leftAt = DateTime.Now.AddSeconds(1);
    }

    private long _lastCover = long.MinValue / 2, _lastCorners = long.MinValue / 2;
    private bool _covered;

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT r);

    /// <summary>
    /// L'appli au premier plan est agrandie ou en plein écran. Sur l'écran d'accueil ou avec une fenêtre
    /// de taille normale, le dock reste affiché.
    /// </summary>
    public bool AppCoversScreen()
    {
        // Demandé plusieurs fois de suite (dock, puis chacun des petits docks) : une seule vérification suffit
        long now = Environment.TickCount64;
        if (now - _coversAt >= 40) (_coversAt, _covers) = (now, ReadCovers());
        return _covers;
    }

    private long _coversAt = long.MinValue / 2;
    private bool _covers;

    private bool ReadCovers()
    {
        var hwnd = GetForegroundWindow();
        // Clic sur le dock ou le bureau : on regarde l'appli qui était devant juste avant
        if (hwnd != IntPtr.Zero && GetWindowThreadProcessId(hwnd, out uint pid) != 0 && pid == Environment.ProcessId && !WindowTracker.IsOwn(hwnd)) hwnd = _lastForeground;
        if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd) || IsIconic(hwnd)) return false;
        // Seulement une vraie fenêtre d'appli (pas le fond d'écran, la barre Windows…)
        if (!IsAppWindow(hwnd)) return false;
        if (!Screens.OnPrimary(hwnd)) return false; // agrandie sur un autre écran : le dock n'est pas dessous
        if (IsZoomed(hwnd)) return true;
        int sw = GetSystemMetrics(SM_CXSCREEN), sh = GetSystemMetrics(SM_CYSCREEN);
        return GetWindowRect(hwnd, out var r) && r.Left <= 0 && r.Top <= 0 && r.Right >= sw && r.Bottom >= sh;
    }

    /// <summary>Une fenêtre d'appli comme celles de la barre des tâches (pas le fond d'écran, la barre Windows…).</summary>
    private static bool IsAppWindow(IntPtr h)
    {
        if (Native.NativeMethods.GetWindow(h, GW_OWNER) != IntPtr.Zero) return false;
        long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
        if ((ex & WS_EX_TOOLWINDOW) != 0 && (ex & WS_EX_APPWINDOW) == 0) return false;
        if (Native.NativeMethods.DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return false;
        GetWindowThreadProcessId(h, out uint pid);
        if (pid == Environment.ProcessId && !WindowTracker.IsOwn(h) || GetWindowTextLength(h) == 0) return false;
        var cls = new System.Text.StringBuilder(64);
        GetClassName(h, cls, cls.Capacity);
        return cls.ToString() is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd");
    }

    /// <summary>Hauteur à faire disparaître : le dock (ou la barre), sa marge et son ombre. La barre en haut part vers le haut.</summary>
    private static double HiddenOffset => IsBarMode ? (BarOnTop ? -1 : 1) * (BarBand + BarShadowRoom) : DockHeight + DockBottom + 30;

    /// <summary>Une fenêtre d'appli touche la place du dock (là où il est quand il est sorti).</summary>
    private bool DockOverlapped()
    {
        if ((IsBarMode ? BarRoot.ActualWidth : Shell.ActualWidth) <= 0 || !IsLoaded) return false;
        Rect r;
        try { r = IsBarMode ? BarScreenRect() : DockScreenRect(); }
        catch { return false; }
        // Rangé, le dock est descendu : on regarde sa place une fois remonté
        r.Offset(0, -_slide.Y * VisualTreeHelper.GetDpi(this).DpiScaleY);
        return WindowUnder(r);
    }

    private void WatchEdge()
    {
        FullScreen.Recheck(); // au plus une fois par seconde
        KeepInFront();
        if (TestFreeze) return;
        long now = Environment.TickCount64;
        // Le dock se cache si l'appli au premier plan prend tout l'écran, ou si une fenêtre passe dessous
        if (now - _lastCover >= 200) { _lastCover = now; _covered = AppCoversScreen() || DockOverlapped(); }
        // Les petits docks laissent la place aux fenêtres qui passent dessous (en mode Barre, ils ne sont pas là)
        if (!IsBarMode)
        {
            if (now - _lastCorners >= 250) { _lastCorners = now; CheckCornersCovered(); }
            if (GetCursorPos(out var cur)) WatchCorners(cur);
        }
        // Économie : on ne surveille le bas de l'écran souvent que quand un dock peut se cacher
        bool cornersHidable = !IsBarMode && (_leftState.Covered || _rightState.Covered);
        // En plein écran (jeu, vidéo) on regarde moins souvent : le jeu garde toute la puissance
        var wanted = TimeSpan.FromMilliseconds(FullScreen.Active ? 150 : AutoHide && _covered || cornersHidable ? 50 : 200);
        if (_edgeTimer.Interval != wanted) _edgeTimer.Interval = wanted;
        // Pendant le mode disposition, la barre reste affichée
        if (!AutoHide || !_covered || Editing)
        {
            if (!_shown) Reveal();
            return;
        }
        if (!GetCursorPos(out var c)) return;
        int sh = GetSystemMetrics(SM_CYSCREEN);
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
        // Le bord intérieur du dock (ou de la barre) à l'écran, en pixels, même quand il est rangé
        bool top = IsBarMode && BarOnTop;
        double inner = IsBarMode ? (top ? BarBand * scale : sh - BarBand * scale) : sh - (DockHeight + DockBottom) * scale;
        // La largeur du dock à l'écran : seule la bande juste sous lui le fait sortir (sauf réglage « tout le bas »)
        var (left, right) = DockSpan();
        bool underDock = Theme.Current.DockReveal == "edge" || c.X >= left - 16 * scale && c.X <= right + 16 * scale;

        if ((top ? Screens.MouseAtTop(c.X, c.Y) : Screens.MouseAtBottom(c.X, c.Y)) && underDock)
        {
            _leftAt = DateTime.MaxValue;
            if (!_shown) Reveal();
            return;
        }
        if (!_shown) return;

        // Le dock reste tant que la souris est dessus, qu'un menu est ouvert ou que le panneau est déplié
        bool busy = App.Current.PanelExpanded || _preview?.IsOpen == true || _flyout?.IsOpen == true || AnyMenuOpen() || Mouse.LeftButton == System.Windows.Input.MouseButtonState.Pressed && IsMouseOver;
        bool near = (top ? c.Y <= inner + 24 * scale : c.Y >= inner - 24 * scale) && c.X >= left - 60 * scale && c.X <= right + 60 * scale;
        if (busy || near)
        {
            _leftAt = DateTime.MaxValue;
            return;
        }
        if (_leftAt == DateTime.MaxValue) _leftAt = DateTime.Now;
        else if ((DateTime.Now - _leftAt).TotalMilliseconds > 450) Conceal();
    }

    /// <summary>Bords gauche et droit du dock à l'écran, en pixels.</summary>
    private (double left, double right) DockSpan()
    {
        try
        {
            var r = IsBarMode ? BarScreenRect() : DockScreenRect();
            if (r.Width > 0) return (r.Left, r.Right);
        }
        catch { }
        return (0, GetSystemMetrics(SM_CXSCREEN));
    }

    private static System.Windows.Input.MouseDevice Mouse => System.Windows.Input.Mouse.PrimaryDevice;

    /// <summary>Un menu (clic droit, alimentation…) ou un volet de Nacre est ouvert.</summary>
    private static bool AnyMenuOpen()
    {
        foreach (PresentationSource s in PresentationSource.CurrentSources)
            if (s is HwndSource h && !h.IsDisposed && h.RootVisual?.GetType().Name == "PopupRoot" && IsWindowVisible(h.Handle)
                && (h.RootVisual as FrameworkElement)?.ActualHeight > 0
                && h.RootVisual is FrameworkElement root && root.Child() is not System.Windows.Controls.ToolTip)
                return true;
        return false;
    }

    /// <summary>Fait remonter le dock. <paramref name="instant"/> : sans animation (le panneau part de sa place).</summary>
    public void Reveal(bool instant = false)
    {
        _shown = true;
        _leftAt = DateTime.MaxValue;
        if (instant) { _slide.BeginAnimation(TranslateTransform.YProperty, null); _slide.Y = 0; Glass.SyncFloating(); return; }
        Motion.Run(_slide, TranslateTransform.YProperty, Motion.Enter, 0);
        Motion.Follow(Motion.Enter);
    }

    public void Conceal()
    {
        if (!_shown) return;
        _shown = false;
        _leftAt = DateTime.MaxValue;
        if (_flyout != null) _flyout.IsOpen = false;
        Motion.Run(_slide, TranslateTransform.YProperty, Motion.Exit, HiddenOffset);
        Motion.Follow(Motion.Exit);
    }
}

internal static class PopupRootExtensions
{
    /// <summary>Le premier enfant visuel (le contenu d'un menu ou d'une bulle d'aide).</summary>
    public static DependencyObject? Child(this FrameworkElement root) =>
        VisualTreeHelper.GetChildrenCount(root) > 0 ? FirstLeaf(VisualTreeHelper.GetChild(root, 0)) : null;

    private static DependencyObject? FirstLeaf(DependencyObject d)
    {
        // Le PopupRoot contient un décor, puis le contrôle (ToolTip, ContextMenu ou notre volet)
        for (int i = 0; i < 4 && d is not System.Windows.Controls.ToolTip && d is not System.Windows.Controls.ContextMenu && VisualTreeHelper.GetChildrenCount(d) > 0; i++)
            d = VisualTreeHelper.GetChild(d, 0);
        return d;
    }
}
