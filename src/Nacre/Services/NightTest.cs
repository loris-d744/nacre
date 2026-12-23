#if DEBUG
using System.Runtime.InteropServices;
using System.Text;

namespace Nacre.Services;

/// <summary>
/// Copie de debug : <c>NACRE_TEST_NUIT=fichier</c> bascule quatre fois l'éclairage nocturne (il finit comme il a commencé) et note
/// combien de temps la page des Paramètres a été vraiment visible à l'écran. Doit toujours donner 0 ms.
/// </summary>
internal static class NightTest
{
    private delegate bool EnumProc(IntPtr h, IntPtr l);

    public static void Start()
    {
        if (Environment.GetEnvironmentVariable("NACRE_TEST_NUIT") is not { Length: > 0 } file) return;
        new Thread(() =>
        {
            Thread.Sleep(8000);
            int times = int.TryParse(Environment.GetEnvironmentVariable("NACRE_TEST_NUIT_FOIS"), out int n) ? n : 4;
            for (int i = 0; i < times; i++)
            {
                using var done = new ManualResetEventSlim();
                var seen = new List<string>();
                var known = new HashSet<IntPtr>();
                EnumWindows((h, _) => { if (IsFrame(h) && OnScreen(h, out string _)) known.Add(h); return true; }, IntPtr.Zero); // déjà ouvertes par l'utilisateur
                double shown = 0;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                Views.ModernNightLight.Toggle(done.Set);
                double last = 0, end = double.MaxValue;
                while (sw.ElapsedMilliseconds < 14000 && sw.Elapsed.TotalMilliseconds < end)
                {
                    double now = sw.Elapsed.TotalMilliseconds;
                    bool any = false;
                    EnumWindows((h, _) =>
                    {
                        if (!IsFrame(h) || known.Contains(h) || !OnScreen(h, out string how)) return true;
                        any = true;
                        if (seen.Count < 12 && (seen.Count == 0 || !seen[^1].EndsWith(how))) seen.Add($"{now:0} ms {how}");
                        return true;
                    }, IntPtr.Zero);
                    if (any) shown += now - last;
                    last = now;
                    if (done.IsSet && end == double.MaxValue) end = now + 1500;
                    Thread.Sleep(1);
                }
                File.AppendAllText(file, $"bascule {i + 1} : visible {shown:0} ms, finie={done.IsSet}, allumé={Views.ModernNightLight.IsOn} {string.Join(" | ", seen)}\n");
                Thread.Sleep(1500);
            }
            File.AppendAllText(file, "FIN\n");
        }) { IsBackground = true }.Start();
    }

    private static bool IsFrame(IntPtr h)
    {
        var sb = new StringBuilder(32);
        GetClassName(h, sb, 32);
        return sb.ToString() == "ApplicationFrameWindow";
    }

    private static bool OnScreen(IntPtr h, out string how)
    {
        how = "";
        if (!IsWindowVisible(h)) return false;
        if (DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return false;
        GetWindowRect(h, out var r);
        if (r.R <= -10000 || r.R <= r.L) return false;
        int ex = GetWindowLong(h, -20);
        byte alpha = 255;
        if ((ex & 0x80000) != 0 && GetLayeredWindowAttributes(h, out _, out byte a, out uint f) && (f & 2) != 0) alpha = a;
        how = $"opacité {alpha} place {r.L},{r.T}";
        return alpha > 0;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rc { public int L, T, R, B; }
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out Rc r);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(IntPtr h, out uint key, out byte alpha, out uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);
}
#endif
