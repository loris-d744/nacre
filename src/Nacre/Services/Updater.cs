using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Threading;

namespace Nacre.Services;

/// <summary>
/// Mises à jour automatiques : regarde la dernière version publiée sur la page GitHub du projet,
/// télécharge son zip, vérifie qu'il est intact, puis lance son installateur (qui ferme Nacre,
/// remplace les fichiers et le relance). Les réglages ne bougent pas (ils sont dans %APPDATA%).
/// </summary>
public static class Updater
{
    private const string Repo = "loris-d744/nacre";
    private static readonly HttpClient Http = CreateHttp();
    private static readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromHours(6) };
    private static bool _busy;

    /// <summary>Pour tester les mises à jour : fait croire que cette version tourne (ex. « 1.0 »).</summary>
    public static string? TestVersion { get; } = Environment.GetEnvironmentVariable("NACRE_VERSION_TEST");

    /// <summary>Version qui tourne (« 1.1 »).</summary>
    public static string Current { get; } = TestVersion ??
        typeof(Updater).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "0";

    /// <summary>Ce qui se passe, pour les paramètres (« À jour », « Téléchargement… »).</summary>
    public static string Status { get; private set; } = "";
    public static event Action? StatusChanged;

    private static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Nacre-Updater");
        h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return h;
    }

    /// <summary>Premier coup d'œil 2 min après le démarrage, puis toutes les 6 heures.</summary>
    public static void Start()
    {
        // Le zip d'une mise à jour déjà installée ne sert plus
        try
        {
            string old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nacre", "maj");
            if (Directory.Exists(old)) Directory.Delete(old, true);
        }
        catch (Exception ex) { App.Log(ex); }
        _timer.Tick += (_, _) => _ = CheckAsync(manual: false);
        _timer.Start();
        var first = new DispatcherTimer { Interval = TestVersion != null ? TimeSpan.FromSeconds(5) : TimeSpan.FromMinutes(2) };
        first.Tick += (_, _) => { first.Stop(); _ = CheckAsync(manual: false); };
        first.Start();
    }

    private static void Say(string s)
    {
        Status = s;
        App.Current?.Dispatcher.BeginInvoke(() => StatusChanged?.Invoke());
    }

    /// <summary>
    /// Cherche une version plus récente et l'installe.
    /// manual : demandé depuis les paramètres (on installe même si les mises à jour automatiques sont coupées).
    /// </summary>
    public static async Task CheckAsync(bool manual)
    {
        var app = (App)App.Current;
        if (_busy || (!manual && !app.Settings.AutoUpdate)) return;
        _busy = true;
        try
        {
            Say(L.T("Recherche d'une mise à jour…"));
            using var doc = JsonDocument.Parse(await Http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest"));
            var root = doc.RootElement;
            string tag = root.GetProperty("tag_name").GetString() ?? "";
            if (root.TryGetProperty("draft", out var d) && d.GetBoolean() || root.TryGetProperty("prerelease", out var p) && p.GetBoolean()) { Say(L.T("Nacre est à jour")); return; }
            if (!IsNewer(tag.TrimStart('v', 'V'), Current)) { Say(L.T("Nacre est à jour")); return; }

            // Le zip de la version, et son empreinte quand GitHub la donne
            JsonElement? asset = null;
            foreach (var a in root.GetProperty("assets").EnumerateArray())
                if ((a.GetProperty("name").GetString() ?? "").StartsWith("Nacre-", StringComparison.OrdinalIgnoreCase)
                    && a.GetProperty("name").GetString()!.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) { asset = a; break; }
            if (asset is not JsonElement zipInfo) { Say(L.T("Nacre est à jour")); return; }
            string url = zipInfo.GetProperty("browser_download_url").GetString() ?? "";
            if (!url.StartsWith($"https://github.com/{Repo}/releases/download/", StringComparison.OrdinalIgnoreCase)) return;
            string? digest = zipInfo.TryGetProperty("digest", out var dg) && dg.ValueKind == JsonValueKind.String ? dg.GetString() : null;

            // Pas pendant un jeu en plein écran : on réessaiera plus tard
            if (!manual && FullScreen.Active) { Say(""); return; }

            string version = tag.TrimStart('v', 'V');
            Say(L.T("Téléchargement de la version {0}…", version));
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nacre", "maj");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            string zip = Path.Combine(dir, "Nacre.zip");
            using (var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                await using var fs = File.Create(zip);
                await resp.Content.CopyToAsync(fs);
            }
            if (digest != null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                await using var fs = File.OpenRead(zip);
                string hash = Convert.ToHexString(await SHA256.HashDataAsync(fs));
                if (!hash.Equals(digest[7..], StringComparison.OrdinalIgnoreCase)) { Say(L.T("Mise à jour abîmée, elle sera retentée plus tard")); return; }
            }

            string files = Path.Combine(dir, "fichiers");
            ZipFile.ExtractToDirectory(zip, files);
            string? installer = Directory.GetFiles(files, "installer.ps1", SearchOption.AllDirectories).FirstOrDefault();
            if (installer == null) { Say(""); return; }

            while (FileOps.Busy) await Task.Delay(1000); // l'installateur ferme Nacre de force : jamais au milieu d'une copie
            Notifications.Post(L.T("Mise à jour de Nacre"), L.T("Installation de la version {0}. Nacre revient tout seul dans quelques secondes.", version), "");
            Say(L.T("Installation de la version {0}…", version));
            await Task.Delay(2500);
            // L'installateur ferme Nacre, remplace les fichiers et le relance
            Process.Start(new ProcessStartInfo("powershell.exe",
                $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{installer}\" -SansPause")
            { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(installer)! });
        }
        catch (Exception ex)
        {
            App.Log(ex);
            Say(manual ? L.T("Impossible de joindre GitHub pour l'instant") : "");
        }
        finally { _busy = false; }
    }

    /// <summary>« 1.10 » est plus récent que « 1.9 » : on compare chaque nombre.</summary>
    public static bool IsNewer(string candidate, string current)
    {
        static int[] Parts(string v) => v.Split('.', ' ', '-')
            .Select(x => int.TryParse(new string(x.TakeWhile(char.IsDigit).ToArray()), out var n) ? n : -1)
            .Where(n => n >= 0).ToArray();
        var a = Parts(candidate);
        var b = Parts(current);
        for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            int x = i < a.Length ? a[i] : 0, y = i < b.Length ? b[i] : 0;
            if (x != y) return x > y;
        }
        return false;
    }
}
