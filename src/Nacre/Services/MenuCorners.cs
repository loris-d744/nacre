using System.Runtime.InteropServices;
using static Nacre.Native.NativeMethods;

namespace Nacre.Services;

/// <summary>
/// Option avancée : les menus classiques des autres applis prennent les coins de l'ambiance. C'est tout ce que Windows accepte
/// de changer de l'extérieur (essayé : la couleur du contour est ignorée). Windows prévient quand un menu s'ouvre ; rien ne
/// tourne le reste du temps.
/// </summary>
public static class MenuCorners
{
    private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);
    private static WinEventProc? _proc; // gardé : Windows l'appelle
    private static IntPtr _hook;
    private static readonly HashSet<IntPtr> _touched = new();

    public static void Set(bool on)
    {
        if (on == (_hook != IntPtr.Zero)) return;
        if (on)
        {
            _proc = OnMenu;
            _hook = SetWinEventHook(6, 6 /* EVENT_SYSTEM_MENUPOPUPSTART */, IntPtr.Zero, _proc, 0, 0, 0);
            return;
        }
        UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
        foreach (var h in _touched) Corner(h, 0); // Windows réutilise les mêmes fenêtres pour les menus suivants
        _touched.Clear();
    }

    private static void OnMenu(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time)
    {
        int corner = WindowFrames.CornerOf(Theme.Current.Roundness);
        if (hwnd == IntPtr.Zero || corner == 0 && !_touched.Contains(hwnd)) return;
        Corner(hwnd, corner);
        if (_touched.Count > 64) _touched.RemoveWhere(h => !IsWindow(h));
        _touched.Add(hwnd);
    }

    private static void Corner(IntPtr h, int value) => DwmSetWindowAttribute(h, 33 /* coins */, ref value, sizeof(int));

    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
}
