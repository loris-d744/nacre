using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Nacre.Services;

/// <summary>
/// Luminosité de l'écran principal. Un écran de PC fixe se règle par son câble (DDC/CI, fonctions « dxva2 » de Windows) ;
/// l'écran d'un portable par Windows (WMI). Parler à l'écran prend 50 à 100 ms : tout se fait sur un petit fil à part, qui
/// dort tant qu'on ne demande rien, et seule la dernière valeur demandée est envoyée (un curseur glissé vite ne s'accumule pas).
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

    /// <summary>Faux si l'écran ne se règle pas (pas de DDC/CI) ; null tant qu'on ne sait pas encore.</summary>
    public static bool? Available => _way switch { Way.Unknown => null, Way.None => false, _ => true };

    /// <summary>La luminosité connue (0 à 100), -1 si on ne la connaît pas encore.</summary>
    public static int Level => _level;

    /// <summary>La luminosité a changé (clavier, curseur ou relecture). Toujours sur le fil de l'interface.</summary>
    public static event Action<int>? Changed;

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
                bool read, report = false;
                int steps, wanted;
                lock (_lock) { read = _reread || _steps != 0 || _way == Way.Unknown; _reread = false; }
                if (read && (_way == Way.Unknown ? Detect() : Read()) is int current)
                {
                    lock (_lock)
                    {
                        _readAt = Environment.TickCount64;
                        // Une valeur demandée pendant la lecture reste prioritaire
                        if (_wanted < 0 || _wanted == applied) { _level = current; applied = current; _wanted = current; }
                        report = true;
                    }
                }
                lock (_lock)
                {
                    steps = _steps;
                    _steps = 0;
                    if (_level < 0 && steps != 0) { _level = 50; }
                    for (int i = 0; i < Math.Abs(steps); i++) _level = LevelMath.BrightStep(_level, steps > 0);
                    if (steps != 0) { _wanted = _level; report = true; }
                    wanted = _wanted;
                }
                if (report && _level >= 0) { int l = _level; _ui?.BeginInvoke(() => Changed?.Invoke(l)); }
                if (wanted >= 0 && wanted != applied && _way is Way.Ddc or Way.Wmi)
                {
                    Write(wanted);
                    applied = wanted;
                    continue; // une autre valeur a pu arriver pendant l'envoi
                }
            }
            catch (Exception ex) { App.Log(ex); }
            _wake.WaitOne();
        }
    }

    // ------------------------------------------------------------ DDC/CI (écran branché par câble)

    private static PHYSICAL_MONITOR[]? _monitors;
    private static uint _min, _max = 100;

    private static int? Detect()
    {
        if (DdcOpen() && DdcRead() is int d) { _way = Way.Ddc; return d; }
        DdcClose();
        if (WmiRead() is int w) { _way = Way.Wmi; return w; }
        _way = Way.None;
        return null;
    }

    private static int? Read() => _way switch { Way.Ddc => DdcRead(), Way.Wmi => WmiRead(), _ => null };

    private static void Write(int level)
    {
        if (_way == Way.Wmi) { WmiWrite(level); return; }
        if (_monitors == null) return;
        // Bornes lues avec la valeur (une seule question à l'écran par envoi)
        foreach (var m in _monitors) SetMonitorBrightness(m.hPhysicalMonitor, (uint)Math.Round(_min + (_max - _min) * level / 100.0));
    }

    private static bool DdcOpen()
    {
        var mon = MonitorFromPoint(0, 1 /* MONITOR_DEFAULTTOPRIMARY */);
        if (!GetNumberOfPhysicalMonitorsFromHMONITOR(mon, out uint n) || n == 0) return false;
        var list = new PHYSICAL_MONITOR[n];
        if (!GetPhysicalMonitorsFromHMONITOR(mon, n, list)) return false;
        _monitors = list;
        return true;
    }

    private static void DdcClose()
    {
        if (_monitors != null) DestroyPhysicalMonitors((uint)_monitors.Length, _monitors);
        _monitors = null;
    }

    private static int? DdcRead()
    {
        if (_monitors == null) return null;
        foreach (var m in _monitors)
            if (GetMonitorBrightness(m.hPhysicalMonitor, out uint min, out uint cur, out uint max) && max > min)
            {
                (_min, _max) = (min, max);
                return (int)Math.Round((Math.Clamp(cur, min, max) - min) * 100.0 / (max - min));
            }
        return null;
    }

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

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(long pt, uint flags);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr mon, out uint count);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr mon, uint count, [Out] PHYSICAL_MONITOR[] list);
    [DllImport("dxva2.dll")] private static extern bool DestroyPhysicalMonitors(uint count, PHYSICAL_MONITOR[] list);
    [DllImport("dxva2.dll")] private static extern bool GetMonitorBrightness(IntPtr h, out uint min, out uint cur, out uint max);
    [DllImport("dxva2.dll")] private static extern bool SetMonitorBrightness(IntPtr h, uint value);
}
