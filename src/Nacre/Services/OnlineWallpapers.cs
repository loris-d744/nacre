using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nacre.Services;

/// <summary>Une image trouvée sur Wallhaven.</summary>
public sealed record OnlinePicture(string Id, int Width, int Height, long Size, string Thumb, string File)
{
    public string Page => OnlineWallpapers.PageOf(Id);
}

public sealed record OnlineResults(IReadOnlyList<OnlinePicture> Items, int Total, int Page, int LastPage);

/// <summary>Pourquoi une demande a échoué, pour le dire simplement.</summary>
public enum OnlineError { Offline, TooMany, Site, BadPicture }
public sealed class OnlineException(OnlineError why) : Exception(why.ToString()) { public OnlineError Why { get; } = why; }

/// <summary>
/// La recherche de fonds sur wallhaven.cc et les images gardées. Règles du site : 45 demandes par minute, pas de téléchargement en masse.
/// Donc : une page à la fois, une image à la fois, et seulement quand l'utilisateur clique. Toujours et seulement les images « tout public ».
/// </summary>
public static class OnlineWallpapers
{
    private const long MaxBytes = 60L << 20;
    private const string Prefix = "wallhaven-";

    private static readonly HttpClient Http = Create();
    private static HttpClient Create()
    {
        // Pas de renvoi automatique vers un autre site ; chaque demande a son propre délai
        var h = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Nacre");
        return h;
    }

    /// <summary>Les images gardées. Une image seulement essayée attend dans <see cref="TryFolder"/>.</summary>
    public static string Folder => Path.Combine(Settings.Folder, "fonds");
    private static string TryFolder => Path.Combine(Folder, "essai");

    public static string PageOf(string id) => "https://wallhaven.cc/w/" + id;

    // ---------------------------------------------------------------- recherche

    /// <param name="words">Mots anglais ; vide = les images les plus aimées du mois.</param>
    /// <param name="fit">Seulement les images de la forme de l'écran, au moins aussi grandes que lui.</param>
    public static string SearchUrl(string words, int page, bool fit, bool manga, int screenW, int screenH)
    {
        var url = "https://wallhaven.cc/api/v1/search?purity=100&categories=" + (manga ? "110" : "100");
        url += words.Length == 0 ? "&sorting=toplist&topRange=1M" : "&sorting=relevance&q=" + Uri.EscapeDataString(words);
        url += fit ? $"&ratios={Ratios((double)screenW / screenH)}&atleast={screenW}x{screenH}" : "&atleast=1920x1080";
        return url + "&page=" + page;
    }

    /// <summary>Les formes d'images qui remplissent un écran sans trop couper.</summary>
    public static string Ratios(double screen) => screen switch
    {
        >= 3 => "32x9,48x9",
        >= 2 => "21x9,32x9",
        >= 1.7 => "16x9,16x10",
        >= 1.5 => "16x10,16x9",
        >= 1 => "4x3,3x2,5x4",
        _ => "9x16,10x16",
    };

    public static async Task<OnlineResults> SearchAsync(string words, int page, bool fit, bool manga, CancellationToken stop)
    {
        int w = Memory.ScreenPixelWidth;
        var bytes = await GetAsync(SearchUrl(words, page, fit, manga, w, (int)Math.Round(w / Screens.Ratio)), 4 << 20, 15, null, stop);
        try { return Parse(System.Text.Encoding.UTF8.GetString(bytes)); }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { throw new OnlineException(OnlineError.Site); }
    }

    /// <summary>Lit la réponse du site. Écarte tout ce qui n'est pas « tout public », pas une image connue, trop lourd ou venu d'ailleurs.</summary>
    public static OnlineResults Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<OnlinePicture>();
        foreach (var x in doc.RootElement.GetProperty("data").EnumerateArray())
        {
            var p = new OnlinePicture(x.GetProperty("id").GetString() ?? "", x.GetProperty("dimension_x").GetInt32(), x.GetProperty("dimension_y").GetInt32(),
                x.GetProperty("file_size").GetInt64(), x.GetProperty("thumbs").GetProperty("original").GetString() ?? "", x.GetProperty("path").GetString() ?? "");
            if (x.GetProperty("purity").GetString() != "sfw" || x.GetProperty("file_type").GetString() is not ("image/jpeg" or "image/png") || !GoodId(p.Id) || !FromSite(p.Thumb) || !FromSite(p.File)) continue;
            if (p.Size > MaxBytes || !GoodSize(p.Width, p.Height)) continue;
            list.Add(p);
        }
        var m = doc.RootElement.GetProperty("meta");
        return new(list, m.GetProperty("total").GetInt32(), m.GetProperty("current_page").GetInt32(), m.GetProperty("last_page").GetInt32());
    }

    private static bool GoodId(string id) => id.Length is > 0 and < 16 && id.All(char.IsAsciiLetterOrDigit);
    private static bool GoodSize(int w, int h) => w > 0 && h > 0 && w <= 20000 && h <= 20000 && (long)w * h <= 150_000_000;
    private static bool FromSite(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https"
        && (u.Host == "wallhaven.cc" || u.Host.EndsWith(".wallhaven.cc", StringComparison.Ordinal));

    // ---------------------------------------------------------------- images

    private static readonly SemaphoreSlim Thumbs = new(6);

    /// <summary>La petite image d'un résultat, à la largeur affichée (null si elle ne vient pas).</summary>
    public static async Task<ImageSource?> ThumbAsync(OnlinePicture p, int width, CancellationToken stop)
    {
        try
        {
            await Thumbs.WaitAsync(stop);
            try
            {
                var bytes = await GetAsync(p.Thumb, 2 << 20, 15, null, stop);
                return await Task.Run(() => Decode(bytes, width), stop);
            }
            finally { Thumbs.Release(); }
        }
        catch { return null; }
    }

    private static ImageSource Decode(byte[] bytes, int width)
    {
        var b = new BitmapImage();
        b.BeginInit();
        b.CacheOption = BitmapCacheOption.OnLoad;
        b.StreamSource = new MemoryStream(bytes);
        b.DecodePixelWidth = width;
        b.EndInit();
        b.Freeze();
        return b;
    }

    /// <summary>Télécharge l'image en vraie taille et rend son chemin. Déjà là (gardée ou essayée) : rien n'est redemandé.</summary>
    public static async Task<string> DownloadAsync(OnlinePicture p, IProgress<double>? progress, CancellationToken stop)
    {
        var name = Prefix + p.Id + (p.File.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? ".png" : ".jpg");
        foreach (var folder in new[] { Folder, TryFolder })
            if (File.Exists(Path.Combine(folder, name))) return Path.Combine(folder, name);
        var bytes = await GetAsync(p.File, MaxBytes, 180, progress, stop);
        var path = Path.Combine(TryFolder, name);
        await Task.Run(() =>
        {
            if (!IsPicture(bytes)) throw new OnlineException(OnlineError.BadPicture);
            Directory.CreateDirectory(TryFolder);
            File.WriteAllBytes(path + ".part", bytes);
            File.Move(path + ".part", path, true); // jamais une image à moitié écrite
        }, stop);
        return path;
    }

    /// <summary>Une vraie image JPEG ou PNG, d'une taille raisonnable (seul son en-tête est lu).</summary>
    public static bool IsPicture(byte[] bytes)
    {
        try
        {
            var d = BitmapDecoder.Create(new MemoryStream(bytes), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            return d is JpegBitmapDecoder or PngBitmapDecoder && GoodSize(d.Frames[0].PixelWidth, d.Frames[0].PixelHeight);
        }
        catch { return false; }
    }

    private static async Task<byte[]> GetAsync(string url, long max, int seconds, IProgress<double>? progress, CancellationToken stop)
    {
        if (!FromSite(url)) throw new OnlineException(OnlineError.Site);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(seconds));
        try
        {
            using var r = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (r.StatusCode == HttpStatusCode.TooManyRequests) throw new OnlineException(OnlineError.TooMany);
            if (r.StatusCode != HttpStatusCode.OK) throw new OnlineException(OnlineError.Site);
            long total = r.Content.Headers.ContentLength ?? 0;
            if (total > max) throw new OnlineException(OnlineError.BadPicture);
            using var from = await r.Content.ReadAsStreamAsync(limit.Token);
            using var to = new MemoryStream((int)Math.Max(total, 0));
            var part = new byte[81920];
            for (int n; (n = await from.ReadAsync(part, limit.Token)) > 0;)
            {
                to.Write(part, 0, n);
                if (to.Length > max) throw new OnlineException(OnlineError.BadPicture);
                if (total > 0) progress?.Report((double)to.Length / total);
            }
            return to.ToArray();
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new OnlineException(OnlineError.Offline); }
        catch (Exception ex) when (ex is HttpRequestException or IOException) { throw new OnlineException(OnlineError.Offline); }
    }

    // ---------------------------------------------------------------- images gardées

    /// <summary>L'identifiant d'une image téléchargée d'après son chemin, sinon null (image perso, fond de Windows).</summary>
    public static string? IdOf(string? path) => path != null && Path.GetFileNameWithoutExtension(path) is var n && n.StartsWith(Prefix, StringComparison.Ordinal)
        && (Same(Path.GetDirectoryName(path), Folder) || IsTry(path)) ? n[Prefix.Length..] : null;

    /// <summary>Seulement essayée : elle sera effacée si l'utilisateur n'enregistre pas.</summary>
    public static bool IsTry(string? path) => path != null && Same(Path.GetDirectoryName(path), TryFolder);
    private static bool Same(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>« Enregistrer » : l'image essayée rejoint les images gardées. Rend son nouveau chemin.</summary>
    public static string Keep(string path)
    {
        if (!IsTry(path)) return path;
        var to = Path.Combine(Folder, Path.GetFileName(path));
        File.Move(path, to, true);
        return to;
    }

    /// <summary>Efface les images essayées et pas gardées.</summary>
    public static void ClearTries()
    {
        try { if (Directory.Exists(TryFolder)) Directory.Delete(TryFolder, true); }
        catch { } // encore lue : effacée la prochaine fois
    }

    /// <summary>Les images gardées, la plus récente d'abord.</summary>
    public static IReadOnlyList<FileInfo> Kept()
    {
        try { return Directory.Exists(Folder) ? new DirectoryInfo(Folder).GetFiles(Prefix + "*.*").Where(f => f.Extension is ".jpg" or ".png").OrderByDescending(f => f.LastWriteTimeUtc).ToList() : Array.Empty<FileInfo>(); }
        catch { return Array.Empty<FileInfo>(); }
    }

    public static bool Delete(FileInfo f)
    {
        if (!Same(f.DirectoryName, Folder) || !f.Name.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        try { f.Delete(); return true; }
        catch { return false; }
    }
}
