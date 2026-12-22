using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Nacre.Services;

/// <summary>
/// Le gardien : un second petit <c>Nacre.exe --gardien numéro</c>, sans fenêtre, qui dort jusqu'à ce que Nacre s'arrête. Si Nacre
/// s'est fermé normalement, il part sans rien faire ; s'il a planté ou a été arrêté de force, il remet Windows comme avant
/// (barre des tâches, icônes du bureau, fenêtres cachées ou habillées, accrochage). Il ne relance jamais Nacre : un plantage
/// au démarrage tournerait en boucle.
/// </summary>
internal static class Guardian
{
    public const string Switch = "--gardien";
    private static EventWaitHandle? _clean; // gardé ouvert tant que Nacre tourne

    private static string CleanName(int pid) => "Nacre.Propre." + pid;

    /// <summary>Ce que fait le gardien quand Nacre s'est arrêté (calcul pur, testé).</summary>
    /// <param name="clean">Nacre a tout remis lui-même avant de partir.</param>
    /// <param name="another">Un autre Nacre a déjà pris la suite : c'est lui qui remet et reprend.</param>
    internal static bool MustRecover(bool clean, bool another) => !clean && !another;

    // ------------------------------------------------------------ côté Nacre

    /// <summary>À appeler avant de cacher la barre de Windows. Le démarrage n'attend pas.</summary>
    public static void Start()
    {
        try
        {
            _clean = new EventWaitHandle(false, EventResetMode.ManualReset, CleanName(Environment.ProcessId));
            if (Environment.ProcessPath is not { } exe) return;
            var psi = new ProcessStartInfo(exe, $"{Switch} {Environment.ProcessId}") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() };
            psi.Environment["DOTNET_TieredPGO"] = "0"; // rien à optimiser : il dort
            psi.Environment["DOTNET_GCHeapHardLimit"] = "0x2000000"; // 32 Mo au plus
            Task.Run(() => { try { Process.Start(psi)?.Dispose(); } catch (Exception ex) { App.Log(ex); } });
        }
        catch (Exception ex) { App.Log(ex); }
    }

    /// <summary>Nacre a tout remis : le gardien n'a rien à faire.</summary>
    public static void Done() { try { _clean?.Set(); } catch { } }

    // ------------------------------------------------------------ côté gardien

    public static int Run(string pidText)
    {
        if (!int.TryParse(pidText, out int pid)) return 1;
        var process = OpenProcess(0x00100000 /* SYNCHRONIZE */, false, pid);
        if (process == IntPtr.Zero) return 2;
        if (!EventWaitHandle.TryOpenExisting(CleanName(pid), out var clean)) return 3;
        SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);
        WaitForSingleObject(process, 0xFFFFFFFF);
        CloseHandle(process);
        bool wasClean = clean.WaitOne(0);
        if (!wasClean) Thread.Sleep(250); // Nacre relancé dans la foulée ? Il s'occupe de tout
        if (MustRecover(wasClean, AnotherNacre())) Recover();
        return 0;
    }

    private static bool AnotherNacre()
    {
        if (!Mutex.TryOpenExisting("Nacre.Instance", out var m)) return false;
        m.Dispose();
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // les bibliothèques nécessaires ne sont chargées qu'ici
    private static void Recover()
    {
        // La barre d'abord : c'est elle qui manque le plus
        Try(() => { var s = Settings.Load(); if (s.SavedTaskbarState != null) TaskbarService.RestoreFromSettings(s); });
        Try(WindowAnimations.RecoverAfterCrash);
        Try(ExplorerTakeover.RecoverAfterCrash);
        Try(WindowFrames.RecoverAfterCrash);
        Try(WindowSnap.RecoverAfterCrash);
        static void Try(Action a) { try { a(); } catch (Exception ex) { App.Log(ex); } }
    }

    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(IntPtr p, nint min, nint max);
}
