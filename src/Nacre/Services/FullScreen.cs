using System.Runtime.InteropServices;
using System.Text;
using static Nacre.Native.NativeMethods;

namespace Nacre.Services;

/// <summary>
/// « Un jeu ou une vidéo est en plein écran » : la seule détection de Nacre, à utiliser partout pour se couper.
/// <see cref="Active"/> donne l'état, <see cref="Changed"/> prévient quand il change (fil de l'interface).
/// Elle suit les évènements de Windows (changement de premier plan, message « plein écran » aux barres d'application) ;
/// une vérification d'une seconde, presque gratuite, rattrape ce qu'ils ratent (F11 dans un navigateur).
/// </summary>
public static class FullScreen
{
    /// <summary>Un jeu ou une vidéo occupe tout un écran.</summary>
    public static bool Active { get; private set; }
    /// <summary>Le même, sur l'écran principal (celui du dock et de la barre).</summary>
    public static bool OnPrimary { get; private set; }
    /// <summary>La fenêtre en plein écran (zéro sinon).</summary>
    public static IntPtr Window { get; private set; }

    /// <summary>L'état a changé. Toujours sur le fil de l'interface.</summary>
    public static event Action? Changed;

    /// <summary>Une autre fenêtre vient de passer au premier plan (fil de l'interface).</summary>
    public static event Action<IntPtr>? Foreground;

    /// <summary>Ce qu'il faut savoir d'une fenêtre pour décider (séparé de Windows, pour les tests).</summary>
    internal readonly record struct Facts(RECT Window, RECT Monitor, bool Visible, bool Zoomed, long Style, long ExStyle, string Class);

    private const long WS_CAPTION = 0x00C00000, WS_THICKFRAME = 0x00040000, WS_EX_TRANSPARENT = 0x20;

    /// <summary>Fenêtres de Windows qui couvrent l'écran sans être un jeu ni une vidéo : bureau, menu Démarrer, vue des tâches…</summary>
    private static readonly HashSet<string> Shell = new()
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow",
        "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "ForegroundStaging", "LockScreenControllerProxyWindow",
    };

    /// <summary>Vrai si la fenêtre est en plein écran : elle couvre tout l'écran et n'est pas seulement agrandie.</summary>
    internal static bool Judge(in Facts f)
    {
        if (!f.Visible || Shell.Contains(f.Class)) return false;
        if ((f.ExStyle & WS_EX_TRANSPARENT) != 0) return false; // calque que les clics traversent
        if ((f.ExStyle & WS_EX_TOOLWINDOW) != 0 && (f.ExStyle & WS_EX_APPWINDOW) == 0) return false;
        bool covers = f.Window.Left <= f.Monitor.Left && f.Window.Top <= f.Monitor.Top && f.Window.Right >= f.Monitor.Right && f.Window.Bottom >= f.Monitor.Bottom;
        if (!covers) return false;
        // Agrandie : quand rien ne réserve de place, elle couvre aussi tout l'écran, mais garde son cadre
        return !(f.Zoomed && ((f.Style & WS_CAPTION) == WS_CAPTION || (f.Style & WS_THICKFRAME) != 0));
    }

    // ------------------------------------------------------------ surveillance

    private static WinEventProc? _proc; // gardé en vie : Windows l'appelle
    private static IntPtr _hook;
    private static (IntPtr, RECT, long, RECT, bool) _seen;
    private static long _lastRecheck;

    public static void Start()
    {
        if (_hook != IntPtr.Zero) return;
        _proc = (_, _, h, _, _, _, _) => { try { Foreground?.Invoke(h); } catch (Exception ex) { App.Log(ex); } Check(); };
        _hook = SetWinEventHook(3, 3 /* EVENT_SYSTEM_FOREGROUND */, IntPtr.Zero, _proc, 0, 0, 0);
        Check();
    }

    public static void Stop()
    {
        if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
    }

    /// <summary>
    /// À appeler depuis une surveillance qui tourne déjà (celle du dock) : au plus une vérification par seconde, et rien
    /// de plus que la place et le cadre de la fenêtre au premier plan tant qu'elle n'a pas bougé.
    /// </summary>
    public static void Recheck()
    {
        long now = Environment.TickCount64;
        if (now - _lastRecheck < 1000) return;
        _lastRecheck = now;
        var h = GetForegroundWindow();
        if (!GetWindowRect(h, out var r)) return;
        // Le cadre compte aussi : un navigateur peut retrouver sa place avant son cadre. Et la fenêtre de plein écran elle-même :
        // elle peut être réduite, fermée, ou quitter le plein écran pendant que Nacre est devant.
        var full = default(RECT);
        if (Window != IntPtr.Zero) GetWindowRect(Window, out full);
        var seen = (h, r, GetWindowLongPtr(h, -16).ToInt64(), full, Window != IntPtr.Zero && IsWindowVisible(Window) && !IsIconic(Window));
        if (seen.Equals(_seen)) return;
        _seen = seen;
        Check();
    }

    /// <summary>Regarde tout de suite la fenêtre au premier plan.</summary>
    public static void Check()
    {
        var h = GetForegroundWindow();
        // Nacre ouvert par-dessus un jeu (recherche, volet…) : le jeu est toujours là derrière
        if (h != IntPtr.Zero && GetWindowThreadProcessId(h, out uint pid) != 0 && pid == Environment.ProcessId && !WindowTracker.IsOwn(h)) h = Window;
        if (h != IntPtr.Zero && Read(h, out var f, out bool primary)) Set(Judge(f), h, primary);
        else Set(false, IntPtr.Zero, false);
    }

    private static void Set(bool full, IntPtr h, bool primary)
    {
        bool onPrimary = full && primary;
        bool changed = full != Active || onPrimary != OnPrimary;
        (Active, OnPrimary, Window) = (full, onPrimary, full ? h : IntPtr.Zero);
        if (changed) try { Changed?.Invoke(); } catch (Exception ex) { App.Log(ex); }
    }

    private static bool Read(IntPtr h, out Facts f, out bool primary)
    {
        f = default; primary = false;
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetWindowRect(h, out var r) || !GetMonitorInfo(MonitorFromWindow(h, 2 /* le plus proche */), ref mi)) return false;
        primary = (mi.dwFlags & 1) != 0;
        bool visible = IsWindowVisible(h) && !IsIconic(h) && !(DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0);
        var cls = new StringBuilder(64);
        GetClassName(h, cls, cls.Capacity);
        f = new Facts(r, mi.rcMonitor, visible, IsZoomed(h), GetWindowLongPtr(h, -16).ToInt64(), GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64(), cls.ToString());
        return true;
    }

    private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO mi);
}
