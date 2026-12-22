using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Nacre.Services;
using static Nacre.Native.NativeMethods;

namespace Nacre.Views;

/// <summary>
/// Les petits docks s'effacent quand une fenêtre passe dessous (la boîte « Exécuter » de Windows + R,
/// une appli posée en bas…) pour ne pas la recouvrir. Ils reviennent dès qu'elle s'en va,
/// ou quand la souris vient sur eux (ou tout en bas de l'écran, sous eux).
/// </summary>
public partial class BarWindow
{
    /// <summary>État d'un petit dock : rangé ou non, une fenêtre passe dessous, depuis quand la souris est partie.</summary>
    private sealed class CornerState
    {
        public bool Away, Covered;
        public DateTime LeftAt = DateTime.MaxValue;
        public readonly TranslateTransform Slide = new();
    }

    private readonly CornerState _leftState = new(), _rightState = new();

    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT value, int size);

    /// <summary>Regarde (toutes les 250 ms) si une fenêtre passe sous chaque petit dock.</summary>
    private void CheckCornersCovered()
    {
        bool on = Theme.Current.AutoHideCorners && !IsBarMode;
        foreach (var (dock, st) in new[] { (LeftDock, _leftState), (RightDock, _rightState) })
            st.Covered = on && IsLoaded && dock.ActualWidth > 0 && (AppCoversScreen() || WindowUnder(ShownRect(dock, st)));
    }

    /// <summary>
    /// Comme le dock : un petit dock rangé ne ressort que si la souris touche le bas de l'écran juste sous lui,
    /// et reste tant que la souris est dessus (ou qu'un de ses volets est ouvert).
    /// </summary>
    private void WatchCorners(CursorPoint c)
    {
        bool menu = (_leftState.Covered || _rightState.Covered) && AnyMenuOpen(); // utile seulement si un petit dock peut se ranger
        int sh = GetSystemMetrics(SM_CYSCREEN);
        double k = VisualTreeHelper.GetDpi(this).DpiScaleX;
        Update(LeftDock, _leftState, menu);
        Update(RightDock, _rightState, menu || _flyout?.IsOpen == true);

        void Update(FrameworkElement dock, CornerState st, bool busy)
        {
            if (dock.RenderTransform != st.Slide) dock.RenderTransform = st.Slide;
            if (!IsLoaded || dock.ActualWidth <= 0 || TestFreeze) { if (st.Away) Bring(dock, st); return; }
            if (!st.Covered) { st.LeftAt = DateTime.MaxValue; if (st.Away) Bring(dock, st); return; }
            var r = ShownRect(dock, st);
            bool atEdge = c.Y >= sh - 2 && c.X >= r.Left - 12 * k && c.X <= r.Right + 12 * k;
            if (st.Away)
            {
                if (atEdge) Bring(dock, st);
                return;
            }
            bool stay = busy || atEdge || dock.IsMouseOver
                || c.X >= r.Left - 40 * k && c.X <= r.Right + 40 * k && c.Y >= r.Top - 24 * k;
            if (stay) { st.LeftAt = DateTime.MaxValue; return; }
            if (st.LeftAt == DateTime.MaxValue) st.LeftAt = DateTime.Now;
            else if ((DateTime.Now - st.LeftAt).TotalMilliseconds > 450) Send(dock, st);
        }
    }

    /// <summary>La place du petit dock à l'écran quand il est sorti, en pixels.</summary>
    private Rect ShownRect(FrameworkElement dock, CornerState st)
    {
        var r = ScreenRect(dock);
        r.Offset(0, -st.Slide.Y * VisualTreeHelper.GetDpi(this).DpiScaleY);
        return r;
    }

    /// <summary>La place du petit dock à l'écran, en pixels.</summary>
    private static Rect ScreenRect(FrameworkElement e)
    {
        var a = e.PointToScreen(new Point(0, 0));
        var b = e.PointToScreen(new Point(e.ActualWidth, e.ActualHeight));
        return new Rect(a, b);
    }

    /// <summary>Le petit dock descend hors de l'écran, comme le grand.</summary>
    private void Send(FrameworkElement dock, CornerState st)
    {
        st.Away = true;
        st.LeftAt = DateTime.MaxValue;
        if (dock == RightDock && _flyout != null) _flyout.IsOpen = false;
        Motion.Run(st.Slide, TranslateTransform.YProperty, Motion.Exit, DockHeight * CornerScale + DockBottom + 30);
        Motion.Follow(Motion.Exit);
    }

    private void Bring(FrameworkElement dock, CornerState st)
    {
        st.Away = false;
        st.LeftAt = DateTime.MaxValue;
        Motion.Run(st.Slide, TranslateTransform.YProperty, Motion.Enter, 0);
        Motion.Follow(Motion.Enter);
    }

    /// <summary>Une fenêtre d'appli (pas Nacre, pas le bureau) touche ce rectangle de l'écran.</summary>
    private static bool WindowUnder(Rect r)
    {
        bool found = false;
        uint own = (uint)Environment.ProcessId;
        var cls = new StringBuilder(64);
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || IsIconic(h)) return true;
            long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
            if ((ex & 0x20 /* WS_EX_TRANSPARENT : laisse passer la souris, c'est un calque */) != 0) return true;
            if ((ex & WS_EX_TOOLWINDOW) != 0 && (ex & WS_EX_APPWINDOW) == 0) return true;
            if (Native.NativeMethods.DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            GetWindowThreadProcessId(h, out uint pid);
            if (pid == own && !WindowTracker.IsOwn(h)) return true;
            cls.Clear();
            GetClassName(h, cls, cls.Capacity);
            if (cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return true;
            // Le cadre visible (sans la marge invisible des fenêtres de Windows 11)
            if (!Screens.VisibleRect(h, out RECT w)) return true;
            if (w.Right - w.Left < 8 || w.Bottom - w.Top < 8) return true;
            if (w.Left < r.Right && w.Right > r.Left && w.Top < r.Bottom && w.Bottom > r.Top) { found = true; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }
}

public partial class BarWindow
{
    /// <summary>
    /// Les places du dock (sorti, avec de la marge pour deux applis de plus) et des petits docks, en pixels :
    /// les widgets ne s'y posent pas, sinon le dock les recouvrirait sur un petit écran.
    /// </summary>
    public IEnumerable<Rect> ReservedScreenRects()
    {
        // Mode Barre : la place de la barre une fois sortie (les petits docks ne sont pas là)
        if (IsBarMode)
        {
            if (!IsLoaded || BarRoot.ActualWidth <= 0) yield break;
            var bar = BarScreenRect();
            bar.Offset(0, -_slide.Y * VisualTreeHelper.GetDpi(this).DpiScaleY);
            yield return bar;
            yield break;
        }
        if (!IsLoaded || Shell.ActualWidth <= 0) yield break;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var dock = DockScreenRect();
        dock.Offset(0, -_slide.Y * VisualTreeHelper.GetDpi(this).DpiScaleY);
        dock.Inflate(DockSlot * _fit * dpi, 0);
        yield return dock;
        foreach (var (d, st) in new[] { (LeftDock, _leftState), (RightDock, _rightState) })
            if (d.ActualWidth > 0) yield return ShownRect(d, st);
    }
}
