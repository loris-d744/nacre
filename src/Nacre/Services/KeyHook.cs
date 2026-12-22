using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Nacre.Services;

/// <summary>
/// Le crochet clavier de Nacre : touche Windows seule (recherche), Alt+Tab (sélecteur), Windows+Tab (vue d'ensemble).
/// Les autres touches et raccourcis ne font que passer. Les règles sont dans <see cref="KeyLogic"/>.
/// <para>Il tourne sur son propre fil, qui ne fait rien d'autre : même si l'interface est occupée, le clavier ne ralentit
/// pas. Si elle ne répond plus, l'Alt+Tab de Windows reprend la main ; si Nacre s'arrête, Windows retire le crochet.</para>
/// </summary>
public sealed class KeyHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104, WM_QUIT = 0x0012;
    /// <summary>Touche « vide » (non attribuée).</summary>
    private const byte VK_MASK = 0xE8;
    private const int LLKHF_INJECTED = 0x10;
    /// <summary>L'interface n'a pas répondu depuis ce temps (ms) : elle est bloquée, Windows s'occupe d'Alt+Tab.</summary>
    private const int StuckMs = 700;

    private readonly HookProc _proc; // gardé en vie : sinon le ramasse-miettes le libère et Windows plante le crochet
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly KeyLogic _logic;
    private readonly object _lock = new();
    private Thread? _thread;
    private uint _threadId;
    private IntPtr _hook;
    private long _waitingSince; // 0 = l'interface a tout traité

#if DEBUG
    /// <summary>Copie de debug : accepter les touches simulées, pour essayer Alt+Tab depuis un script.</summary>
    private static readonly bool AcceptInjected = Environment.GetEnvironmentVariable("NACRE_TEST_TOUCHES") == "1";
#else
    private const bool AcceptInjected = false;
#endif

    /// <summary>Une commande du clavier. Toujours sur le fil de l'interface.</summary>
    public event Action<KeyCommand>? Command;
    /// <summary>Alt + F4, appelé sur le fil du clavier, avant que la fenêtre ne le reçoive (rester très court).</summary>
    public static Action? CloseKey;

    public KeyHook()
    {
        _proc = Callback;
        _logic = new KeyLogic(vk => (GetAsyncKeyState(vk) & 0x8000) != 0, LeaveToWindows, () => FullScreen.Active);
    }

    /// <summary>Alt+Tab, Windows+Tab, les raccourcis des bureaux et Windows + flèches par Nacre, ou par Windows. S'applique tout de suite.</summary>
    public void Configure(bool altTab, bool overview, bool desktops, bool snap)
    {
        lock (_lock) (_logic.AltTab, _logic.Overview, _logic.Desktops, _logic.Snap) = (altTab, overview, desktops, snap);
    }

    /// <summary>Touches de volume, luminosité, capture et presse-papiers par Nacre, ou par Windows. S'applique tout de suite.</summary>
    public void ConfigureTools(bool volume, bool brightness, bool capture, bool clipboard)
    {
        lock (_lock) (_logic.Volume, _logic.Brightness, _logic.Capture, _logic.Clipboard) = (volume, brightness, capture, clipboard);
    }

    /// <summary>Windows + E par Nacre, ou par Windows. S'applique tout de suite.</summary>
    public void ConfigureFiles(bool files) { lock (_lock) _logic.Files = files; }

    /// <summary>Le choix d'une fenêtre est fini sans le clavier (clic).</summary>
    public void StopChoosing()
    {
        lock (_lock) _logic.Stop();
    }

    public void Start()
    {
        if (_thread != null) return;
        _thread = new Thread(Loop) { IsBackground = true, Name = "Clavier", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    private void Loop()
    {
        _threadId = GetCurrentThreadId();
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero) { App.Log(new InvalidOperationException("Crochet clavier refusé : " + Marshal.GetLastWin32Error())); return; }
        while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0) DispatchMessage(ref m);
        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    private bool LeaveToWindows()
    {
        long since = Interlocked.Read(ref _waitingSince);
        if (since != 0 && Environment.TickCount64 - since > StuckMs) return true;
        // L'Alt+Tab ou la vue des tâches de Windows est déjà ouvert, ou une fenêtre administrateur est devant
        // (Windows cache ses touches à Nacre : on ne pourrait ni choisir ni annuler)
        var fg = GetForegroundWindow();
        if (IsWindowsSwitcher(fg) || IsElevated(fg)) return true;
        // Plein écran « exclusif » : rien ne peut s'afficher par-dessus le jeu, on choisirait à l'aveugle
        return FullScreen.Active && SHQueryUserNotificationState(out int state) == 0 && state == 3 /* QUNS_RUNNING_D3D_FULL_SCREEN */;
    }

    internal static bool IsWindowsSwitcher(IntPtr h)
    {
        var name = new System.Text.StringBuilder(64);
        GetClassName(h, name, name.Capacity);
        return name.ToString() is "XamlExplorerHostIslandWindow" or "MultitaskingViewFrame" or "TaskSwitcherWnd";
    }

    /// <summary>La fenêtre appartient à un programme lancé en administrateur (ou trop protégé pour qu'on le sache).</summary>
    internal static bool IsElevated(IntPtr h)
    {
        if (h == IntPtr.Zero || GetWindowThreadProcessId(h, out uint pid) == 0 || pid == (uint)Environment.ProcessId) return false;
        var process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (process == IntPtr.Zero) return true;
        try
        {
            if (!OpenProcessToken(process, 0x8 /* TOKEN_QUERY */, out var token)) return true;
            try { return GetTokenInformation(token, 20 /* TokenElevation */, out int elevated, 4, out _) && elevated != 0; }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(process); }
    }

    private IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            // Appelé à chaque touche de tout l'ordinateur : juste deux nombres lus, rien d'autre (KBDLLHOOKSTRUCT : vkCode, scanCode, flags)
            int vk = Marshal.ReadInt32(lParam), flags = Marshal.ReadInt32(lParam, 8);
            // Les touches simulées (par Nacre ou d'autres logiciels) ne comptent pas, sauf « Ordinateur » : Windows lui-même la
            // marque « simulée » quand elle vient d'une touche multimédia ou programmable du clavier
            if ((flags & LLKHF_INJECTED) == 0 || vk == KeyLogic.ComputerKey || AcceptInjected && vk != VK_MASK)
            {
                KeyDecision d;
                lock (_lock) d = _logic.Key(vk, (int)wParam is WM_KEYDOWN or WM_SYSKEYDOWN);
                TraceTool(vk, (int)wParam, d);
                if (d.Mask) TapMask();
                if (d.Command == KeyCommand.CloseKey) CloseKey?.Invoke(); // tout de suite : la fenêtre se ferme juste après
                else if (d.Command != KeyCommand.None) Send(d.Command);
                if (d.Swallow) return 1;
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    /// <summary>Copie de debug : <c>NACRE_TEST_OUTILS=fichier</c> note ce que deviennent les touches des outils (jamais rien de copié).</summary>
    [System.Diagnostics.Conditional("DEBUG")]
    private static void TraceTool(int vk, int msg, KeyDecision d)
    {
        if (Environment.GetEnvironmentVariable("NACRE_TEST_OUTILS") is not { Length: > 0 } file) return;
        if (vk is not (0x2C or 0x53 or 0x56 or 0x26 or 0x28 or 0xAD or 0xAE or 0xAF or 0x5B)) return;
        try { File.AppendAllText(file, $"{DateTime.Now:HH:mm:ss.fff} vk={vk:X2} msg={msg:X} fg={GetForegroundWindow()} -> {d}\n"); } catch { }
    }

    private void Send(KeyCommand command)
    {
        Interlocked.CompareExchange(ref _waitingSince, Environment.TickCount64, 0);
        _ui.BeginInvoke(DispatcherPriority.Send, () =>
        {
            Interlocked.Exchange(ref _waitingSince, 0);
            Command?.Invoke(command);
        });
    }

    /// <summary>
    /// Appuie sur la touche vide. Sert aussi juste avant de passer une fenêtre au premier plan : Windows ne l'accorde
    /// qu'au programme qui a envoyé la dernière touche.
    /// </summary>
    public static void TapMask()
    {
        keybd_event(VK_MASK, 0, 0, UIntPtr.Zero);
        keybd_event(VK_MASK, 0, 2, UIntPtr.Zero);
    }

    public void Dispose()
    {
        if (_thread == null) return;
        if (_threadId != 0) PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(500);
        _thread = null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y, priv; }

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int idHook, HookProc fn, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG m, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG m);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, System.Text.StringBuilder name, int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(IntPtr token, int cls, out int value, int size, out int needed);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
}
