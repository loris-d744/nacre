using System.Diagnostics;
using System.Text;
using System.Windows.Media;
using Nacre.Models;
using Nacre.Native;
using static Nacre.Native.NativeMethods;

namespace Nacre.Services;

public sealed class OpenWindow : Observable
{
    public IntPtr Handle { get; init; }
    private string _title = "";
    public string Title { get => _title; set => Set(ref _title, value); }
    public ImageSource? Icon { get; set; }
    private bool _active;
    public bool IsActive { get => _active; set => Set(ref _active, value); }
}

/// <summary>Liste les fenêtres ouvertes, comme la barre des tâches de Windows.</summary>
public static class WindowTracker
{
    private static readonly Dictionary<IntPtr, ImageSource?> IconCache = new();
    private static readonly uint OwnPid = (uint)Environment.ProcessId;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<IntPtr, byte> Ignored = new();

    /// <summary>Fenêtres que le dock ne doit pas montrer (ex. la page des Paramètres cachée de l'éclairage nocturne).</summary>
    public static void Ignore(IntPtr hwnd, bool on)
    {
        if (on) Ignored[hwnd] = 0;
        else Ignored.TryRemove(hwnd, out _);
    }

    /// <summary>
    /// L'éclairage nocturne ouvre la page des Paramètres en cachette (voir ModernNightLight). Vrai pendant ce temps, avant même que
    /// Nacre ait vu la fenêtre : les évènements de Windows arrivent sur plusieurs fils, dans n'importe quel ordre.
    /// </summary>
    public static volatile bool OpeningSecretly;

    /// <summary>Une fenêtre que Nacre cache volontairement : les animations ne doivent ni la montrer ni l'animer.</summary>
    public static bool IsSecret(IntPtr hwnd)
    {
        if (Ignored.ContainsKey(hwnd)) return true;
        if (!OpeningSecretly) return false;
        var cls = new StringBuilder(32);
        return GetClassName(hwnd, cls, 32) != 0 && cls.ToString() == "ApplicationFrameWindow";
    }

    /// <summary>
    /// Les fenêtres de Nacre qui se comportent comme celles d'une appli (l'explorateur de fichiers) : dock, Alt+Tab,
    /// rangement et animations les traitent comme les autres. Elles se rangent sous l'icône de l'Explorateur.
    /// </summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<IntPtr, byte> Own = new();
    public static void SetOwn(IntPtr hwnd, bool on) { if (on) Own[hwnd] = 0; else Own.TryRemove(hwnd, out _); }
    public static bool IsOwn(IntPtr hwnd) => Own.ContainsKey(hwnd);
    private static readonly string ExplorerExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    /// <param name="allDesktops">Aussi les fenêtres des autres bureaux virtuels (cachées par Windows tant qu'on n'y est pas).</param>
    public static List<(IntPtr hwnd, string title)> Enumerate(bool allDesktops = false)
    {
        var list = new List<(IntPtr, string)>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || Ignored.ContainsKey(h)) return true;
            if (GetWindow(h, GW_OWNER) != IntPtr.Zero) return true;
            long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
            if ((ex & WS_EX_TOOLWINDOW) != 0 && (ex & WS_EX_APPWINDOW) == 0) return true;
            // Cachée par Windows : 2 = « par l'interface », c'est le cas des fenêtres d'un autre bureau virtuel
            if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0 && !(allDesktops && cloaked == 2)) return true;
            GetWindowThreadProcessId(h, out uint pid);
            if (pid == OwnPid && !IsOwn(h)) return true;
            int len = GetWindowTextLength(h);
            if (len == 0) return true;
            var sb = new StringBuilder(len + 1);
            GetWindowText(h, sb, sb.Capacity);
            var cls = new StringBuilder(64);
            GetClassName(h, cls, cls.Capacity);
            var c = cls.ToString();
            if (c is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return true;
            list.Add((h, sb.ToString()));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static ImageSource? GetIcon(IntPtr hwnd)
    {
        if (IconCache.TryGetValue(hwnd, out var cached)) return cached;
        ImageSource? img = null;

        // L'exe du processus donne en général la meilleure icône
        GetWindowThreadProcessId(hwnd, out uint pid);
        var exe = IsOwn(hwnd) ? ExplorerExe : GetProcessPath(pid);
        if (exe != null && !exe.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
            img = ShellIcons.FromFile(exe);

        if (img == null)
        {
            foreach (var type in new[] { 1, 2, 0 }) // ICON_BIG, ICON_SMALL2, ICON_SMALL
            {
                SendMessageTimeout(hwnd, WM_GETICON, new IntPtr(type), IntPtr.Zero, 0x2, 100, out IntPtr h);
                if (h != IntPtr.Zero) { img = ShellIcons.FromHIcon(h); break; }
            }
        }
        if (img == null)
        {
            var h = GetClassLongPtr(hwnd, GCLP_HICON);
            if (h != IntPtr.Zero) img = ShellIcons.FromHIcon(h);
        }
        IconCache[hwnd] = img;
        return img;
    }

    public static void Forget(IntPtr hwnd) => IconCache.Remove(hwnd);

    /// <summary>Clic sur une fenêtre dans la barre : l'affiche, ou la réduit si elle est déjà devant.</summary>
    public static void Toggle(IntPtr hwnd, IntPtr lastForeground)
    {
        if (hwnd == lastForeground && !IsIconic(hwnd))
        {
            ShowWindow(hwnd, SW_MINIMIZE);
            return;
        }
        if (IsIconic(hwnd)) { WindowAnimations.Restoring(hwnd); ShowWindow(hwnd, SW_RESTORE); }
        SetForegroundWindow(hwnd);
    }

    /// <summary>Réduit toutes les fenêtres pour revenir au bureau.</summary>
    public static void MinimizeAll()
    {
        foreach (var (h, _) in Enumerate())
            if (!IsIconic(h)) ShowWindow(h, SW_MINIMIZE);
    }
    // ------------------------------------------------------------ infos et actions sur une fenêtre

    public static string? ProcessPath(IntPtr hwnd)
    {
        if (IsOwn(hwnd)) return ExplorerExe;
        GetWindowThreadProcessId(hwnd, out uint pid);
        return GetProcessPath(pid);
    }

    /// <summary>Identifiant d'appli (AppUserModelID) que la fenêtre déclare, s'il y en a un.</summary>
    public static string? AppUserModelId(IntPtr hwnd)
    {
        if (IsOwn(hwnd)) return "Microsoft.Windows.Explorer";
        try
        {
            var iid = typeof(IPropertyStore).GUID;
            if (SHGetPropertyStoreForWindow(hwnd, ref iid, out var store) != 0 || store == null) return null;
            try
            {
                var key = new PropertyKey { fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), pid = 5 };
                if (store.GetValue(ref key, out var pv) != 0) return null;
                try { return pv.vt == 31 /* VT_LPWSTR */ ? System.Runtime.InteropServices.Marshal.PtrToStringUni(pv.p) : null; }
                finally { PropVariantClear(ref pv); }
            }
            finally { System.Runtime.InteropServices.Marshal.ReleaseComObject(store); }
        }
        catch { return null; }
    }

    public static bool IsMinimized(IntPtr hwnd) => IsIconic(hwnd);
    public static bool IsAlive(IntPtr hwnd) => IsWindow(hwnd) && IsWindowVisible(hwnd);

    /// <summary>Titre de la fenêtre.</summary>
    public static string TitleOf(IntPtr hwnd)
    {
        int n = GetWindowTextLength(hwnd);
        if (n <= 0) return "";
        var sb = new StringBuilder(n + 1);
        GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }
    public static bool IsMaximized(IntPtr hwnd) => IsZoomed(hwnd);

    public static void Minimize(IntPtr hwnd) => ShowWindow(hwnd, SW_MINIMIZE);
    public static void Maximize(IntPtr hwnd) { ShowWindow(hwnd, 3 /* SW_MAXIMIZE */); SetForegroundWindow(hwnd); }
    public static void Restore(IntPtr hwnd) { WindowAnimations.Restoring(hwnd); ShowWindow(hwnd, SW_RESTORE); SetForegroundWindow(hwnd); }
    public static void Close(IntPtr hwnd)
    {
        WindowAnimations.Closing(hwnd); // photo pour l'animation de fermeture
        PostMessage(hwnd, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>
    /// Termine de force les programmes de ces fenêtres (comme « Fin de tâche » du Gestionnaire des tâches).
    /// Les applis du Store sont hébergées par ApplicationFrameHost : on vise le vrai programme à l'intérieur.
    /// Jamais l'Explorateur (il porte le bureau Windows) ni Nacre lui-même.
    /// </summary>
    public static void Kill(IEnumerable<IntPtr> windows)
    {
        var pids = new HashSet<uint>();
        foreach (var w in windows)
        {
            GetWindowThreadProcessId(w, out uint pid);
            if (NameOf(pid) == "applicationframehost")
            {
                uint inner = 0;
                EnumChildWindows(w, (c, _) =>
                {
                    GetWindowThreadProcessId(c, out uint p);
                    if (p != pid) { inner = p; return false; }
                    return true;
                }, IntPtr.Zero);
                pid = inner;
            }
            if (pid != 0 && pid != Environment.ProcessId && NameOf(pid) is not ("explorer" or "applicationframehost" or "")) pids.Add(pid);
        }
        foreach (var pid in pids)
        {
            try { using var p = System.Diagnostics.Process.GetProcessById((int)pid); p.Kill(); }
            catch (Exception ex) { App.Log(ex); }
        }
    }

    /// <summary>Peut-on terminer ces fenêtres (pas l'Explorateur) ?</summary>
    public static bool CanKill(IEnumerable<IntPtr> windows) => windows.Any(w =>
    {
        GetWindowThreadProcessId(w, out uint pid);
        return pid != Environment.ProcessId && NameOf(pid) is not ("explorer" or "");
    });

    private static string NameOf(uint pid)
    {
        try { using var p = System.Diagnostics.Process.GetProcessById((int)pid); return p.ProcessName.ToLowerInvariant(); }
        catch { return ""; }
    }

    private delegate bool EnumChildProc(IntPtr hwnd, IntPtr lParam);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr parent, EnumChildProc fn, IntPtr lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hWnd);

    [System.Runtime.InteropServices.DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid iid, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Interface)] out IPropertyStore store);

    [System.Runtime.InteropServices.DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pv);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey { public Guid fmtid; public uint pid; }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct PropVariant { public ushort vt; public ushort r1, r2, r3; public IntPtr p; public IntPtr p2; }

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),
     System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [System.Runtime.InteropServices.PreserveSig] int GetCount(out uint c);
        [System.Runtime.InteropServices.PreserveSig] int GetAt(uint i, out PropertyKey k);
        [System.Runtime.InteropServices.PreserveSig] int GetValue(ref PropertyKey k, out PropVariant v);
        [System.Runtime.InteropServices.PreserveSig] int SetValue(ref PropertyKey k, ref PropVariant v);
        [System.Runtime.InteropServices.PreserveSig] int Commit();
    }
}
