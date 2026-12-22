using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using static Nacre.Native.NativeMethods;

namespace Nacre.Services;

/// <summary>
/// Option avancée « Reprendre les dossiers ouverts par les autres applis » (<c>files.takeover</c>) : quand une appli ouvre un
/// dossier, Windows crée une fenêtre de l'Explorateur. Nacre la rend invisible dès sa création, lui demande quel dossier elle
/// montre, l'ouvre dans sa propre fenêtre et ferme celle de Windows.
/// <para>Ce que Nacre ne sait pas montrer (Panneau de configuration, corbeille, archive zip…) redevient visible tout de suite :
/// aucune fenêtre ne reste cachée. Rien n'est changé dans le registre ; option coupée ou Nacre arrêté, tout redevient normal,
/// et après un plantage les fenêtres cachées sont rendues au lancement suivant (marque « explorer » de <c>a-remettre.json</c>).</para>
/// </summary>
internal static class ExplorerTakeover
{
    private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    private static volatile bool _on;
    private static Thread? _thread;
    private static uint _threadId;
    private static WinEventProc? _proc; // gardé en vie : Windows l'appelle
    /// <summary>Ce qui a été décidé pour chaque fenêtre de l'Explorateur : reprise par Nacre (vrai) ou laissée.</summary>
    private static readonly ConcurrentDictionary<IntPtr, bool> _claims = new();
    private static readonly ConcurrentDictionary<IntPtr, long> _hidden = new();
    private static long _letUntil;

    /// <summary>L'interrupteur des options avancées (coupé tout seul pendant un jeu).</summary>
    public static void Set(bool on)
    {
        if (on == _on) return;
        _on = on;
        if (on)
        {
            Recovery.Set("explorer", 1);
            _thread = new Thread(Loop) { IsBackground = true, Name = "Nacre : dossiers des autres applis" };
            _thread.SetApartmentState(ApartmentState.STA); // demandé par les fonctions de l'Explorateur
            _thread.Start();
            return;
        }
        if (_threadId != 0) PostThreadMessage(_threadId, 0x0012 /* WM_QUIT */, IntPtr.Zero, IntPtr.Zero);
        _thread = null;
        RevealAll();
        Recovery.Set("explorer", null);
    }

    /// <summary>La prochaine fenêtre de l'Explorateur est voulue (« Ouvrir dans l'Explorateur de Windows ») : on la laisse.</summary>
    public static void LetNext() => Volatile.Write(ref _letUntil, Environment.TickCount64 + 6000);

    /// <summary>
    /// Cette fenêtre sera-t-elle reprise par Nacre ? Les animations des fenêtres posent aussi la question
    /// (<see cref="WindowAnimations"/>) : elles ne doivent ni la montrer ni l'animer.
    /// </summary>
    /// <param name="shown">Elle se montre : la réponse est retenue jusqu'à ce qu'elle se cache ou se ferme.</param>
    public static bool Claim(IntPtr h, bool shown)
    {
        if (!_on) return false;
        if (_claims.TryGetValue(h, out bool known)) return known;
        var cls = new StringBuilder(32);
        if (GetClassName(h, cls, 32) == 0 || cls.ToString() != "CabinetWClass") return false;
        bool yes = Theme.Current.FileExplorer && Environment.TickCount64 >= Volatile.Read(ref _letUntil);
        if (!shown || !_claims.TryAdd(h, yes)) return _claims.TryGetValue(h, out known) ? known : yes;
        if (!yes) Volatile.Write(ref _letUntil, 0);
        return yes;
    }

    // ------------------------------------------------------------ le fil

    private static void Loop()
    {
        _threadId = GetCurrentThreadId();
        _proc = OnEvent;
        const uint skipOwn = 0x2;
        var hooks = new[]
        {
            SetWinEventHook(EVENT_FOREGROUND, EVENT_FOREGROUND, IntPtr.Zero, _proc, 0, 0, skipOwn),
            SetWinEventHook(EVENT_CREATE, EVENT_HIDE, IntPtr.Zero, _proc, 0, 0, skipOwn),
        };
        while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref m); DispatchMessage(ref m); }
        foreach (var k in hooks) UnhookWinEvent(k);
    }

    private const uint EVENT_FOREGROUND = 0x3, EVENT_CREATE = 0x8000, EVENT_DESTROY = 0x8001, EVENT_SHOW = 0x8002, EVENT_HIDE = 0x8003;

    private static readonly List<(IntPtr h, long since)> _todo = new();
    private static bool _working;

    /// <summary>
    /// L'Explorateur garde une fenêtre prête d'avance, invisible, et la montre quand on ouvre un dossier : pas de création à ce
    /// moment-là. Mais il lui donne la main une dizaine de millisecondes avant de la montrer : c'est là qu'on la cache.
    /// Elle n'est jamais cachée d'avance : si Nacre plantait, le prochain dossier s'ouvrirait dans une fenêtre invisible.
    /// </summary>
    private static void OnEvent(IntPtr hook, uint ev, IntPtr h, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != 0 || idChild != 0 || h == IntPtr.Zero) return;
        if (ev is EVENT_DESTROY or EVENT_HIDE)
        {
            _claims.TryRemove(h, out _);
            if (ev == EVENT_DESTROY && _hidden.TryRemove(h, out _)) WindowTracker.Ignore(h, false);
            return;
        }
        if (ev == EVENT_FOREGROUND && IsWindowVisible(h)) return; // une fenêtre déjà là
        if (!Claim(h, ev == EVENT_SHOW)) { if (ev == EVENT_SHOW) { _todo.RemoveAll(t => t.h == h); Reveal(h); } return; }
        Hide(h);
        int at = _todo.FindIndex(t => t.h == h);
        var item = (h, Environment.TickCount64);
        if (at >= 0) _todo[at] = item; else _todo.Add(item);
        if (_working) return; // déjà en train d'en suivre d'autres (l'attente laisse passer les évènements)
        _working = true;
        try { Follow(); }
        catch (Exception ex) { App.Log(ex); foreach (var (w, _) in _todo) Reveal(w); _todo.Clear(); }
        finally { _working = false; }
    }

    private const int MaxWaitMs = 4000, MaxUnseenMs = 1500;

    /// <summary>Demande à l'Explorateur, toutes les 15 ms, ce que montrent les fenêtres reprises.</summary>
    private static void Follow()
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        try
        {
            while (_todo.Count > 0)
            {
                foreach (var (h, since) in _todo.ToList())
                {
                    if (!IsWindow(h)) { _todo.RemoveAll(t => t.h == h); continue; }
                    if (!IsWindowVisible(h))
                    {
                        // Préparée d'avance par l'Explorateur, pas encore utilisée : on lui rend son état normal
                        if (Environment.TickCount64 - since > MaxUnseenMs || !_on) { _todo.RemoveAll(t => t.h == h); Reveal(h); }
                        continue;
                    }
                    Hide(h); // l'Explorateur refait parfois ses styles en se montrant
                    (bool ready, string? path) = ((bool, string?))Shown(shell, h);
                    if (!ready && Environment.TickCount64 - since < MaxWaitMs && _on) continue;
                    _todo.RemoveAll(t => t.h == h);
                    if (path == null || !_on) { Reveal(h); continue; }
                    Take(shell, h, path);
                }
                Wait(15);
            }
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }

    /// <summary>Le dossier montré : prêt ou non, et son chemin (« » : l'accueil ; null : quelque chose que Nacre ne sait pas montrer).</summary>
    private static (bool ready, string? path) Shown(dynamic shell, IntPtr h)
    {
        try
        {
            foreach (dynamic? w in shell.Windows()!)
            {
                if (w == null || (long)w.HWND != h.ToInt64()) continue;
                string? path = w.Document?.Folder?.Self?.Path as string;
                if (string.IsNullOrEmpty(path)) return (false, null);
                // Accueil et Ce PC
                if (path.StartsWith("::{F874310E-B6B7-47DC-BC84-B9E6B38F5903}", StringComparison.OrdinalIgnoreCase) || path.Equals("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", StringComparison.OrdinalIgnoreCase)) return (true, "");
                return (true, Path.IsPathFullyQualified(path) && Directory.Exists(path) ? path : null); // une archive zip est un fichier
            }
        }
        catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException) { } // pas encore prête
        return (false, null);
    }

    private static void Take(dynamic shell, IntPtr h, string path)
    {
        Application.Current?.Dispatcher.BeginInvoke(() => Files.Open(path));
        // « Afficher dans le dossier » : le fichier est choisi juste après l'ouverture
        long until = Environment.TickCount64 + 500;
        while (path.Length > 0 && IsWindow(h) && Environment.TickCount64 < until)
        {
            List<string> chosen = Selected(shell, h);
            if (chosen.Count > 0) { Application.Current?.Dispatcher.BeginInvoke(() => Files.Select(path, chosen)); break; }
            Wait(30);
        }
        if (!IsWindow(h)) return;
        Hide(h);
        PostMessage(h, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
        long gone = Environment.TickCount64 + 1000;
        while (IsWindow(h) && Environment.TickCount64 < gone) Wait(30);
        if (IsWindow(h)) Reveal(h); // elle ne veut pas partir : jamais laissée invisible
    }

    private static List<string> Selected(dynamic shell, IntPtr h)
    {
        var list = new List<string>();
        try
        {
            foreach (dynamic? w in shell.Windows()!)
                if (w != null && (long)w.HWND == h.ToInt64())
                    foreach (dynamic i in w.Document.SelectedItems()) if (i.Path is string p) list.Add(p);
        }
        catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException) { }
        return list;
    }

    /// <summary>Attend en laissant passer les évènements de Windows.</summary>
    private static void Wait(uint ms)
    {
        MsgWaitForMultipleObjectsEx(0, IntPtr.Zero, ms, 0x04FF, 0x4);
        while (PeekMessage(out var m, IntPtr.Zero, 0, 0, 1))
        {
            if (m.message == 0x0012) { PostThreadMessage(_threadId, 0x0012, IntPtr.Zero, IntPtr.Zero); _on = false; return; } // on s'arrête : la boucle rend tout
            TranslateMessage(ref m);
            DispatchMessage(ref m);
        }
    }

    // ------------------------------------------------------------ cacher, rendre

    private const long WS_EX_LAYERED = 0x80000;

    private static void Hide(IntPtr h)
    {
        if (_hidden.TryAdd(h, Environment.TickCount64)) WindowTracker.Ignore(h, true);
        long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
        if ((ex & WS_EX_LAYERED) != 0 && GetLayeredWindowAttributes(h, out _, out byte a, out uint f) && a == 0 && (f & 2) != 0) return;
        if ((ex & WS_EX_LAYERED) == 0) SetWindowLongPtr(h, GWL_EXSTYLE, new IntPtr(ex | WS_EX_LAYERED));
        SetLayeredWindowAttributes(h, 0, 0, 2 /* LWA_ALPHA */);
    }

    private static void Reveal(IntPtr h)
    {
        if (!_hidden.TryRemove(h, out _)) return;
        WindowTracker.Ignore(h, false);
        Show(h);
    }

    private static void Show(IntPtr h)
    {
        if (!IsWindow(h)) return;
        SetLayeredWindowAttributes(h, 0, 255, 2);
        SetWindowLongPtr(h, GWL_EXSTYLE, new IntPtr(GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64() & ~WS_EX_LAYERED));
        RedrawWindow(h, IntPtr.Zero, IntPtr.Zero, 0x1 | 0x4 | 0x80 | 0x400);
    }

    /// <summary>Tout ce qui est caché redevient visible (option coupée, erreur grave).</summary>
    public static void RevealAll() { foreach (var h in _hidden.Keys) Reveal(h); }

    /// <summary>Nacre s'est arrêté d'un coup : une fenêtre de l'Explorateur restée invisible est rendue.</summary>
    public static void RecoverAfterCrash()
    {
        if (Recovery.Get("explorer") == null) return;
        EnumWindows((h, _) =>
        {
            var cls = new StringBuilder(32);
            if (GetClassName(h, cls, 32) != 0 && cls.ToString() == "CabinetWClass" && (GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64() & WS_EX_LAYERED) != 0
                && GetLayeredWindowAttributes(h, out uint _, out byte a, out uint f) && a == 0 && (f & 2) != 0) Show(h);
            return true;
        }, IntPtr.Zero);
        Recovery.Set("explorer", null);
    }

    [StructLayout(LayoutKind.Sequential)] private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG m, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool PeekMessage(out MSG m, IntPtr hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG m);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern uint MsgWaitForMultipleObjectsEx(uint n, IntPtr handles, uint ms, uint mask, uint flags);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(IntPtr h, out uint key, out byte alpha, out uint flags);
    [DllImport("user32.dll")] private static extern bool RedrawWindow(IntPtr h, IntPtr rect, IntPtr region, uint flags);
}
