using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Nacre.Native;

namespace Nacre.Services;

/// <summary>
/// Les lignes que Windows et les autres applis ajoutent au clic droit d'un fichier. Elles sont lues et lancées par un petit
/// programme à part (<see cref="ShellMenuHost"/>), démarré seulement quand on ouvre « Autres applis » ou le menu de Windows,
/// et arrêté quand le menu se referme.
/// </summary>
public sealed class ShellMenu : IDisposable
{
    private readonly Process _process;

    private ShellMenu(Process p) => _process = p;

    private static ShellMenu? Start(ShellMenuRequest ask)
    {
        if (Environment.ProcessPath is not { } exe) return null;
        var p = Process.Start(new ProcessStartInfo(exe, ShellMenuHost.Switch)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false),
            WorkingDirectory = Environment.SystemDirectory, // jamais le dossier regardé : il resterait « utilisé »
        });
        if (p == null) return null;
        var m = new ShellMenu(p);
        // Les chemins passent par ce canal privé, pas par la ligne de commande
        m.Say(JsonSerializer.Serialize(ask, ShellMenuJson.Default.ShellMenuRequest));
        return m;
    }

    private void Say(string line) { try { _process.StandardInput.WriteLine(line); _process.StandardInput.Flush(); } catch (IOException) { } }

    /// <summary>
    /// Lit les lignes du menu de Windows. Une extension qui plante en donnant le nom de ses actions : deuxième essai sans ces noms.
    /// Null si Windows ne répond pas au bout de quelques secondes.
    /// </summary>
    public static async Task<(ShellMenu menu, List<ShellMenuNode> items)?> ReadAsync(string folder, IReadOnlyList<string> paths)
    {
        foreach (bool verbs in new[] { true, false })
        {
            ShellMenu? m = null;
            try
            {
                m = await Task.Run(() => Start(new ShellMenuRequest { Folder = folder, Paths = paths.ToList(), Verbs = verbs }));
                if (m == null) return null;
                var line = await m._process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8));
                if (line != null && JsonSerializer.Deserialize(line, ShellMenuJson.Default.ListShellMenuNode) is { } l) return (m, l);
                m.Kill();
            }
            catch (TimeoutException) { m?.Kill(); return null; }
            catch (Exception ex) { m?.Kill(); App.Log(new InvalidOperationException("Menu de Windows : " + ex.GetType().Name)); }
        }
        return null;
    }

    /// <summary>Lance une ligne du menu.</summary>
    public void Run(int id)
    {
        AllowSetForegroundWindow(_process.Id); // sa fenêtre s'ouvrira devant
        Say("run " + id);
    }

    /// <summary>Montre le menu de Windows lui-même, à cet endroit de l'écran (en pixels).</summary>
    public static void Show(string folder, IReadOnlyList<string> paths)
    {
        GetCursorPos(out var at);
        ShowAt(folder, paths, at.X, at.Y);
    }

    public static void ShowAt(string folder, IReadOnlyList<string> paths, int x, int y)
    {
        try
        {
            if (Start(new ShellMenuRequest { Folder = folder, Paths = paths.ToList(), Verbs = false, ShowOnly = true }) is not { } m) return;
            AllowSetForegroundWindow(m._process.Id);
            m.Say($"show {x} {y}");
            m.Forget();
        }
        catch (Exception ex) { App.Log(new InvalidOperationException("Menu de Windows : " + ex.GetType().Name)); }
    }

    private void Kill() { try { _process.Kill(); } catch { } Forget(); }

    private void Forget() { try { _process.StandardInput.Close(); } catch { } _process.Dispose(); }

    /// <summary>Le menu est refermé. Une action lancée continue jusqu'à sa fin ; sinon le petit programme s'arrête.</summary>
    public void Dispose() => Forget(); // la fin du canal lui dit de partir s'il n'a rien lancé

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int pid);
}
