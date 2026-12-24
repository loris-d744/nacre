using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace Nacre.Services;

/// <summary>
/// Passe en anglais les mots cherchés dans « Chercher en ligne » (Wallhaven ne comprend que l'anglais). D'abord avec le dictionnaire de Nacre
/// (<c>Assets/mots.txt</c>, rien ne sort du PC) ; un mot inconnu est demandé à MyMemory, sauf si l'utilisateur l'a refusé.
/// </summary>
public static class SearchWords
{
    /// <param name="Text">Les mots à chercher, en anglais autant que possible.</param>
    /// <param name="Online">Vrai si MyMemory a répondu (à dire à l'utilisateur).</param>
    public sealed record Result(string Text, bool Online);

    private const int MaxLength = 60;
    private static readonly HashSet<string> Stop = new()
    {
        "de", "du", "des", "d", "la", "le", "les", "l", "un", "une", "a", "au", "aux", "en", "et", "dans", "sur", "sous", "avec", "the", "of", "at", "in", "on", "and", "with",
        "в", "на", "с", "и", "у", "из", "под", "над", "的", "在", "和", "与",
    };

    private static Dictionary<string, Dictionary<string, string>>? _words;
    private static HashSet<string> _english = new();

    private static Dictionary<string, string> Words(string lang)
    {
        if (_words == null)
        {
            var all = new Dictionary<string, Dictionary<string, string>> { ["fr"] = new(), ["zh"] = new(), ["ru"] = new() };
            using var s = typeof(SearchWords).Assembly.GetManifestResourceStream("Nacre.mots.txt")!;
            using var r = new StreamReader(s, Encoding.UTF8);
            while (r.ReadLine() is { } line)
            {
                if (line.Length == 0 || line[0] == '#') continue;
                var c = line.Split('|');
                foreach (var w in c[0].Split(' ')) _english.Add(w);
                foreach (var (code, i) in new[] { ("fr", 1), ("zh", 2), ("ru", 3) })
                    foreach (var form in c[i].Split(',')) all[code].TryAdd(Clean(form), c[0]);
            }
            _words = all;
        }
        return _words.TryGetValue(lang, out var d) ? d : _words["fr"];
    }

    /// <summary>Le dictionnaire ne sert que pendant la recherche : rendu à la fermeture des paramètres.</summary>
    public static void Forget() { _words = null; _english = new(); }

    /// <summary>Minuscules, sans accents ni signes : « L'Été ! » donne « l ete ». Retire aussi ce qui serait une commande pour le site (+, -, @, :).</summary>
    public static string Clean(string text)
    {
        var sb = new StringBuilder();
        foreach (var ch in text.ToLowerInvariant().Replace("œ", "oe").Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        }
        var clean = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return clean.Length <= MaxLength ? clean : clean[..MaxLength].Trim();
    }

    /// <summary>Traduit avec le seul dictionnaire. <c>complete</c> est faux s'il reste un mot inconnu (gardé tel quel).</summary>
    public static (string text, bool complete) FromDictionary(string query, string lang)
    {
        query = Clean(query);
        if (lang == "en" || query.Length == 0) return (query, true);
        var words = Words(lang);
        return lang == "zh" ? Chinese(query, words) : Spaced(query, words);
    }

    private static (string, bool) Spaced(string query, Dictionary<string, string> words)
    {
        var parts = query.Split(' ');
        var found = new List<string>();
        bool complete = true;
        for (int i = 0; i < parts.Length;)
        {
            int n = Math.Min(4, parts.Length - i);
            string? hit = null;
            for (; n > 0 && (hit = Look(string.Join(' ', parts, i, n), words)) == null; n--) { }
            if (hit != null) { found.Add(hit); i += n; continue; }
            var w = parts[i++];
            if (Stop.Contains(w)) continue;
            found.Add(w);
            if (!_english.Contains(w) && !w.All(char.IsDigit)) complete = false;
        }
        return found.Count == 0 ? (query, false) : (string.Join(' ', found.Distinct()), complete);
    }

    private static string? Look(string w, Dictionary<string, string> words)
    {
        if (words.TryGetValue(w, out var en)) return en;
        // Les pluriels français : « forêts », « plages au coucher du soleil »
        var single = string.Join(' ', w.Split(' ').Select(x => x.Length > 3 && x[^1] is 's' or 'x' ? x[..^1] : x));
        return single != w && words.TryGetValue(single, out en) ? en : null;
    }

    /// <summary>Le chinois s'écrit sans espaces : on prend à chaque fois le plus long mot connu.</summary>
    private static (string, bool) Chinese(string query, Dictionary<string, string> words)
    {
        var found = new List<string>();
        var rest = new StringBuilder();
        bool complete = true;
        void Flush()
        {
            var w = rest.ToString().Trim();
            rest.Clear();
            if (w.Length == 0 || Stop.Contains(w)) return;
            found.Add(w);
            if (!w.Split(' ').All(x => _english.Contains(x) || x.All(char.IsAsciiDigit))) complete = false;
        }
        for (int i = 0; i < query.Length;)
        {
            int n = Math.Min(6, query.Length - i);
            string? hit = null;
            for (; n > 0 && !words.TryGetValue(query.Substring(i, n), out hit); n--) { }
            if (hit != null) { Flush(); found.Add(hit); i += n; }
            else rest.Append(query[i++]);
        }
        Flush();
        return (string.Join(' ', found.Distinct()), complete);
    }

    // ---------------------------------------------------------------- MyMemory

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(6) };
    private static string LearnedPath => Path.Combine(Settings.Folder, "mots-appris.json");

    /// <summary>Le dictionnaire, puis ce que Nacre a déjà appris, puis MyMemory (si <paramref name="online"/>). Ne lève jamais d'erreur.</summary>
    public static async Task<Result> ToEnglishAsync(string query, string lang, bool online, CancellationToken stop)
    {
        var (text, complete) = FromDictionary(query, lang);
        if (complete || !online) return new(text, false);
        var asked = query.Trim().ToLowerInvariant(); // avec ses accents : la traduction en est meilleure
        if (asked.Length > MaxLength) asked = asked[..MaxLength];
        var learned = Learned();
        var key = lang + "|" + asked;
        if (learned.TryGetValue(key, out var known)) return new(known, true);
        try
        {
            var url = "https://api.mymemory.translated.net/get?q=" + Uri.EscapeDataString(asked) + "&langpair=" + (lang == "zh" ? "zh-CN" : lang) + "%7Cen";
            if (Answer(await Http.GetStringAsync(url, stop)) is not { } english) return new(text, false);
            if (learned.Count >= 500) learned.Clear();
            learned[key] = english;
            File.WriteAllText(LearnedPath, JsonSerializer.Serialize(learned));
            return new(english, true);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }
        catch { return new(text, false); } // service en panne ou limite atteinte : on cherche avec ce qu'on a
    }

    /// <summary>La traduction dans la réponse de MyMemory, ou null (erreur, limite du jour atteinte).</summary>
    public static string? Answer(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("responseStatus", out var st) && st.ToString() != "200") return null;
        if (!root.TryGetProperty("responseData", out var d) || !d.TryGetProperty("translatedText", out var t) || t.GetString() is not { } text) return null;
        if (text.Contains("MYMEMORY WARNING", StringComparison.OrdinalIgnoreCase)) return null;
        text = Clean(System.Net.WebUtility.HtmlDecode(text));
        return text.Length == 0 ? null : text;
    }

    private static Dictionary<string, string> Learned()
    {
        try { if (File.Exists(LearnedPath)) return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(LearnedPath)) ?? new(); }
        catch { }
        return new();
    }
}
