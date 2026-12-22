using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Nacre.Services;

/// <summary>Ce qu'un signalement de bug dit du PC. Rien d'autre n'y est jamais ajouté.</summary>
/// <param name="Ambiance">Une ambiance de Nacre, ou « Personnalisée » : jamais le nom choisi par l'utilisateur pour un style.</param>
public sealed record BugInfo(string Nacre, string Windows, string Screen, string Ambiance, string Mode);

/// <summary>
/// « Signaler un bug » : ouvre dans le navigateur la page de nouveau ticket du projet, déjà remplie avec <see cref="BugInfo"/>.
/// Rien ne part tout seul : la personne relit et envoie elle-même. Jamais de nom d'utilisateur, de chemin, de titre de fenêtre,
/// de clé, ni de contenu de <c>erreurs.log</c>. Les noms des champs sont ceux de <c>.github/ISSUE_TEMPLATE/bug.yml</c>.
/// </summary>
public static class BugReport
{
    public const string Page = "https://github.com/loris-d744/nacre/issues/new";

    /// <summary>L'adresse de la page préremplie (calcul pur, testé).</summary>
    public static string Url(BugInfo i) => Page + "?template=bug.yml" + string.Concat(
        new[] { ("nacre", i.Nacre), ("windows", i.Windows), ("ecran", i.Screen), ("ambiance", i.Ambiance), ("mode", i.Mode) }
            .Select(p => $"&{p.Item1}={Uri.EscapeDataString(Clean(p.Item2))}"));

    private static string Clean(string s) => new string(s.Where(c => !char.IsControl(c)).Take(80).ToArray()).Trim();

    /// <summary>« 3440×1440, 125 %, 2 écrans » (calcul pur, testé).</summary>
    public static string ScreenText(int width, int height, int dpi, int screens) =>
        $"{width}×{height}, {Math.Round(dpi / 96.0 * 100)} %" + (screens > 1 ? $", {screens} écrans" : "");

    public static BugInfo Collect()
    {
        var t = App.Current.Settings.Theme;
        return new BugInfo(Updater.Current, WindowsVersion(), ScreenText(GetSystemMetrics(0), GetSystemMetrics(1), (int)GetDpiForSystem(), GetSystemMetrics(80)),
            Styles.Ambiances.FirstOrDefault(a => Styles.IsCurrent(a, t))?.Name ?? "Personnalisée", t.BarMode == "bar" ? "Barre" : "Dock");
    }

    private static string WindowsVersion()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var v = Environment.OSVersion.Version;
            return $"Windows {(v.Build >= 22000 ? 11 : 10)} {k?.GetValue("DisplayVersion")} ({v.Build}.{k?.GetValue("UBR")})";
        }
        catch { return "Windows " + Environment.OSVersion.Version; }
    }

    /// <summary>Ouvre la page dans le navigateur. Faux si Windows n'a pas pu.</summary>
    public static bool Open()
    {
        try { Process.Start(new ProcessStartInfo(Url(Collect())) { UseShellExecute = true }); return true; }
        catch (Exception ex) { App.Log(ex); return false; }
    }

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
}
