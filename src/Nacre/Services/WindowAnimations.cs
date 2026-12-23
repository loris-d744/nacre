using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;

namespace Nacre.Services;

/// <summary>
/// Les animations des fenêtres des autres applis : ouverture, fermeture, réduction vers le dock ou la barre, retour, et
/// rangement. Calculs dans <see cref="WindowFxMath"/>.
/// <para><b>Comment.</b> Nacre ne dessine jamais l'intérieur d'une appli : il montre une vignette de la fenêtre (dessinée par
/// Windows, comme celles de la barre des tâches) dans une fenêtre transparente que la souris traverse, et la déplace image par
/// image depuis un fil à part, calé sur l'écran (<c>DwmFlush</c>). Pendant une ouverture, un retour ou un rangement, la vraie
/// fenêtre est rendue invisible (« superposée » d'opacité nulle) : la vignette la montre quand même. Une fenêtre réduite garde
/// son image ; une fenêtre fermée non : on la photographie juste avant (bouton fermer, Alt+F4, fermeture par Nacre).</para>
/// <para><b>Windows.</b> Ses propres animations sont coupées fenêtre par fenêtre (<c>DWMWA_TRANSITIONS_FORCEDISABLED</c>),
/// seulement tant que celles de Nacre tournent : remises quand l'interrupteur est coupé, pendant un jeu ou une vidéo en plein
/// écran, quand Nacre se ferme, et au lancement suivant après un plantage (marque « winanim » de <c>a-remettre.json</c>).
/// Une fenêtre administrateur refuse : Windows l'anime lui-même.</para>
/// </summary>
internal static class WindowAnimations
{
    /// <summary>Les réglages, lus sur le fil des animations (copie faite sur le fil de l'interface).</summary>
    private sealed record Config(bool Running, WindowFx Open, int Steps, WindowFx Minimize, bool Place, bool FromIcon, bool Tilt,
        MotionCharacter Character, string Animations)
    {
        public bool Still => Animations == "none";
    }

    private static volatile Config _cfg = new(false, WindowFx.Zoom, 0, WindowFx.Fly, false, false, false, Motion.CharacterOf(null), "normal");

    /// <summary>Options avancées.</summary>
    public static bool Genie { get; private set; }
    public static bool FromIcon { get; private set; }
    public static bool TiltClose { get; private set; }

    /// <summary>La place de l'icône d'une fenêtre dans le dock ou la barre, en pixels (appelé sur le fil de l'interface).</summary>
    public static Func<IntPtr, Rect?>? IconOf;

    public static bool Running => _cfg.Running;

    // ------------------------------------------------------------ marche / arrêt (fil de l'interface)

    /// <summary>La fenêtre du dock ou de la barre : les animations passent juste dessous.</summary>
    public static volatile IntPtr Bar;

    public static void SetGenie(bool on) { Genie = on; Refresh(); }
    public static void SetFromIcon(bool on) { FromIcon = on; Refresh(); }
    public static void SetTilt(bool on) { TiltClose = on; Refresh(); }

    /// <summary>Relit les réglages ; à appeler quand l'ambiance, un interrupteur ou le plein écran changent.</summary>
    public static void Refresh()
    {
        if (_quitting) return; // Nacre se ferme : un dernier changement (plein écran, ambiance) ne doit rien relancer
        var t = Theme.Current;
        bool running = t.WindowAnimations && !FullScreen.Active;
        var c = new Config(running, WindowFxMath.OpenFx(t.WindowOpenStyle, t.Motion), WindowFxMath.StepsOf(t.WindowOpenStyle, t.Motion),
            WindowFxMath.MinimizeFx(t.WindowMinimizeStyle, Genie), t.WindowPlaceAnimation, FromIcon, TiltClose,
            Motion.CharacterOf(t.Motion), Theme.Animations);
        var old = _cfg;
        _cfg = c;
        if (running)
        {
            Recovery.Set("winanim", 1);
            if (_thread == null) EnsureThread(); // il coupe lui-même les animations de Windows en démarrant
            else if (!old.Running) Post(QuietAll);
        }
        else if (old.Running)
        {
            Send(StopAll);
            Recovery.Set("winanim", null);
        }
    }

    /// <summary>Nacre se ferme : animations arrêtées, fenêtres visibles, animations de Windows remises.</summary>
    private static volatile bool _quitting;

    public static void Stop()
    {
        _quitting = true;
        _cfg = _cfg with { Running = false };
        if (_thread != null)
        {
            Send(StopAll);
            PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            _thread.Join(800);
            _thread = null;
            _threadId = 0;
        }
        RevealAll();
        Recovery.Set("winanim", null);
    }

    /// <summary>Plantage : sur n'importe quel fil, sans rien attendre. Les fenêtres cachées réapparaissent.</summary>
    public static void Emergency()
    {
        RevealAll();
        IntPtr[] quiet;
        lock (_quiet) quiet = _quiet.ToArray();
        foreach (var h in quiet) SetTransitions(h, true);
    }

    /// <summary>Nacre s'est arrêté sans tout remettre : animations de Windows rendues, fenêtres invisibles rendues visibles.</summary>
    public static void RecoverAfterCrash()
    {
        if (Recovery.Get("winanim") == null) return;
        EnumWindows((h, l) =>
        {
            if (!IsWindowVisible(h) || GetWindowThreadProcessId(h, out uint pid) == 0 || pid == (uint)Environment.ProcessId) return true;
            SetTransitions(h, true);
            if ((GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64() & WS_EX_LAYERED) != 0 && GetLayeredWindowAttributes(h, out uint _, out byte a, out uint f)
                && (f & LWA_ALPHA) != 0 && a == 0)
                SetLayeredWindowAttributes(h, 0, 255, LWA_ALPHA); // laissée invisible au milieu d'une animation
            return true;
        }, IntPtr.Zero);
        Recovery.Set("winanim", null);
    }

    // ------------------------------------------------------------ ce que le reste de Nacre signale (n'importe quel fil)

    /// <summary>Une fenêtre va se fermer (bouton fermer, Alt+F4, Nacre) : on la photographie pour l'animer après.</summary>
    public static void Closing(IntPtr h)
    {
        var c = _cfg;
        if (!c.Running || c.Still || h == IntPtr.Zero || _threadId == 0 || IsIconic(h) || !IsWindowVisible(h)) return;
        if (GetWindowThreadProcessId(h, out uint pid) == 0 || pid == (uint)Environment.ProcessId && !WindowTracker.IsOwn(h)) return;
        long now = Environment.TickCount64;
        if (_lastShot.h == h && now - _lastShot.at < 800) return; // Alt + F4 gardé enfoncé
        _lastShot = (h, now);
        var shot = Photo.Take(h);
        if (shot != null) Post(() => KeepPhoto(h, shot));
    }

    /// <summary>
    /// Nacre va rouvrir une fenêtre réduite (dock, barre, Alt+Tab…) : elle est cachée avant, pour sortir de son icône sans
    /// apparaître d'abord une image à sa place.
    /// </summary>
    public static void Restoring(IntPtr h)
    {
        var c = _cfg;
        if (!c.Running || c.Still || _threadId == 0 || !IsIconic(h)) return;
        lock (_quiet) if (!_quiet.Contains(h)) return;
        if (Hidden.Make(h) is Hidden x)
        {
            _waiting[h] = (x, Environment.TickCount64);
            Post(WakeSweep); // rendue visible au plus tard dans une seconde et demie si Windows ne la rouvre pas
        }
    }

    /// <summary>Une appli vient d'être lancée depuis son icône (option « Jaillir de l'icône »).</summary>
    public static void Launched(Rect icon) => _launch = (Environment.TickCount64, icon);

    /// <summary>
    /// Range une fenêtre en la faisant glisser jusqu'à sa nouvelle place. <paramref name="change"/> déplace vraiment la fenêtre
    /// (appelé une seule fois, sur le fil des animations) ; sans animation, il est appelé tout de suite.
    /// </summary>
    public static bool Move(IntPtr h, Func<bool> change)
    {
        var c = _cfg;
        if (!c.Running || c.Still || !c.Place || _threadId == 0 || IsIconic(h) || !GetWindowRect(h, out var r)) return change();
        bool ok = false;
        return Send(() => ok = MoveNow(h, r.ToRect(), change)) ? ok : change();
    }

    // ------------------------------------------------------------ le fil des animations

    private static Thread? _thread;
    private static uint _threadId;
    private static IntPtr _msgWindow;
    private static readonly ConcurrentQueue<Job> _jobs = new();
    private static readonly List<IntPtr> _hooks = new();
    private static WinEventProc? _proc; // gardé en vie : Windows l'appelle
    private static WndProc? _wndProc;
    private static IntPtr _locationHook;
    private static uint _locationPid;

    /// <summary>Fenêtres dont Nacre a coupé les animations de Windows (verrou : lues aussi en cas de plantage).</summary>
    private static readonly HashSet<IntPtr> _quiet = new();
    /// <summary>Fenêtres qui refusent (administrateur) : Windows les anime.</summary>
    private static readonly HashSet<IntPtr> _refused = new();
    /// <summary>Fenêtres rendues invisibles, à rendre à tout prix.</summary>
    private static readonly ConcurrentDictionary<IntPtr, Hidden> _hidden = new();
    /// <summary>Cachées par <see cref="Restoring"/>, en attendant que Windows les rouvre.</summary>
    private static readonly ConcurrentDictionary<IntPtr, (Hidden x, long since)> _waiting = new();
    private static readonly Dictionary<IntPtr, Photo> _photos = new();
    private static readonly List<Anim> _anims = new();
    private static (long since, Rect icon)? _launch;
    private static (IntPtr h, long at) _lastShot;
    /// <summary>Fenêtres voilées par Windows à leur apparition (ouverture) ou à leur retour : animées quand elles sont dévoilées.</summary>
    private static readonly Dictionary<IntPtr, (bool restore, long since)> _veiled = new();
    /// <summary>La fenêtre au premier plan : sa place et si elle est agrandie (pour animer le bouton Agrandir).</summary>
    private static IntPtr _front;
    private static Rect _frontRect;
    private static bool _frontZoomed, _sizing;

    private static void EnsureThread()
    {
        if (_thread != null) return;
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Loop(ready)) { IsBackground = true, Name = "Nacre : animations des fenêtres", Priority = ThreadPriority.Highest };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait(2000);
    }

    private static void Loop(ManualResetEventSlim ready)
    {
        _threadId = GetCurrentThreadId();
        try
        {
            RegisterClasses();
            _msgWindow = CreateWindowEx(0, MsgClass, "", 0, 0, 0, 0, 0, new IntPtr(-3) /* HWND_MESSAGE */, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
            SetTimer(_msgWindow, 1, 1000, IntPtr.Zero); // ménage : photos et fenêtres cachées oubliées
            _proc = OnEvent;
            foreach (var (min, max) in new (uint, uint)[]
            {
                (EVENT_OBJECT_CREATE, EVENT_OBJECT_HIDE), (EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND),
                (EVENT_SYSTEM_CAPTURESTART, EVENT_SYSTEM_CAPTURESTART), (EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND),
                (EVENT_SYSTEM_MOVESIZESTART, EVENT_SYSTEM_MOVESIZEEND), (EVENT_OBJECT_UNCLOAKED, EVENT_OBJECT_UNCLOAKED),
            })
                _hooks.Add(SetWinEventHook(min, max, IntPtr.Zero, _proc, 0, 0, 0)); // Nacre compris (fenêtres de fichiers) : le reste est écarté dans OnEvent
            if (_cfg.Running) QuietAll();
            Front(GetForegroundWindow());
        }
        catch (Exception ex) { App.Log(ex); }
        finally { ready.Set(); }

        var clock = Stopwatch.StartNew();
        while (true)
        {
            if (_anims.Count > 0)
            {
                double before = clock.Elapsed.TotalMilliseconds;
                if (DwmFlush() != 0 || clock.Elapsed.TotalMilliseconds - before < 0.5) Thread.Sleep(2); // DWM n'a rien à dessiner : ne pas tourner à vide
                try { Tick(); } catch (Exception ex) { App.Log(ex); foreach (var a in _anims.ToList()) End(a, now: true); }
            }
            while (PeekMessage(out var m, IntPtr.Zero, 0, 0, PM_REMOVE))
            {
                if (m.message == WM_QUIT) { Cleanup(); return; }
                TranslateMessage(ref m);
                DispatchMessage(ref m);
            }
            if (_anims.Count == 0) WaitMessage();
        }
    }

    private static void Cleanup()
    {
        foreach (var h in _hooks) UnhookWinEvent(h);
        _hooks.Clear();
        if (_locationHook != IntPtr.Zero) UnhookWinEvent(_locationHook);
        _locationHook = IntPtr.Zero;
        if (_msgWindow != IntPtr.Zero) DestroyWindow(_msgWindow);
        _msgWindow = IntPtr.Zero;
    }

    // ------------------------------------------------------------ travail venu d'un autre fil

    private sealed class Job(Action run)
    {
        public readonly Action Run = run;
        public int State; // 0 = en attente, 1 = pris, 2 = abandonné
        public readonly ManualResetEventSlim Done = new();
    }

    private static void Post(Action a)
    {
        if (_threadId == 0) return;
        _jobs.Enqueue(new Job(a));
        PostMessage(_msgWindow, WM_APP, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Fait le travail sur le fil des animations et l'attend (au plus un quart de seconde). Faux s'il n'a pas été fait.</summary>
    private static bool Send(Action a)
    {
        if (_threadId == 0) return false;
        if (GetCurrentThreadId() == _threadId) { a(); return true; }
        var job = new Job(a);
        _jobs.Enqueue(job);
        PostMessage(_msgWindow, WM_APP, IntPtr.Zero, IntPtr.Zero);
        if (job.Done.Wait(250)) return true;
        if (Interlocked.CompareExchange(ref job.State, 2, 0) == 0) return false; // pas encore pris : il ne sera jamais fait
        return job.Done.Wait(1000);
    }

    private static void RunJobs()
    {
        while (_jobs.TryDequeue(out var job))
        {
            if (Interlocked.CompareExchange(ref job.State, 1, 0) != 0) continue;
            try { job.Run(); }
            catch (Exception ex) { App.Log(ex); }
            finally { job.Done.Set(); }
        }
    }

    private static IntPtr MsgProc(IntPtr h, uint msg, IntPtr w, IntPtr l)
    {
        if (msg == WM_APP) { RunJobs(); return IntPtr.Zero; }
        if (msg == WM_TIMER) { try { Sweep(); } catch (Exception ex) { App.Log(ex); } return IntPtr.Zero; }
        return DefWindowProc(h, msg, w, l);
    }

    /// <summary>Toutes les secondes : photos jamais servies (fenêtre restée ouverte) et fenêtres cachées que Windows n'a pas rouvertes.</summary>
    private static void Sweep()
    {
        long now = Environment.TickCount64;
        foreach (var (h, p) in _photos.Where(p => now - p.Value.Since > 4000).ToList()) { p.Dispose(); _photos.Remove(h); }
        foreach (var (h, w) in _waiting.Where(w => now - w.Value.since > 1500).ToList())
            if (_waiting.TryRemove(h, out var x)) x.x.Reveal();
        foreach (var h in _veiled.Where(v => now - v.Value.since > 5000).Select(v => v.Key).ToList()) _veiled.Remove(h);
        if (_anims.Count == 0 && _photos.Count == 0 && _waiting.IsEmpty && _veiled.Count == 0) KillTimer(_msgWindow, 1);
    }

    private static void WakeSweep() => SetTimer(_msgWindow, 1, 1000, IntPtr.Zero);

    // ------------------------------------------------------------ évènements de Windows (fil des animations)

    private static void OnEvent(IntPtr hook, uint ev, IntPtr h, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != 0 || idChild != 0 || h == IntPtr.Zero) return; // OBJID_WINDOW seulement
        // Les fenêtres de Nacre ne s'animent pas ici, sauf celles de l'explorateur de fichiers
        if (GetWindowThreadProcessId(h, out uint pid) != 0 && pid == (uint)Environment.ProcessId && !WindowTracker.IsOwn(h)) return;
        if (ev is not (EVENT_OBJECT_DESTROY or EVENT_OBJECT_HIDE) && WindowTracker.IsSecret(h)) return;
        try
        {
            switch (ev)
            {
                case EVENT_OBJECT_CREATE: Created(h); break;
                case EVENT_OBJECT_SHOW: if (!WindowTracker.IsOwn(h) && !ExplorerTakeover.Claim(h, shown: true)) Opened(h); break;
                case EVENT_OBJECT_HIDE or EVENT_OBJECT_DESTROY: Closed(h, ev == EVENT_OBJECT_DESTROY); break;
                case EVENT_SYSTEM_MINIMIZESTART: Minimized(h); break;
                case EVENT_SYSTEM_MINIMIZEEND: Restored(h); break;
                case EVENT_SYSTEM_CAPTURESTART: Captured(h); break;
                case EVENT_SYSTEM_FOREGROUND: Front(h); break;
                case EVENT_SYSTEM_MOVESIZESTART: _sizing = true; break;
                case EVENT_SYSTEM_MOVESIZEEND: _sizing = false; Remember(h); break;
                case EVENT_OBJECT_LOCATIONCHANGE: Located(h); break;
                case EVENT_OBJECT_UNCLOAKED: Uncloaked(h); break;
            }
        }
        catch (Exception ex) { App.Log(ex); }
    }

    /// <summary>Une fenêtre vient d'être créée : on coupe l'animation d'ouverture de Windows avant qu'elle se montre, sinon les deux se superposent.</summary>
    private static void Created(IntPtr h)
    {
        var c = _cfg;
        if (ExplorerTakeover.Claim(h, shown: false)) return; // reprise par l'explorateur de Nacre : elle ne doit jamais se montrer
        if (WindowTracker.IsOwn(h)) return; // voir Born
        if (!c.Running || c.Still || !AppLike(h) || !Quiet(h)) return;
        // cachée dès maintenant : le temps que l'évènement « montrée » nous arrive, elle aurait déjà paru une image en entier
        if (Hidden.Make(h) is { } x) { _waiting[h] = (x, Environment.TickCount64); WakeSweep(); }
    }

    /// <summary>Une fenêtre de fichiers de Nacre va se montrer : voilée jusqu'à ce qu'elle soit dessinée (<see cref="Drawn"/>).</summary>
    public static void Born(IntPtr h)
    {
        var c = _cfg;
        if (!c.Running) { int still = Theme.NoAnimation ? 1 : 0; DwmSetWindowAttribute(h, 3 /* TRANSITIONS_FORCEDISABLED */, ref still, 4); return; }
        if (!Quiet(h) || c.Still || _threadId == 0 || Hidden.Make(h) is not { } x) return;
        _waiting[h] = (x, Environment.TickCount64);
        Post(WakeSweep);
    }

    /// <summary>Son premier dessin est fait : elle s'ouvre.</summary>
    public static void Drawn(IntPtr h) => Post(() => { if (_waiting.ContainsKey(h)) Opened(h); });

    private static bool Animating(IntPtr h) => _anims.Any(a => a.Window == h && !a.Ending);

    /// <summary>Une fenêtre apparaît : elle s'ouvre (ou sort de l'icône qui l'a lancée).</summary>
    private static void Opened(IntPtr h)
    {
        var c = _cfg;
        _waiting.TryRemove(h, out var born); // cachée dès sa création (voir Created)
        if (!c.Running || !WindowSnap.IsAppWindow(h) || !Quiet(h) || c.Still || Animating(h)) { born.x?.Reveal(); return; }
        if (IsCloaked(h)) { born.x?.Reveal(); _veiled[h] = (false, Environment.TickCount64); WakeSweep(); return; } // appli du Store : Windows la dévoile quand elle est prête
        if (!GetWindowRect(h, out var r)) { born.x?.Reveal(); return; }
        var fx = c.Open;
        var step = fx == WindowFx.Pop ? Motion.Pop : Motion.WindowOpen;
        var other = Rect.Empty;
        if (c.FromIcon && _launch is var (since, icon) && Environment.TickCount64 - since < 6000)
        {
            _launch = null;
            (fx, step, other) = (WindowFx.Fly, Motion.WindowRestore, icon);
        }
        var x = born.x ?? Hidden.Make(h);
        if (x == null) return; // fenêtre qui se dessine elle-même en transparence : on la laisse
        Begin(new Anim(h, h, fx, appear: true, step, fx == WindowFx.Fly ? 0 : c.Steps, r.ToRect(), other) { Hidden = x, Track = true });
        Trace($"ouverture {fx} {Describe(h)}");
    }

    /// <summary>Une fenêtre disparaît : si on l'a photographiée juste avant, sa photo s'en va à sa place.</summary>
    private static void Closed(IntPtr h, bool destroyed)
    {
        foreach (var a in _anims.Where(a => a.Window == h && a.Source == h).ToList()) End(a, now: true); // sa vignette s'éteint avec elle
        if (_waiting.TryRemove(h, out var w)) w.x.Reveal();
        _veiled.Remove(h);
        if (destroyed)
        {
            lock (_quiet) { _quiet.Remove(h); _refused.Remove(h); }
            if (h == _front) _front = IntPtr.Zero;
        }
        if (!_photos.Remove(h, out var photo)) return;
        var c = _cfg;
        if (!c.Running || c.Still || photo.Window == IntPtr.Zero) { photo.Dispose(); return; }
        var fx = c.Tilt ? WindowFx.Tilt : c.Open;
        var step = c.Tilt ? Motion.WindowTilt : Motion.WindowClose;
        Begin(new Anim(h, photo.Window, fx, appear: false, step, c.Tilt ? 0 : c.Steps, photo.Rect, Rect.Empty) { Photo = photo });
        Trace($"fermeture {fx} {Describe(h)}");
    }

    /// <summary>Une fenêtre se réduit : sa vignette (Windows garde l'image des fenêtres réduites) vole jusqu'à son icône.</summary>
    private static void Minimized(IntPtr h)
    {
        var c = _cfg;
        foreach (var a in _anims.Where(a => a.Window == h).ToList()) End(a, now: true);
        bool quiet;
        lock (_quiet) quiet = _quiet.Contains(h);
        if (!c.Running || c.Still || !quiet) return;
        var from = NormalPlace(h);
        if (from.IsEmpty) return;
        var icon = Icon(h, from);
        var step = c.Minimize == WindowFx.Genie ? Motion.WindowGenie : Motion.WindowMinimize;
        Begin(new Anim(h, h, c.Minimize, appear: false, step, 0, from, icon) { Sized = true });
        Trace($"réduction {c.Minimize} {Describe(h)}");
    }

    /// <summary>Une fenêtre réduite revient : elle ressort de son icône.</summary>
    private static void Restored(IntPtr h)
    {
        var c = _cfg;
        _waiting.TryRemove(h, out var waiting);
        bool quiet;
        lock (_quiet) quiet = _quiet.Contains(h);
        if (c.Running && !c.Still && quiet && IsCloaked(h))
        {
            _veiled[h] = (true, Environment.TickCount64); // appli du Store : elle revient quand Windows la dévoile
            if (waiting.x != null) _waiting[h] = (waiting.x, Environment.TickCount64); // cachée jusque-là (1,5 s au plus)
            WakeSweep();
            return;
        }
        if (!c.Running || c.Still || !quiet || !GetWindowRect(h, out var r) || IsCloaked(h))
        {
            waiting.x?.Reveal();
            return;
        }
        var x = waiting.x ?? Hidden.Make(h);
        if (x == null) return;
        var fx = c.Minimize;
        var icon = Icon(h, r.ToRect());
        Begin(new Anim(h, h, fx, appear: true, fx == WindowFx.Genie ? Motion.WindowGenie : Motion.WindowRestore, 0, r.ToRect(), icon) { Hidden = x, Track = true });
        Remember(h);
        Trace($"retour {fx} {Describe(h)} cachée avant={waiting.x != null}");
    }

    /// <summary>
    /// Une fenêtre apparue ou rouverte pendant que Windows la voilait (applis du Store, le temps qu'elles se dessinent) :
    /// l'animation part quand elle est dévoilée. Un changement de bureau dévoile aussi des fenêtres : celles-là ne sont pas attendues.
    /// </summary>
    private static void Uncloaked(IntPtr h)
    {
        if (!_veiled.Remove(h, out var v) || Environment.TickCount64 - v.since > 5000) return;
        if (v.restore) Restored(h); else Opened(h);
    }

    /// <summary>Clic enfoncé sur le bouton fermer d'une fenêtre : la photo est prise avant qu'elle ne se ferme (au relâchement).</summary>
    private static void Captured(IntPtr h)
    {
        var c = _cfg;
        if (!c.Running || c.Still) return;
        var root = GetAncestor(h, 2 /* GA_ROOT */);
        if (!WindowSnap.IsAppWindow(root) || !GetCursorPos(out var p)) return;
        var lp = new IntPtr((p.Y & 0xFFFF) << 16 | (p.X & 0xFFFF));
        if (SendMessageTimeout(root, 0x84 /* WM_NCHITTEST */, IntPtr.Zero, lp, 2 /* SMTO_ABORTIFHUNG */, 50, out var hit) == IntPtr.Zero) return;
        if (hit.ToInt64() != 20 /* HTCLOSE */) return;
        var shot = Photo.Take(root);
        if (shot != null) KeepPhoto(root, shot);
    }

    private static void KeepPhoto(IntPtr h, Photo shot)
    {
        if (!_cfg.Running || !IsWindow(h)) { shot.Dispose(); return; }
        if (_photos.Remove(h, out var old)) old.Dispose();
        shot.Show();
        _photos[h] = shot;
        WakeSweep();
    }

    // ------------------------------------------------------------ agrandir avec le bouton de la fenêtre

    /// <summary>
    /// Nouvelle fenêtre au premier plan : Nacre suit ses changements de place (évènement limité à son programme, pour ne pas
    /// recevoir ceux de tout l'ordinateur) et anime « Agrandir » et « Niveau inférieur ».
    /// </summary>
    private static void Front(IntPtr h)
    {
        _front = IntPtr.Zero;
        if (!_cfg.Running || !_cfg.Place || !WindowSnap.IsAppWindow(h) || GetWindowThreadProcessId(h, out uint pid) == 0) { Unfollow(); return; }
        _front = h;
        Remember(h);
        Trace($"premier plan {Describe(h)} agrandie={_frontZoomed}");
        if (pid == _locationPid && _locationHook != IntPtr.Zero) return;
        Unfollow();
        _locationHook = SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, _proc!, pid, 0, 0);
        _locationPid = pid;
    }

    private static void Unfollow()
    {
        if (_locationHook != IntPtr.Zero) UnhookWinEvent(_locationHook);
        _locationHook = IntPtr.Zero;
        _locationPid = 0;
    }

    private static void Remember(IntPtr h)
    {
        if (h != _front || IsIconic(h) || !GetWindowRect(h, out var r)) return;
        _frontRect = r.ToRect();
        _frontZoomed = IsZoomed(h);
    }

    private static void Located(IntPtr h)
    {
        if (h != _front || IsIconic(h)) return;
        bool zoomed = IsZoomed(h);
        var before = _frontRect;
        if (zoomed == _frontZoomed || _sizing || Animating(h)) { Remember(h); return; }
        Remember(h);
        var c = _cfg;
        if (!c.Running || c.Still || !c.Place || before.IsEmpty) return;
        lock (_quiet) if (!_quiet.Contains(h)) return;
        // Déjà à sa nouvelle place : on la cache tout de suite, et sa vignette part de l'ancienne
        var x = Hidden.Make(h);
        if (x == null) return;
        Begin(new Anim(h, h, WindowFx.Move, appear: true, Motion.WindowPlace, 0, _frontRect, before) { Hidden = x, Track = true, Sized = true });
        Trace($"agrandir={zoomed} {Describe(h)}");
    }

    // ------------------------------------------------------------ rangement par Nacre

    private static bool MoveNow(IntPtr h, Rect before, Func<bool> change)
    {
        if (!Quiet(h) || IsCloaked(h)) return change();
        foreach (var old in _anims.Where(a => a.Window == h).ToList()) End(old, now: true);
        // La vignette se pose d'abord sur la fenêtre, puis la fenêtre est cachée et déplacée dessous : rien ne clignote
        var a = new Anim(h, h, WindowFx.Move, appear: true, Motion.WindowPlace, 0, before, before) { Track = true, Sized = true };
        if (!Prepare(a)) return change();
        DwmFlush();
        a.Hidden = Hidden.Make(h);
        if (a.Hidden == null) { a.Dispose(); return change(); }
        bool ok;
        try { ok = change(); }
        catch { a.Hidden.Reveal(); a.Dispose(); throw; }
        if (!ok) { a.Hidden.Reveal(); a.Dispose(); return false; }
        a.Win = GetWindowRect(h, out var r) ? r.ToRect() : before;
        a.Start = Display();
        a.Bytes = GC.GetAllocatedBytesForCurrentThread();
        _anims.Add(a);
        Remember(h);
        Trace($"rangement {Describe(h)}");
        return true;
    }

    // ------------------------------------------------------------ animations de Windows, fenêtre par fenêtre

    /// <summary>Coupe les animations de Windows pour cette fenêtre. Faux si elle refuse (administrateur).</summary>
    private static bool Quiet(IntPtr h)
    {
        lock (_quiet)
        {
            if (_quiet.Contains(h)) return true;
            if (_refused.Contains(h)) return false;
            if (SetTransitions(h, false)) { _quiet.Add(h); return true; }
            _refused.Add(h);
            return false;
        }
    }

    private static void QuietAll()
    {
        EnumWindows((h, _) => { if (WindowSnap.IsAppWindow(h) || IsIconic(h) && IsWindowVisible(h) && AppLike(h)) Quiet(h); return true; }, IntPtr.Zero);
        Front(GetForegroundWindow());
    }

    /// <summary>Tout arrêter : animations finies, fenêtres visibles, animations de Windows rendues.</summary>
    private static void StopAll()
    {
        foreach (var a in _anims.ToList()) End(a, now: true);
        foreach (var p in _photos.Values) p.Dispose();
        _photos.Clear();
        Unfollow();
        _front = IntPtr.Zero;
        IntPtr[] quiet;
        lock (_quiet) { quiet = _quiet.ToArray(); _quiet.Clear(); _refused.Clear(); }
        foreach (var h in quiet) SetTransitions(h, true);
        RevealAll();
    }

    private static void RevealAll()
    {
        foreach (var (h, w) in _waiting.ToArray()) if (_waiting.TryRemove(h, out _)) w.x.Reveal();
        foreach (var x in _hidden.Values.ToArray()) x.Reveal();
    }

    private static bool SetTransitions(IntPtr h, bool windows)
    {
        int off = windows ? 0 : 1;
        return DwmSetWindowAttribute(h, 3 /* DWMWA_TRANSITIONS_FORCEDISABLED */, ref off, 4) == 0;
    }

    /// <summary>Une fenêtre réduite (donc pas « appli » au sens de <see cref="WindowSnap.IsAppWindow"/>) qui en a l'air.</summary>
    private static bool AppLike(IntPtr h)
    {
        if (GetWindowThreadProcessId(h, out uint pid) == 0 || pid == (uint)Environment.ProcessId && !WindowTracker.IsOwn(h)) return false;
        long style = GetWindowLongPtr(h, GWL_STYLE).ToInt64(), ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
        return (style & WS_CAPTION) == WS_CAPTION && (style & WS_CHILD) == 0 && ((ex & WS_EX_TOOLWINDOW) == 0 || (ex & WS_EX_APPWINDOW) != 0);
    }

    private static bool IsCloaked(IntPtr h) => DwmGetWindowAttribute(h, 14 /* DWMWA_CLOAKED */, out int c, 4) == 0 && (WindowTracker.IsOwn(h) ? c & ~1 : c) != 0; // 1 : voilée par nous (voir Hidden)

    // ------------------------------------------------------------ où va la fenêtre

    /// <summary>La place d'une fenêtre réduite avant sa réduction (agrandie : tout l'écran).</summary>
    private static Rect NormalPlace(IntPtr h)
    {
        var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(h, ref wp)) return Rect.Empty;
        var monitor = MonitorFromRect(ref wp.rcNormalPosition, 2);
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref mi)) return Rect.Empty;
        if ((wp.flags & 2 /* WPF_RESTORETOMAXIMIZED */) != 0) return mi.rcWork.ToRect();
        var r = wp.rcNormalPosition.ToRect(); // en coordonnées de la zone de travail (sauf fenêtres outils)
        if ((GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64() & WS_EX_TOOLWINDOW) == 0) r.Offset(mi.rcWork.Left - mi.rcMonitor.Left, mi.rcWork.Top - mi.rcMonitor.Top);
        return r;
    }

    /// <summary>L'icône de la fenêtre dans le dock ou la barre ; sinon, le bas de l'écran au milieu.</summary>
    private static Rect Icon(IntPtr h, Rect win)
    {
        Rect? icon = null;
        try
        {
            var ask = IconOf;
            var d = Application.Current?.Dispatcher;
            if (ask != null && d != null) icon = d.Invoke(() => ask(h), System.Windows.Threading.DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromMilliseconds(80));
        }
        catch { } // fil de l'interface occupé : on vise le bas de l'écran
        var center = new RECT { Left = (int)win.X, Top = (int)win.Y, Right = (int)win.Right, Bottom = (int)win.Bottom };
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(MonitorFromRect(ref center, 2), ref mi);
        var screen = mi.rcMonitor.ToRect();
        if (icon is not Rect r || r.IsEmpty || r.Width < 1) return new Rect(screen.X + screen.Width / 2 - 24, screen.Bottom - 56, 48, 48);
        // Dock caché (masquage automatique) : l'icône est hors de l'écran, on vise le bord d'où il sort
        double y = Math.Clamp(r.Y, screen.Top, screen.Bottom - r.Height), x = Math.Clamp(r.X, screen.Left, screen.Right - r.Width);
        return new Rect(x, y, r.Width, r.Height);
    }

    // ------------------------------------------------------------ les animations elles-mêmes

    private sealed class Anim
    {
        public readonly IntPtr Window, Source;
        public readonly WindowFx Fx;
        public readonly bool Appear;
        public readonly MotionStep Step;
        public readonly int Steps;
        public Rect Win, Other;
        public Size Size;
        /// <summary>La vraie fenêtre peut encore bouger (ouverture, retour, rangement) : sa place est relue à chaque image.</summary>
        public bool Track;
        /// <summary>La taille de l'image peut changer : relue à chaque image.</summary>
        public bool Sized;
        public Hidden? Hidden;
        public Photo? Photo;
        public IntPtr Host;
        public IntPtr[] Thumbs = Array.Empty<IntPtr>();
        public FxPiece[] Pieces = Array.Empty<FxPiece>();
        public (int l, int t, int r, int b, int sl, int st, int sr, int sb, byte a)[] Last = Array.Empty<(int, int, int, int, int, int, int, int, byte)>();
        public Point Origin;
        public long Start, Bytes;
        public double Ms;
        public MotionCharacter? Character; // réglé une fois au départ : rien de recréé à chaque image
        public string Animations = "";
        public bool Ending;
        public int Linger;
        // Mesure de la fluidité (copie de debug)
        public int Frames;
        public double MaxGap, LastFrame, DrawTotal, DrawMax;

        public Anim(IntPtr window, IntPtr source, WindowFx fx, bool appear, MotionStep step, int steps, Rect win, Rect other)
        {
            Window = window; Source = source; Fx = fx; Appear = appear; Step = step; Steps = steps; Win = win; Other = other;
        }

        public void Dispose()
        {
            foreach (var t in Thumbs) if (t != IntPtr.Zero) DwmUnregisterThumbnail(t);
            Thumbs = Array.Empty<IntPtr>();
            if (Host != IntPtr.Zero) DestroyWindow(Host);
            Host = IntPtr.Zero;
            Photo?.Dispose();
            Photo = null;
        }
    }

    private static void Begin(Anim a)
    {
        if (!Prepare(a)) { a.Hidden?.Reveal(); a.Dispose(); return; }
        a.Start = Display();
        a.Bytes = GC.GetAllocatedBytesForCurrentThread();
        _anims.Add(a);
        WakeSweep();
    }

    /// <summary>La fenêtre transparente et ses vignettes, posées à la première image.</summary>
    private static bool Prepare(Anim a)
    {
        var c = _cfg;
        a.Character = a.Steps > 0 ? c.Character with { Steps = a.Steps } : c.Character;
        a.Animations = c.Animations;
        a.Ms = Motion.Milliseconds(a.Step.Ms, a.Character, c.Animations);
        int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77), vw = GetSystemMetrics(78), vh = GetSystemMetrics(79);
        a.Origin = new Point(vx, vy);
        a.Host = CreateWindowEx(HostEx, HostClass, "", WS_POPUP, vx, vy, vw, vh, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
        if (a.Host == IntPtr.Zero) return false;
        SetLayeredWindowAttributes(a.Host, 0, 255, LWA_ALPHA); // fenêtre « superposée » transparente : la souris la traverse
        int on = 1, none = unchecked((int)0xFFFFFFFE);
        DwmSetWindowAttribute(a.Host, 3, ref on, 4);
        DwmSetWindowAttribute(a.Host, 34 /* DWMWA_BORDER_COLOR : aucun */, ref none, 4);
        int n = WindowFxMath.PiecesOf(a.Fx);
        a.Thumbs = new IntPtr[n];
        a.Pieces = new FxPiece[n];
        a.Last = new (int, int, int, int, int, int, int, int, byte)[n];
        for (int i = 0; i < n; i++)
            if (DwmRegisterThumbnail(a.Host, a.Source, out a.Thumbs[i]) != 0) return false;
        a.Size = SourceSize(a);
        if (a.Size.Width < 2) return false;
        Draw(a, a.Appear ? 0 : 1);
        ShowWindow(a.Host, 4 /* SW_SHOWNOACTIVATE */);
        // Juste sous le dock ou la barre : une fenêtre qui part dans son icône passe derrière, au lieu de la recouvrir
        var bar = Bar;
        SetWindowPos(a.Host, bar != IntPtr.Zero && IsWindowVisible(bar) ? Beneath(bar) : new IntPtr(-1), 0, 0, 0, 0, 0x13 /* NOSIZE | NOMOVE | NOACTIVATE */);
        TraceOrder(a.Host, bar, "début");
        return true;
    }

    /// <summary>Sous la barre et aussi sous son verre flouté (fenêtres « NacreBlurBehind » posées juste dessous) : sinon la fenêtre passe sur le fond de la barre.</summary>
    private static IntPtr Beneath(IntPtr bar)
    {
        var after = bar;
        var cls = new System.Text.StringBuilder(32);
        for (int i = 0; i < 6; i++)
        {
            var next = GetWindow(after, 2 /* GW_HWNDNEXT */);
            if (next == IntPtr.Zero) break;
            cls.Clear();
            GetClassName(next, cls, cls.Capacity);
            if (cls.ToString() != "NacreBlurBehind") break;
            after = next;
        }
        return after;
    }

    private static Size SourceSize(Anim a)
    {
        if (a.Thumbs.Length > 0 && DwmQueryThumbnailSourceSize(a.Thumbs[0], out var s) == 0 && s.cx > 1) return new Size(s.cx, s.cy);
        return a.Win.IsEmpty ? new Size(0, 0) : a.Win.Size;
    }

    /// <summary>
    /// Le moment où l'image qu'on prépare sera à l'écran : le prochain rafraîchissement d'après DWM. Les animations avancent
    /// ainsi d'un pas égal à chaque image, même si le fil se réveille un peu plus tôt ou plus tard.
    /// </summary>
    private static long Display()
    {
        long now = Stopwatch.GetTimestamp();
        var info = new DWM_TIMING_INFO { cbSize = (uint)Marshal.SizeOf<DWM_TIMING_INFO>() };
        if (DwmGetCompositionTimingInfo(IntPtr.Zero, ref info) != 0) return now;
        long period = (long)info.qpcRefreshPeriod, vblank = (long)info.qpcVBlank;
        if (period <= 0 || period > Stopwatch.Frequency / 20 || vblank <= 0 || Math.Abs(now - vblank) > Stopwatch.Frequency) return now;
        long k = (now - vblank + period - 1) / period;
        return vblank + Math.Max(1, k) * period;
    }

    private static void Tick()
    {
        long now = Display();
        for (int i = _anims.Count - 1; i >= 0; i--) // à rebours : End peut retirer l'animation en cours, sans recopier la liste
        {
            var a = _anims[i];
            if (a.Ending)
            {
                if (--a.Linger <= 0) { _anims.Remove(a); a.Dispose(); }
                continue;
            }
            double ms = (now - a.Start) * 1000.0 / Stopwatch.Frequency;
            double t = a.Ms <= 1 ? 1 : ms / a.Ms;
            if (a.Hidden != null && !a.Hidden.Keep()) Trace($"  recachée à {(now - a.Start) * 1000.0 / Stopwatch.Frequency:0} ms {Describe(a.Window)}");
            if (a.Track && !IsIconic(a.Window) && GetWindowRect(a.Window, out var r)) a.Win = r.ToRect();
            if (a.Sized) { var s = SourceSize(a); if (s.Width > 1) a.Size = s; }
            double p = Motion.Progress(a.Step, Math.Min(t, 1), a.Character!, a.Animations);
            long d0 = Stopwatch.GetTimestamp();
            Draw(a, a.Appear ? p : 1 - p);
            double drawMs = (Stopwatch.GetTimestamp() - d0) * 1000.0 / Stopwatch.Frequency;
            a.DrawTotal += drawMs; a.DrawMax = Math.Max(a.DrawMax, drawMs);
            a.Frames++;
            if (a.Frames > 1) a.MaxGap = Math.Max(a.MaxGap, ms - a.LastFrame);
            if (a.Frames > 1 && ms - a.LastFrame > 9) Trace($"    trou de {ms - a.LastFrame:0.0} ms à l'image {a.Frames} ({ms:0} ms, dessin {drawMs:0.00})");
            a.LastFrame = ms;
            if (t >= 1) End(a, now: false);
        }
    }

    /// <summary>Fin d'une animation : la vraie fenêtre réapparaît sous sa vignette, qui reste encore deux images pour couvrir le temps qu'elle se redessine.</summary>
    private static void End(Anim a, bool now)
    {
        if (!a.Ending)
        {
            a.Ending = true;
            a.Hidden?.Reveal();
            Trace($"  fin {a.Fx} : {a.Frames} images en {a.LastFrame:0} ms (prévu {a.Ms:0}), plus grand trou {a.MaxGap:0.0} ms, dessin {a.DrawTotal / Math.Max(1, a.Frames):0.00} ms en moyenne ({a.DrawMax:0.0} au plus), {(GC.GetAllocatedBytesForCurrentThread() - a.Bytes) / 1024.0:0.0} Ko créés");
        }
        a.Linger = a.Hidden != null ? 3 : 0;
        if (now || a.Linger == 0) { _anims.Remove(a); a.Dispose(); }
    }

    private static void Draw(Anim a, double v)
    {
        WindowFxMath.Frame(a.Fx, v, a.Size, a.Win, a.Other, a.Pieces);
        for (int i = 0; i < a.Thumbs.Length; i++)
        {
            var piece = a.Pieces[i];
            byte alpha = (byte)Math.Round(Math.Clamp(piece.Opacity, 0, 1) * 255);
            var d = piece.Dest;
            bool visible = alpha > 0 && !d.IsEmpty && d.Width >= 1 && d.Height >= 1;
            var now = visible
                ? ((int)Math.Round(d.Left - a.Origin.X), (int)Math.Round(d.Top - a.Origin.Y), (int)Math.Round(d.Right - a.Origin.X), (int)Math.Round(d.Bottom - a.Origin.Y),
                   (int)Math.Round(piece.Source.Left), (int)Math.Round(piece.Source.Top), (int)Math.Round(piece.Source.Right), (int)Math.Round(piece.Source.Bottom), alpha)
                : default;
            if (now == a.Last[i] && a.Frames > 0) continue;
            a.Last[i] = now;
            var props = new ThumbProps
            {
                flags = 0x1 | 0x2 | 0x4 | 0x8 | 0x10, // place, morceau, opacité, visible, toute la fenêtre
                left = now.Item1, top = now.Item2, right = now.Item3, bottom = now.Item4,
                srcLeft = now.Item5, srcTop = now.Item6, srcRight = now.Item7, srcBottom = now.Item8,
                opacity = alpha, visible = visible ? 1 : 0,
            };
            DwmUpdateThumbnailProperties(a.Thumbs[i], ref props);
        }
    }

    // ------------------------------------------------------------ fenêtre cachée le temps de l'animation

    /// <summary>
    /// Une vraie fenêtre rendue invisible (« superposée », opacité nulle) : sa vignette reste visible. Si elle était déjà
    /// superposée, on retient ses réglages ; si elle se dessine elle-même en transparence, on n'y touche pas.
    /// </summary>
    private sealed class Hidden
    {
        private readonly IntPtr _h;
        private readonly bool _was;
        private readonly uint _key, _flags;
        private readonly byte _alpha;
        private int _shown;
        /// <summary>Fenêtre de Nacre : WPF enlèverait « superposée », mais Windows nous laisse voiler nos propres fenêtres (leur vignette reste visible).</summary>
        private readonly bool _own;
        private static bool Cloak(IntPtr h, bool on) { int v = on ? 1 : 0; return DwmSetWindowAttribute(h, 13 /* DWMWA_CLOAK */, ref v, 4) == 0; }

        private Hidden(IntPtr h, bool was, uint key, byte alpha, uint flags) { _h = h; _was = was; _key = key; _alpha = alpha; _flags = flags; _own = WindowTracker.IsOwn(h); }

        public static Hidden? Make(IntPtr h)
        {
            if (_hidden.ContainsKey(h)) return null;
            if (WindowTracker.IsOwn(h)) return Cloak(h, true) ? _hidden[h] = new Hidden(h, false, 0, 255, 0) : null;
            long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
            bool was = (ex & WS_EX_LAYERED) != 0;
            uint key = 0, flags = 0;
            byte alpha = 255;
            if (was && !GetLayeredWindowAttributes(h, out key, out alpha, out flags)) return null;
            if (!was && SetWindowLongPtr(h, GWL_EXSTYLE, new IntPtr(ex | WS_EX_LAYERED)) == IntPtr.Zero && Marshal.GetLastWin32Error() != 0) return null;
            if (!SetLayeredWindowAttributes(h, 0, 0, LWA_ALPHA))
            {
                if (!was) SetWindowLongPtr(h, GWL_EXSTYLE, new IntPtr(ex));
                return null;
            }
            var x = new Hidden(h, was, key, alpha, flags);
            _hidden[h] = x;
            return x;
        }

        /// <summary>Certaines applis refont leurs styles juste après s'être montrées (WinForms…) et redeviennent visibles sous leur vignette : on les recache.</summary>
        public bool Keep()
        {
            if (_shown == 1 || _own) return true;
            long ex = GetWindowLongPtr(_h, GWL_EXSTYLE).ToInt64();
            if ((ex & WS_EX_LAYERED) != 0 && GetLayeredWindowAttributes(_h, out _, out byte a, out uint f) && a == 0 && (f & LWA_ALPHA) != 0) return true;
            if ((ex & WS_EX_LAYERED) == 0) SetWindowLongPtr(_h, GWL_EXSTYLE, new IntPtr(ex | WS_EX_LAYERED));
            SetLayeredWindowAttributes(_h, 0, 0, LWA_ALPHA);
            return false;
        }

        public void Reveal()
        {
            if (Interlocked.Exchange(ref _shown, 1) == 1) return;
            _hidden.TryRemove(_h, out _);
            if (!IsWindow(_h)) return;
            if (_own) { Cloak(_h, false); return; }
            if (_was) { SetLayeredWindowAttributes(_h, _key, _alpha, _flags); return; }
            SetLayeredWindowAttributes(_h, 0, 255, LWA_ALPHA);
            long ex = GetWindowLongPtr(_h, GWL_EXSTYLE).ToInt64();
            SetWindowLongPtr(_h, GWL_EXSTYLE, new IntPtr(ex & ~WS_EX_LAYERED));
            RedrawWindow(_h, IntPtr.Zero, IntPtr.Zero, 0x1 | 0x4 | 0x80 | 0x400 /* INVALIDATE | ERASE | ALLCHILDREN | FRAME */);
        }
    }

    // ------------------------------------------------------------ photo d'une fenêtre qui va se fermer

    /// <summary>
    /// L'image d'une fenêtre prise à l'écran juste avant sa fermeture, gardée dans une fenêtre de Nacre invisible (DWM la
    /// dessine quand même dans une vignette). Jetée si la fenêtre ne se ferme pas dans les 4 secondes.
    /// </summary>
    private sealed class Photo
    {
        public IntPtr Window;
        public IntPtr Bitmap;
        public Rect Rect;
        public long Since = Environment.TickCount64;
        private static readonly ConcurrentDictionary<IntPtr, IntPtr> _bitmaps = new();

        /// <summary>Photographie la partie visible de la fenêtre (sans son ombre). Peut être appelé sur n'importe quel fil.</summary>
        public static Photo? Take(IntPtr h)
        {
            if (!GetWindowRect(h, out RECT r)) return null;
            if (Screens.VisibleRect(h, out var v)) r = new RECT { Left = v.Left, Top = v.Top, Right = v.Right, Bottom = v.Bottom };
            int w = r.Right - r.Left, ht = r.Bottom - r.Top;
            if (w < 8 || ht < 8 || w > 16384 || ht > 16384) return null;
            var screen = GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero) return null;
            var mem = CreateCompatibleDC(screen);
            var bmp = CreateCompatibleBitmap(screen, w, ht);
            try
            {
                if (bmp == IntPtr.Zero) return null;
                var old = SelectObject(mem, bmp);
                bool ok = BitBlt(mem, 0, 0, w, ht, screen, r.Left, r.Top, 0x00CC0020 /* SRCCOPY */);
                SelectObject(mem, old);
                if (!ok) { DeleteObject(bmp); return null; }
                var p = new Photo { Bitmap = bmp, Rect = r.ToRect() };
                bmp = IntPtr.Zero;
                return p;
            }
            finally
            {
                if (bmp != IntPtr.Zero) DeleteObject(bmp);
                DeleteDC(mem);
                ReleaseDC(IntPtr.Zero, screen);
            }
        }

        /// <summary>Crée la fenêtre cachée qui porte l'image (fil des animations).</summary>
        public void Show()
        {
            int w = (int)Rect.Width, h = (int)Rect.Height;
            Window = CreateWindowEx(0x80 | 0x08000000 /* TOOLWINDOW | NOACTIVATE */, PhotoClass, "", WS_POPUP, (int)Rect.X, (int)Rect.Y, w, h,
                IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
            if (Window == IntPtr.Zero) return;
            _bitmaps[Window] = Bitmap;
            int on = 1, square = 1, none = unchecked((int)0xFFFFFFFE);
            DwmSetWindowAttribute(Window, 13 /* DWMWA_CLOAK : jamais à l'écran, mais dessinée pour les vignettes */, ref on, 4);
            DwmSetWindowAttribute(Window, 3, ref on, 4);
            DwmSetWindowAttribute(Window, 33, ref square, 4);
            DwmSetWindowAttribute(Window, 34, ref none, 4);
            ShowWindow(Window, 4);
            UpdateWindow(Window);
        }

        public static void Paint(IntPtr hwnd)
        {
            var dc = BeginPaint(hwnd, out var ps);
            if (_bitmaps.TryGetValue(hwnd, out var bmp))
            {
                var mem = CreateCompatibleDC(dc);
                var old = SelectObject(mem, bmp);
                GetClientRect(hwnd, out var r);
                BitBlt(dc, 0, 0, r.Right, r.Bottom, mem, 0, 0, 0x00CC0020);
                SelectObject(mem, old);
                DeleteDC(mem);
            }
            EndPaint(hwnd, ref ps);
        }

        public void Dispose()
        {
            if (Window != IntPtr.Zero) { _bitmaps.TryRemove(Window, out _); DestroyWindow(Window); }
            if (Bitmap != IntPtr.Zero) DeleteObject(Bitmap);
            Window = Bitmap = IntPtr.Zero;
        }
    }

    // ------------------------------------------------------------ essais (copie de debug : NACRE_TEST_ANIMATIONS=<fichier>)

    private static readonly string? TraceFile = Environment.GetEnvironmentVariable("NACRE_TEST_ANIMATIONS");

    [Conditional("DEBUG")]
    private static void Trace(string text)
    {
        if (string.IsNullOrEmpty(TraceFile)) return;
        try { File.AppendAllText(TraceFile, $"{DateTime.Now:HH:mm:ss.fff} {text}\n"); } catch { }
    }

    [Conditional("DEBUG")]
    private static void TraceOrder(IntPtr host, IntPtr bar, string when)
    {
        if (string.IsNullOrEmpty(TraceFile)) return;
        var above = new List<string>();
        int n = 0;
        for (var w = GetWindow(host, 3); w != IntPtr.Zero && n < 400; w = GetWindow(w, 3), n++)
            if (w == bar) { above.Add("BARRE"); break; }
            else if (IsWindowVisible(w) && above.Count < 6) above.Add(Describe(w));
        bool Top(IntPtr h) => (GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64() & 8) != 0;
        Trace($"  ordre ({when}) : {n} fenêtres au-dessus ; visibles : {string.Join(" ", above)} ; hôte topmost={Top(host)} barre topmost={Top(bar)}");
    }

    private static string Describe(IntPtr h)
    {
        var cls = new System.Text.StringBuilder(64);
        GetClassName(h, cls, cls.Capacity);
        return $"[{cls}]";
    }

    // ------------------------------------------------------------ Windows

    private const string HostClass = "NacreWindowMotion", PhotoClass = "NacreWindowPhoto", MsgClass = "NacreWindowMotionMsg";
    private const int HostEx = 0x80 | 0x08000000 | 0x8 | 0x00200000 | 0x80000 | 0x20; // TOOLWINDOW | NOACTIVATE | TOPMOST | NOREDIRECTIONBITMAP | LAYERED | TRANSPARENT
    private const uint WS_POPUP = 0x80000000;
    private const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    private const long WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_CAPTION = 0x00C00000, WS_CHILD = 0x40000000;
    private const uint LWA_ALPHA = 0x2;
    private const uint WM_APP = 0x8000, WM_TIMER = 0x0113, WM_QUIT = 0x0012, WM_PAINT = 0x000F, PM_REMOVE = 1;
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_SYSTEM_CAPTURESTART = 0x0008, EVENT_SYSTEM_MOVESIZESTART = 0x000A, EVENT_SYSTEM_MOVESIZEEND = 0x000B,
        EVENT_SYSTEM_MINIMIZESTART = 0x0016, EVENT_SYSTEM_MINIMIZEEND = 0x0017,
        EVENT_OBJECT_CREATE = 0x8000, EVENT_OBJECT_DESTROY = 0x8001, EVENT_OBJECT_SHOW = 0x8002, EVENT_OBJECT_HIDE = 0x8003, EVENT_OBJECT_LOCATIONCHANGE = 0x800B, EVENT_OBJECT_UNCLOAKED = 0x8018;

    private static void RegisterClasses()
    {
        _wndProc = (h, m, w, l) =>
        {
            if (h == _msgWindow && _msgWindow != IntPtr.Zero) return MsgProc(h, m, w, l);
            return m switch
            {
                0x84 /* WM_NCHITTEST */ => new IntPtr(-1),
                0x21 /* WM_MOUSEACTIVATE */ => new IntPtr(3),
                WM_PAINT => PaintAndZero(h),
                _ => DefWindowProc(h, m, w, l),
            };
        };
        foreach (var name in new[] { HostClass, PhotoClass, MsgClass })
        {
            var c = new WNDCLASSEX { cbSize = Marshal.SizeOf<WNDCLASSEX>(), lpfnWndProc = _wndProc, hInstance = GetModuleHandle(null), lpszClassName = name };
            RegisterClassEx(ref c);
        }
    }

    private static IntPtr PaintAndZero(IntPtr h) { Photo.Paint(h); return IntPtr.Zero; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
        public readonly Rect ToRect() => Right > Left && Bottom > Top ? new Rect(Left, Top, Right - Left, Bottom - Top) : Rect.Empty;
    }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [StructLayout(LayoutKind.Sequential)] private struct WINDOWPLACEMENT { public int length, flags, showCmd; public POINT min, max; public RECT rcNormalPosition; }
    [StructLayout(LayoutKind.Sequential)] private struct PAINTSTRUCT { public IntPtr hdc; public int fErase; public RECT rc; public int fRestore, fIncUpdate; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] reserved; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct ThumbProps { public int flags, left, top, right, bottom, srcLeft, srcTop, srcRight, srcBottom; public byte opacity; public int visible, clientOnly; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public int cbSize; public uint style; public WndProc lpfnWndProc; public int cbClsExtra; public int cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground; public string? lpszMenuName; public string lpszClassName; public IntPtr hIconSm;
    }

    private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    private delegate bool EnumProc(IntPtr h, IntPtr l);

    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassEx(ref WNDCLASSEX c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(int ex, string cls, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool UpdateWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern bool PeekMessage(out MSG m, IntPtr hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG m);
    [DllImport("user32.dll")] private static extern bool WaitMessage();
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern IntPtr SetTimer(IntPtr hwnd, IntPtr id, uint ms, IntPtr proc);
    [DllImport("user32.dll")] private static extern bool KillTimer(IntPtr hwnd, IntPtr id);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr l);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT wp);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromRect(ref RECT r, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO mi);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)] private static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(IntPtr h, out uint key, out byte alpha, out uint flags);
    [DllImport("user32.dll")] private static extern bool RedrawWindow(IntPtr h, IntPtr rect, IntPtr rgn, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, System.Text.StringBuilder name, int max);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("user32.dll")] private static extern IntPtr BeginPaint(IntPtr h, out PAINTSTRUCT ps);
    [DllImport("user32.dll")] private static extern bool EndPaint(IntPtr h, ref PAINTSTRUCT ps);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("dwmapi.dll")] private static extern int DwmGetCompositionTimingInfo(IntPtr h, ref DWM_TIMING_INFO info);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct DWM_TIMING_INFO
    {
        public uint cbSize, rateRefreshNum, rateRefreshDen;
        public ulong qpcRefreshPeriod;
        public uint rateComposeNum, rateComposeDen;
        public ulong qpcVBlank, cRefresh;
        public uint cDXRefresh;
        public ulong qpcCompose, cFrame;
        public uint cDXPresent;
        public ulong cRefreshFrame, cFrameSubmitted;
        public uint cDXPresentSubmitted;
        public ulong cFrameConfirmed;
        public uint cDXPresentConfirmed;
        public ulong cRefreshConfirmed;
        public uint cDXRefreshConfirmed;
        public ulong cFramesLate;
        public uint cFramesOutstanding;
        public ulong cFrameDisplayed, qpcFrameDisplayed, cRefreshFrameDisplayed, cFrameComplete, qpcFrameComplete, cFramePending, qpcFramePending,
            cFramesDisplayed, cFramesComplete, cFramesPending, cFramesAvailable, cFramesDropped, cFramesMissed, cRefreshNextDisplayed,
            cRefreshNextPresented, cRefreshesDisplayed, cRefreshesPresented, cRefreshStarted, cPixelsReceived, cPixelsDrawn, cBuffersEmpty;
    }
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref ThumbProps props);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out SIZE size);
}
