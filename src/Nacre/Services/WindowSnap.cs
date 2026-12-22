using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using Nacre.Views;
using static Nacre.Native.NativeMethods;

namespace Nacre.Services;

/// <summary>
/// Le rangement des fenêtres des autres applis : zones de Nacre en glissant une fenêtre avec Maj enfoncée, et
/// Windows + flèches. Les calculs sont dans <see cref="SnapZones"/>.
/// <para>Windows prévient du début et de la fin d'un glissement (évènements MOVESIZESTART / END, presque gratuits) ;
/// la souris n'est suivie que <b>pendant</b> un glissement. Nacre ne fait que déplacer la fenêtre : si une appli
/// (administrateur) refuse, elle reste où elle est, et Windows garde ses propres raccourcis pour elle.</para>
/// </summary>
internal static class WindowSnap
{
    private static WinEventProc? _proc; // gardé en vie : Windows l'appelle
    private static IntPtr _hook;
    private static readonly DispatcherTimer _follow = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
    private static IntPtr _dragged;
    private static RECT _dragStart;
    private static RECT? _target;
    private static SnapOverlay? _overlay;
    /// <summary>Le calque n'a pas servi depuis un moment : il est fermé, sa mémoire rendue (recréé au prochain usage).</summary>
    private static readonly DispatcherTimer _release = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(20) };
    /// <summary>Les zones du dernier écran survolé, recalculées seulement si l'écran, sa zone de travail ou le modèle changent.</summary>
    private static (IntPtr monitor, RECT work, string layout, RECT[] zones, int merge) _zonesCache;
    /// <summary>La place d'une fenêtre avant que Nacre la range (GetWindowRect), pour la lui rendre (Windows + ↓, ← / → depuis l'autre côté).</summary>
    private static readonly Dictionary<IntPtr, RECT> _before = new();

    /// <summary>Option avancée : les zones sans Maj, l'accrochage de Windows coupé.</summary>
    public static bool Replace { get; private set; }

    private static bool Enabled => Theme.Current.Snap || Replace;

    public static void Start()
    {
        if (_hook != IntPtr.Zero) return;
        _proc = (_, ev, h, idObject, _, _, _) =>
        {
            if (idObject != 0) return; // OBJID_WINDOW
            try { if (ev == EVENT_SYSTEM_MOVESIZESTART) Begin(h); else End(h); }
            catch (Exception ex) { App.Log(ex); }
        };
        _hook = SetWinEventHook(EVENT_SYSTEM_MOVESIZESTART, EVENT_SYSTEM_MOVESIZEEND, IntPtr.Zero, _proc, 0, 0, 0 /* Nacre compris : ses fenêtres de fichiers se rangent aussi */);
        _follow.Tick += (_, _) => { try { Follow(); } catch (Exception ex) { App.Log(ex); Cancel(); } };
        _release.Tick += (_, _) =>
        {
            _release.Stop();
            if (_overlay == null || _overlay.IsOpen || _dragged != IntPtr.Zero) return;
            _overlay.Close();
            _overlay = null;
        };
    }

    public static void Stop()
    {
        if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
        Cancel();
        _release.Stop();
        _overlay?.Close();
        _overlay = null;
    }

    // ------------------------------------------------------------ glisser une fenêtre

    private static void Begin(IntPtr h)
    {
        Cancel();
        if (!Enabled || FullScreen.Active || !IsAppWindow(h) || !GetWindowRect(h, out _dragStart)) return;
        _dragged = h;
        _follow.Start();
    }

    private static void Follow()
    {
        if (_dragged == IntPtr.Zero || !GetWindowRect(_dragged, out var r)) { Cancel(); return; }
        // La taille change : on redimensionne la fenêtre, ce n'est pas un déplacement
        if (Math.Abs(r.Right - r.Left - (_dragStart.Right - _dragStart.Left)) > 2 || Math.Abs(r.Bottom - r.Top - (_dragStart.Bottom - _dragStart.Top)) > 2)
        {
            Cancel();
            return;
        }
        if (!(Replace || (GetAsyncKeyState(0x10 /* Maj */) & 0x8000) != 0) || !GetCursorPos(out var p))
        {
            _target = null;
            _overlay?.HideZones();
            return;
        }
        var screen = MonitorFromPoint(p, 2);
        var (work, monitor) = WorkArea(screen);
        var c = _zonesCache;
        if (c.monitor != screen || !c.work.Equals(work) || c.layout != Theme.Current.SnapLayout || c.zones == null)
        {
            var layout = SnapZones.Resolve(Theme.Current.SnapLayout, monitor.Right - monitor.Left, monitor.Bottom - monitor.Top);
            int merge = Math.Max(24, (monitor.Right - monitor.Left) / 60); // près du bord commun de deux zones : elles fusionnent
            _zonesCache = c = (screen, work, Theme.Current.SnapLayout, SnapZones.Place(layout, work), merge);
        }
        _target = SnapZones.Target(c.zones, SnapZones.Hit(c.zones, p.X, p.Y, c.merge));
        Overlay().ShowZones(work, c.zones, _target, _dragged);
    }

    private static void End(IntPtr h)
    {
        if (h != _dragged || _dragged == IntPtr.Zero) return;
        var target = _target;
        Cancel();
        if (target is RECT r)
        {
            // Après Windows : s'il a aussi accroché la fenêtre (bord de l'écran), c'est la zone de Nacre qui gagne
            System.Windows.Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Move(h, r, _dragStart));
        }
        else if (GetWindowRect(h, out var now) && !now.Equals(_dragStart)) _before.Remove(h); // posée ailleurs à la main
    }

    private static void Cancel()
    {
        _follow.Stop();
        _dragged = IntPtr.Zero;
        _target = null;
        _overlay?.HideZones();
        if (_overlay != null) { _release.Stop(); _release.Start(); }
    }

    private static SnapOverlay Overlay()
    {
        _release.Stop();
        return _overlay ??= new SnapOverlay();
    }

    // ------------------------------------------------------------ Windows + flèches

    /// <summary>Windows + ← → ↑ ↓ sur la fenêtre au premier plan.</summary>
    public static void Key(KeyCommand command)
    {
        var h = GetForegroundWindow();
        if (!IsAppWindow(h)) return;
        var (work, _) = WorkArea(MonitorFromWindow(h, 2));
        bool zoomed = IsZoomed(h), resizable = (GetWindowLongPtr(h, GWL_STYLE).ToInt64() & WS_THICKFRAME) != 0;
        switch (command)
        {
            case KeyCommand.SnapUp:
                if (!zoomed && resizable)
                {
                    Remember(h);
                    WindowAnimations.Move(h, () => { ShowWindow(h, SW_MAXIMIZE); return true; });
                    Flash(work, IntPtr.Zero);
                }
                return;
            case KeyCommand.SnapDown:
                if (zoomed) { WindowAnimations.Move(h, () => { ShowWindow(h, SW_RESTORE); return true; }); return; }
                if (VisibleRect(h, out var vis) && (SnapZones.SpotOf(vis, work) != SnapSpot.None || _before.ContainsKey(h))) GiveBack(h, work);
                else ShowWindow(h, SW_MINIMIZE);
                return;
            case KeyCommand.SnapLeft or KeyCommand.SnapRight:
                if (!resizable) return;
                var spot = !zoomed && VisibleRect(h, out var v) ? SnapZones.SpotOf(v, work) : SnapSpot.None;
                var next = SnapZones.Next(spot, command == KeyCommand.SnapLeft);
                if (next == SnapSpot.None) { GiveBack(h, work); return; }
                var target = SnapZones.Place(next, work);
                Move(h, target, null);
                Flash(target, IntPtr.Zero); // par-dessus : la fenêtre couvre toute sa place, un éclair derrière elle ne se verrait pas
                return;
        }
    }

    private static void Flash(RECT r, IntPtr below)
    {
        Overlay().Flash(r, below);
        _release.Start();
    }

    /// <summary>Rend à la fenêtre sa place d'avant, ou une place au milieu de l'écran.</summary>
    private static void GiveBack(IntPtr h, RECT work) => WindowAnimations.Move(h, () =>
    {
        if (IsZoomed(h)) ShowWindow(h, SW_RESTORE);
        if (_before.Remove(h, out var r)) return SetWindowPos(h, IntPtr.Zero, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        return Place(h, SnapZones.Centered(work));
    });

    private static void Remember(IntPtr h, RECT? rect = null)
    {
        if (_before.ContainsKey(h)) return;
        if (rect is RECT r || !IsZoomed(h) && GetWindowRect(h, out r)) _before[h] = r;
        if (_before.Count > 64) foreach (var dead in _before.Keys.Where(k => !IsWindow(k)).ToList()) _before.Remove(dead);
    }

    /// <summary>Range la fenêtre dans <paramref name="target"/> (bord visible de la fenêtre, sans son ombre).</summary>
    public static void Move(IntPtr h, RECT target, RECT? before)
    {
        if (!IsWindow(h)) return;
        Remember(h, before);
        // Animé : la fenêtre glisse jusqu'à sa place (le déplacement lui-même se fait sur le fil des animations)
        bool placed = WindowAnimations.Move(h, () =>
        {
            if (IsZoomed(h)) ShowWindow(h, SW_RESTORE);
            return Place(h, target);
        });
        if (!placed) _before.Remove(h); // refusé (administrateur) : rien n'a bougé
    }

    private static bool Place(IntPtr h, RECT target)
    {
        // Windows 10 et 11 ajoutent autour des fenêtres un bord invisible (pour l'ombre et la poignée) : on le compte en plus
        if (!GetWindowRect(h, out var win)) return false;
        if (!VisibleRect(h, out var vis)) vis = win;
        int l = vis.Left - win.Left, t = vis.Top - win.Top, r = win.Right - vis.Right, b = win.Bottom - vis.Bottom;
        return SetWindowPos(h, IntPtr.Zero, target.Left - l, target.Top - t, target.Right - target.Left + l + r, target.Bottom - target.Top + t + b,
            SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    private static bool VisibleRect(IntPtr h, out RECT r) => DwmGetWindowAttribute(h, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out r, Marshal.SizeOf<RECT>()) == 0;

    // ------------------------------------------------------------ option avancée : remplacer l'accrochage de Windows

    /// <summary>
    /// Allumé : les zones de Nacre s'affichent dès qu'on glisse une fenêtre, et l'accrochage de Windows (bords de l'écran,
    /// menu en haut) est coupé, seulement pour cette session de Windows (rien n'est enregistré). Éteint : remis comme avant.
    /// </summary>
    public static void SetReplace(bool on)
    {
        if (on == Replace) return;
        Replace = on;
        if (on)
        {
            if (!SystemParametersInfo(SPI_GETWINARRANGING, 0, out int was, 0)) was = 1;
            Recovery.Set("arranging", was);
            if (was != 0) SystemParametersInfo(SPI_SETWINARRANGING, 0, IntPtr.Zero, SPIF_SENDCHANGE);
        }
        else
        {
            if (Recovery.Get("arranging") is int was && was != 0) SystemParametersInfo(SPI_SETWINARRANGING, 1, IntPtr.Zero, SPIF_SENDCHANGE);
            Recovery.Set("arranging", null);
        }
    }

    /// <summary>Nacre s'est arrêté sans remettre l'accrochage de Windows : on le remet au démarrage.</summary>
    internal static void RecoverAfterCrash()
    {
        if (Recovery.Get("arranging") is not int was) return;
        if (was != 0) SystemParametersInfo(SPI_SETWINARRANGING, 1, IntPtr.Zero, SPIF_SENDCHANGE);
        Recovery.Set("arranging", null);
    }

    // ------------------------------------------------------------ outils

    /// <summary>Fenêtres de Windows qu'on ne range ni n'habille : bureau, barre des tâches, Démarrer…</summary>
    private static readonly HashSet<string> Shell = new()
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow",
        "MultitaskingViewFrame", "ForegroundStaging", "TaskSwitcherWnd", "LockScreenControllerProxyWindow", "TopLevelWindowForOverflowXamlIsland",
    };

    [ThreadStatic] private static StringBuilder? _clsBuffer; // une par fil (interface et animations des fenêtres)
    private static StringBuilder _cls => _clsBuffer ??= new StringBuilder(64);

    /// <summary>Une vraie fenêtre d'appli : visible, avec un cadre, pas une fenêtre de Windows ni de Nacre.</summary>
    internal static bool IsAppWindow(IntPtr h)
    {
        if (h == IntPtr.Zero || !IsWindowVisible(h) || IsIconic(h)) return false;
        if (GetWindowThreadProcessId(h, out uint pid) == 0 || pid == (uint)Environment.ProcessId && !WindowTracker.IsOwn(h)) return false;
        long style = GetWindowLongPtr(h, GWL_STYLE).ToInt64(), ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
        if ((style & WS_CAPTION) != WS_CAPTION || (style & WS_CHILD) != 0) return false;
        if ((ex & WS_EX_TOOLWINDOW) != 0 && (ex & WS_EX_APPWINDOW) == 0) return false;
        _cls.Clear();
        GetClassName(h, _cls, _cls.Capacity);
        return !Shell.Contains(_cls.ToString());
    }

    /// <summary>La zone de travail (sans le dock ou la barre réservés) et tout l'écran.</summary>
    internal static (RECT work, RECT monitor) WorkArea(IntPtr monitor)
    {
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (GetMonitorInfo(monitor, ref mi)) return (mi.rcWork, mi.rcMonitor);
        var all = new RECT { Right = GetSystemMetrics(0), Bottom = GetSystemMetrics(1) };
        return (all, all);
    }

    private const uint EVENT_SYSTEM_MOVESIZESTART = 0x000A, EVENT_SYSTEM_MOVESIZEEND = 0x000B;
    private const int GWL_STYLE = -16, SW_MAXIMIZE = 3, SW_MINIMIZE = 6, SW_RESTORE = 9;
    private const long WS_CAPTION = 0x00C00000, WS_THICKFRAME = 0x00040000, WS_CHILD = 0x40000000;
    private const uint SWP_NOOWNERZORDER = 0x0200;
    /// <summary>Accrochage de Windows : la valeur se donne dans le 2e paramètre (uiParam), pas dans pvParam comme le dit la doc.</summary>
    private const int SPI_GETWINARRANGING = 0x0082, SPI_SETWINARRANGING = 0x0083, SPIF_SENDCHANGE = 0x2;

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT p, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO mi);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT value, int size);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] private static extern bool SystemParametersInfo(int action, int param, out int value, int winIni);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] private static extern bool SystemParametersInfo(int action, int param, IntPtr value, int winIni);
}

/// <summary>
/// Ce que Nacre a changé dans Windows et doit remettre, même après un plantage : noté dans
/// <c>%APPDATA%\Nacre\a-remettre.json</c> tant que c'est changé, et remis au démarrage suivant s'il est encore là.
/// </summary>
internal static class Recovery
{
    private static readonly string FilePath = Path.Combine(Settings.Folder, "a-remettre.json");
    private static Dictionary<string, int>? _values;

    private static Dictionary<string, int> Values
    {
        get
        {
            if (_values != null) return _values;
            try { _values = File.Exists(FilePath) ? System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(FilePath)) : null; }
            catch { _values = null; }
            return _values ??= new();
        }
    }

    public static int? Get(string key) => Values.TryGetValue(key, out int v) ? v : null;

    public static void Set(string key, int? value)
    {
        if (value is int v) { if (Get(key) == v) return; Values[key] = v; }
        else if (!Values.Remove(key)) return;
        try
        {
            if (Values.Count == 0) File.Delete(FilePath);
            else { Directory.CreateDirectory(Settings.Folder); File.WriteAllText(FilePath, System.Text.Json.JsonSerializer.Serialize(Values)); }
        }
        catch (Exception ex) { App.Log(ex); }
    }
}
