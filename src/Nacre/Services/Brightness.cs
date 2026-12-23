using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Nacre.Services;

/// <summary>
/// Luminosité de l'écran, sans aucune autre appli. Plusieurs écrans réglables suivent ensemble ; le niveau montré est celui de
/// l'écran principal. Un écran de PC fixe se règle par son câble (DDC/CI, fonctions « dxva2 » de Windows) ;
/// l'écran d'un portable par Windows (WMI). Parler à l'écran prend 50 à 100 ms : tout se fait sur un petit fil à part, qui
/// dort tant qu'on ne demande rien, et seule la dernière valeur demandée est envoyée (un curseur glissé vite ne s'accumule pas).
/// <para>Un écran peut ne pas répondre (il s'allume, il sort de veille, une autre appli lui parle au même moment) : on redemande
/// plusieurs fois, et on ne conclut jamais pour toujours qu'il ne se règle pas.</para>
/// </summary>
public static class Brightness
{
    private enum Way { Unknown, None, Ddc, Wmi }

    private static readonly object _lock = new();
    private static readonly AutoResetEvent _wake = new(false);
    private static Dispatcher? _ui;
    private static Thread? _thread;
    private static Way _way = Way.Unknown;
    private static int _level = -1, _wanted = -1, _steps;
    private static bool _reread;
    private static long _readAt;
    /// <summary>Après ce temps (ms) sans lecture, l'écran a pu être réglé par ses propres boutons : on relit avant un pas.</summary>
    private const int StaleMs = 20_000;
    /// <summary>Écran muet : attentes (ms) avant de redemander tout seul (au démarrage du PC, il n'est pas toujours prêt), puis plus rien.</summary>
    private static readonly int[] RetryMs = { 4_000, 15_000, 45_000 };
    private static int _retries;
    private static bool _reopen;

    /// <summary>Faux si l'écran ne se règle pas (pas de DDC/CI) ; null tant qu'on ne sait pas encore.</summary>
    public static bool? Available => _way switch { Way.Unknown => null, Way.None => false, _ => true };

    /// <summary>La luminosité connue (0 à 100), -1 si on ne la connaît pas encore.</summary>
    public static int Level => _level;

    /// <summary>La luminosité a changé (clavier, curseur ou relecture). Toujours sur le fil de l'interface.</summary>
    public static event Action<int>? Changed;

    /// <summary>Une touche a été pressée, mais l'écran ne répond pas. Toujours sur le fil de l'interface.</summary>
    public static event Action? Silent;

    /// <summary>Écran branché, débranché, rallumé ou PC sorti de veille : l'accès à l'écran est à refaire avant la prochaine demande.</summary>
    public static void ScreensChanged() { lock (_lock) (_reopen, _readAt) = (true, 0); }

    /// <summary>Relit la luminosité de l'écran (à l'ouverture des réglages rapides : les boutons de l'écran ont pu la changer).</summary>
    public static void Refresh()
    {
        lock (_lock) _reread = true;
        Wake();
    }

    /// <summary>Le curseur des réglages rapides.</summary>
    public static void Set(int level)
    {
        level = Math.Clamp(level, 0, 100);
        lock (_lock) { _wanted = level; _level = level; }
        Wake();
    }

    /// <summary>Un cran avec la molette (5 %), depuis les réglages rapides.</summary>
    public static int Nudge(bool up)
    {
        int next = LevelMath.Step(Math.Max(0, _level), up, 5);
        if (_level >= 0) Set(next);
        return next;
    }

    /// <summary>Ctrl + Windows + ↑ / ↓ : un cran (10 %).</summary>
    public static void Step(bool up)
    {
        int now = -1;
        lock (_lock)
        {
            bool stale = _level < 0 || Environment.TickCount64 - _readAt > StaleMs;
            if (stale) _steps += up ? 1 : -1; // le fil relit d'abord, puis fait les pas
            else now = _wanted = _level = LevelMath.BrightStep(_level, up);
        }
        Wake();
        if (now >= 0) Changed?.Invoke(now);
    }

    private static void Wake()
    {
        _ui ??= Dispatcher.CurrentDispatcher;
        if (_thread == null)
        {
            _thread = new Thread(Loop) { IsBackground = true, Name = "Luminosité" };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }
        _wake.Set();
    }

    private static void Loop()
    {
        int applied = -1;
        while (true)
        {
            try
            {
                bool read, report = false, silent = false;
                int steps, wanted;
                lock (_lock)
                {
                    read = _reread || _steps != 0 || _way is Way.Unknown or Way.None;
                    _reread = false;
                    if (_reopen) { _reopen = false; _way = Way.Unknown; }
                }
                if (read)
                {
                    int? got = _way is Way.Unknown or Way.None ? Detect() : Read() ?? Detect(); // accès perdu (écran rallumé) : on le refait
                    if (got is int current) lock (_lock)
                    {
                        _readAt = Environment.TickCount64;
                        _retries = 0;
                        // Une valeur demandée pendant la lecture reste prioritaire
                        if (_wanted < 0 || _wanted == applied) { _level = current; applied = current; _wanted = current; }
                        report = true;
                    }
                }
                lock (_lock)
                {
                    steps = _steps;
                    _steps = 0;
                    if (_way == Way.None) (silent, steps) = (steps != 0, 0); // rien à régler : surtout pas un niveau inventé
                    for (int i = 0; i < Math.Abs(steps) && _level >= 0; i++) _level = LevelMath.BrightStep(_level, steps > 0);
                    if (steps != 0 && _level >= 0) { _wanted = _level; report = true; }
                    wanted = _wanted;
                }
                if (silent) _ui?.BeginInvoke(() => Silent?.Invoke());
                if (report && _level >= 0) { int l = _level; _ui?.BeginInvoke(() => Changed?.Invoke(l)); }
                if (wanted >= 0 && wanted != applied && (_way is Way.Ddc or Way.Wmi))
                {
                    if (!Write(wanted) && Detect() != null) Write(wanted);
                    applied = wanted;
                    continue; // une autre valeur a pu arriver pendant l'envoi
                }
            }
            catch (Exception ex) { App.Log(ex); }
            if (_way == Way.None && _retries < RetryMs.Length) _wake.WaitOne(RetryMs[_retries++]); else _wake.WaitOne();
        }
    }

    // ------------------------------------------------------------ DDC/CI (écran branché par câble)

    /// <summary>Un écran qui répond, avec ses propres bornes. L'écran principal est le premier.</summary>
    private sealed record Screen(IntPtr Handle, uint Min, uint Max);

    private static readonly List<PHYSICAL_MONITOR[]> _opened = new();
    private static readonly List<Screen> _screens = new();

    private static int? Detect()
    {
        if (DdcOpen() is int d) { _way = Way.Ddc; return d; }
        if (WmiRead() is int w) { _way = Way.Wmi; return w; }
        _way = Way.None;
        return null;
    }

    private static int? Read() => _way switch { Way.Ddc => DdcRead(), Way.Wmi => WmiRead(), _ => null };

    /// <summary>Faux si aucun écran n'a accepté.</summary>
    private static bool Write(int level)
    {
        if (_way == Way.Wmi) { WmiWrite(level); return true; }
        bool any = false;
        foreach (var s in _screens)
            for (int i = 0; i < Tries; i++)
            {
                if (SetMonitorBrightness(s.Handle, (uint)Math.Round(s.Min + (s.Max - s.Min) * level / 100.0))) { any = true; break; }
                Thread.Sleep(PauseMs);
            }
        return any;
    }

    private const int Tries = 3, PauseMs = 40;

    /// <summary>Ouvre tous les écrans et garde ceux qui répondent. Rend le niveau du premier.</summary>
    private static int? DdcOpen()
    {
        DdcClose();
        var primary = MonitorFromPoint(0, 1 /* MONITOR_DEFAULTTOPRIMARY */);
        var all = new List<IntPtr> { primary };
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (m, _, _, _) => { if (m != primary) all.Add(m); return true; }, IntPtr.Zero);
        int? level = null;
        foreach (var mon in all)
        {
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(mon, out uint n) || n == 0) continue;
            var list = new PHYSICAL_MONITOR[n];
            if (!GetPhysicalMonitorsFromHMONITOR(mon, n, list)) continue;
            _opened.Add(list);
            foreach (var m in list)
                if (Ask(m.hPhysicalMonitor) is var (min, cur, max))
                {
                    _screens.Add(new Screen(m.hPhysicalMonitor, min, max));
                    level ??= Percent(min, cur, max);
                }
        }
        if (level == null) DdcClose();
        return level;
    }

    private static void DdcClose()
    {
        foreach (var l in _opened) DestroyPhysicalMonitors((uint)l.Length, l);
        _opened.Clear();
        _screens.Clear();
    }

    private static int Percent(uint min, uint cur, uint max) => (int)Math.Round((Math.Clamp(cur, min, max) - min) * 100.0 / (max - min));

    /// <summary>Le niveau et les bornes d'un écran ; plusieurs essais, car il lui arrive de ne pas répondre une fois.</summary>
    private static (uint min, uint cur, uint max)? Ask(IntPtr h)
    {
        for (int i = 0; i < Tries; i++)
        {
            if (GetMonitorBrightness(h, out uint min, out uint cur, out uint max) && max > min) return (min, cur, max);
            Thread.Sleep(PauseMs);
        }
        return null;
    }

    private static int? DdcRead() => _screens.Count > 0 && Ask(_screens[0].Handle) is var (min, cur, max) ? Percent(min, cur, max) : null;

    // ------------------------------------------------------------ WMI (écran d'un portable)

    private static int? WmiRead()
    {
        try
        {
            dynamic wmi = Marshal.BindToMoniker(@"winmgmts:{impersonationLevel=impersonate}!root\wmi");
            foreach (dynamic o in wmi.ExecQuery("SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE"))
                return (int)o.CurrentBrightness;
        }
        catch { }
        return null;
    }

    private static void WmiWrite(int level)
    {
        try
        {
            dynamic wmi = Marshal.BindToMoniker(@"winmgmts:{impersonationLevel=impersonate}!root\wmi");
            foreach (dynamic o in wmi.ExecQuery("SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE"))
                o.WmiSetBrightness(1, (byte)level);
        }
        catch (Exception ex) { App.Log(ex); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szPhysicalMonitorDescription;
    }

    private delegate bool MonitorProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc proc, IntPtr data);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(long pt, uint flags);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr mon, out uint count);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr mon, uint count, [Out] PHYSICAL_MONITOR[] list);
    [DllImport("dxva2.dll")] private static extern bool DestroyPhysicalMonitors(uint count, PHYSICAL_MONITOR[] list);
    [DllImport("dxva2.dll")] private static extern bool GetMonitorBrightness(IntPtr h, out uint min, out uint cur, out uint max);
    [DllImport("dxva2.dll")] private static extern bool SetMonitorBrightness(IntPtr h, uint value);
}
