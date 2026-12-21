using System.Runtime.InteropServices;
using static Nacre.Native.NativeMethods;

namespace Nacre.Services;

/// <summary>Une fenêtre à proposer dans Alt+Tab ou dans la vue d'ensemble.</summary>
public sealed record SwitchWindow(IntPtr Handle, string Title, bool Minimized);

/// <summary>
/// L'ordre des fenêtres, de la plus récemment utilisée à la plus ancienne, et le passage de l'une à l'autre.
/// La mémoire suit l'évènement « premier plan » de Windows (par <see cref="FullScreen"/>) : rien ne tourne au repos.
/// </summary>
public static class WindowOrder
{
    private const int Remembered = 64;
    private static readonly List<IntPtr> Recent = new();

    /// <summary>Une fenêtre vient de passer devant.</summary>
    public static void Touch(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        Push(Recent, RootOf(hwnd));
    }

    internal static void Push(List<IntPtr> recent, IntPtr h)
    {
        recent.Remove(h);
        recent.Insert(0, h);
        if (recent.Count > Remembered) recent.RemoveRange(Remembered, recent.Count - Remembered);
    }

    /// <summary>Les fenêtres ouvertes, dans l'ordre d'utilisation, les réduites à la fin.</summary>
    public static List<SwitchWindow> Current() =>
        Sort(WindowTracker.Enumerate().Select(w => new SwitchWindow(w.hwnd, w.title, IsIconic(w.hwnd))).ToList(), Recent);

    /// <param name="stacked">Les fenêtres de la plus haute à la plus basse à l'écran : départage celles jamais vues devant.</param>
    internal static List<SwitchWindow> Sort(IReadOnlyList<SwitchWindow> stacked, IReadOnlyList<IntPtr> recent)
    {
        var rank = new Dictionary<IntPtr, int>();
        for (int i = 0; i < recent.Count; i++) rank.TryAdd(recent[i], i);
        return stacked.OrderBy(w => w.Minimized).ThenBy(w => rank.GetValueOrDefault(w.Handle, int.MaxValue)).ToList(); // tri stable
    }

    /// <summary>
    /// Par quelle fenêtre commencer : la 2e si la 1re est devant, sinon la 1re (on est sur le bureau). En arrière : la dernière.
    /// </summary>
    internal static int Start(IReadOnlyList<SwitchWindow> list, IntPtr foreground, bool back)
    {
        if (list.Count == 0) return -1;
        if (back) return list.Count - 1;
        return list.Count > 1 && list[0].Handle == foreground ? 1 : 0;
    }

    /// <summary>La fenêtre au premier plan (celle qui possède la boîte de dialogue, si c'en est une).</summary>
    public static IntPtr Foreground() => RootOf(GetForegroundWindow());

    private static IntPtr RootOf(IntPtr h)
    {
        var root = h == IntPtr.Zero ? h : GetAncestor(h, 3 /* GA_ROOTOWNER */);
        return root != IntPtr.Zero ? root : h;
    }

    /// <summary>
    /// Passe une fenêtre devant. Windows refuse souvent le premier plan à un programme qui n'a pas reçu la dernière touche :
    /// on essaie poliment, puis par les moyens de secours, sans jamais attendre une appli bloquée.
    /// </summary>
    public static void Activate(IntPtr hwnd)
    {
        if (!IsWindow(hwnd)) return;
        if (IsIconic(hwnd)) { WindowAnimations.Restoring(hwnd); ShowWindowAsync(hwnd, SW_RESTORE); }
        var popup = GetLastActivePopup(hwnd); // une question ouverte par l'appli passe avant sa fenêtre
        var target = popup != IntPtr.Zero && IsWindowVisible(popup) ? popup : hwnd;

        KeyHook.TapMask();
        SetForegroundWindow(target);
        if (Reached(hwnd)) return;

        var fg = GetForegroundWindow();
        if (fg != IntPtr.Zero && !IsHungAppWindow(fg))
        {
            uint other = GetWindowThreadProcessId(fg, out _), me = GetCurrentThreadId();
            bool joined = other != me && AttachThreadInput(me, other, true);
            try { SetForegroundWindow(target); }
            finally { if (joined) AttachThreadInput(me, other, false); }
        }
        if (!Reached(hwnd)) SwitchToThisWindow(target, true);
    }

    private static bool Reached(IntPtr hwnd) => Foreground() == RootOf(hwnd);

    /// <summary>Place visible d'une fenêtre à l'écran (sans ses bords invisibles), en pixels ; celle d'avant si elle est réduite.</summary>
    public static System.Windows.Rect Bounds(IntPtr h)
    {
        static System.Windows.Rect R(RECT r) => new(r.Left, r.Top, Math.Max(1, r.Right - r.Left), Math.Max(1, r.Bottom - r.Top));
        if (IsIconic(h))
        {
            var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
            if (!GetWindowPlacement(h, ref wp)) return new(0, 0, 1600, 1000);
            // Réduite alors qu'elle était agrandie : elle reviendra en grand
            if ((wp.flags & 2) != 0) return new(0, 0, GetSystemMetrics(SM_CXSCREEN), GetSystemMetrics(SM_CYSCREEN));
            return R(wp.normal);
        }
        if (DwmGetWindowAttribute(h, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out RECT f, Marshal.SizeOf<RECT>()) == 0 && f.Right > f.Left) return R(f);
        return GetWindowRect(h, out var r) ? R(r) : new(0, 0, 1600, 1000);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPLACEMENT { public int length, flags, showCmd, minX, minY, maxX, maxY; public RECT normal; }

    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr h, uint what);
    [DllImport("user32.dll")] private static extern IntPtr GetLastActivePopup(IntPtr h);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern void SwitchToThisWindow(IntPtr h, bool altTab);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT wp);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
}
