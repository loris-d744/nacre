namespace Nacre.Services;

// Calculs purs des outils du quotidien (tâche 6) : volume, luminosité, capture d'écran, presse-papiers.
// Rien ici ne touche à Windows : tout est vérifié par --tests.

/// <summary>Les pas du volume et de la luminosité.</summary>
public static class LevelMath
{
    /// <summary>Volume suivant (0 à 1) : pas de 2 %, calé sur les multiples de 2 comme Windows (51 % → 52 % ou 50 %).</summary>
    public static float VolumeStep(float volume, bool up) => Step((int)Math.Round(volume * 100), up, 2) / 100f;

    /// <summary>Luminosité suivante (0 à 100), par pas de 10, calée sur les dizaines (47 → 50 ou 40).</summary>
    public static int BrightStep(int level, bool up) => Step(level, up, 10);

    /// <summary>Le multiple de <paramref name="step"/> juste au-dessus ou juste en dessous, entre 0 et 100.</summary>
    public static int Step(int value, bool up, int step)
    {
        value = Math.Clamp(value, 0, 100);
        int next = up ? (value / step + 1) * step : ((value + step - 1) / step - 1) * step;
        return Math.Clamp(next, 0, 100);
    }

    /// <summary>
    /// Luminosité selon l'heure : est-on dans la journée, et combien de temps jusqu'au prochain changement ? Heures en minutes
    /// depuis minuit ; la journée peut passer minuit (jour à 22 h, nuit à 6 h). Mêmes heures : toujours le jour.
    /// </summary>
    public static (bool Day, TimeSpan Next) DayPart(TimeSpan now, int dayAt, int nightAt)
    {
        double m = now.TotalMinutes, d = ((dayAt - m) % 1440 + 1440) % 1440, n = ((nightAt - m) % 1440 + 1440) % 1440;
        if (dayAt == nightAt) return (true, TimeSpan.FromDays(1));
        if (d == 0) d = 1440; // il est pile l'heure : c'est déjà fait
        if (n == 0) n = 1440;
        return (n < d, TimeSpan.FromMinutes(Math.Min(d, n)));
    }

    /// <summary>« 8:00 », « 20:30 ».</summary>
    public static string HourText(int minutes) => $"{minutes / 60 % 24}:{minutes % 60:00}";

    /// <summary>Icône du volume (Segoe Fluent Icons) : muet, faible, moyen, fort.</summary>
    public static string VolumeGlyph(double volume, bool muted) =>
        muted || volume <= 0.001 ? "\uE74F" : volume < 0.34 ? "\uE993" : volume < 0.67 ? "\uE994" : "\uE995";

    /// <summary>Icône de la luminosité : petit soleil en dessous de la moitié, grand au-dessus.</summary>
    public static string BrightGlyph(int level) => level < 50 ? "\uEC8A" : "\uE706";
}

/// <summary>Luminosité selon l'heure : éteinte au départ. Heures en minutes depuis minuit.</summary>
public sealed class LightSettings
{
    public bool Schedule { get; set; }
    public int Day { get; set; } = 80;
    public int Night { get; set; } = 40;
    public int DayAt { get; set; } = 8 * 60;
    public int NightAt { get; set; } = 20 * 60;
}

/// <summary>Un rectangle en pixels de l'écran.</summary>
public readonly record struct PixRect(int X, int Y, int W, int H)
{
    public int Right => X + W;
    public int Bottom => Y + H;
    public bool IsEmpty => W <= 0 || H <= 0;
    public bool Contains(int x, int y) => x >= X && x < Right && y >= Y && y < Bottom;

    public PixRect Intersect(PixRect o)
    {
        int l = Math.Max(X, o.X), t = Math.Max(Y, o.Y), r = Math.Min(Right, o.Right), b = Math.Min(Bottom, o.Bottom);
        return r > l && b > t ? new(l, t, r - l, b - t) : default;
    }
}

/// <summary>Le choix de la zone à capturer.</summary>
public static class CaptureMath
{
    /// <summary>En dessous de ce déplacement (pixels), un glisser est un simple clic.</summary>
    public const int ClickSlop = 4;

    /// <summary>Le rectangle entre deux coins, dans n'importe quel sens, gardé dans l'écran.</summary>
    public static PixRect FromDrag(int x1, int y1, int x2, int y2, PixRect screen)
    {
        var r = new PixRect(Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1));
        return r.Intersect(screen);
    }

    public static bool IsClick(int x1, int y1, int x2, int y2) => Math.Abs(x2 - x1) <= ClickSlop && Math.Abs(y2 - y1) <= ClickSlop;

    /// <summary>La première fenêtre (de la plus haute à la plus basse) sous le point, coupée à l'écran ; l'écran entier sinon.</summary>
    public static PixRect WindowAt(IReadOnlyList<PixRect> topFirst, int x, int y, PixRect screen)
    {
        foreach (var w in topFirst)
            if (w.Contains(x, y) && w.Intersect(screen) is { IsEmpty: false } r) return r;
        return screen;
    }

    /// <summary>Nom du fichier : « Capture d'écran 2026-12-21 153012.png », avec « (2) », « (3) »… s'il existe déjà.</summary>
    public static string FileName(string prefix, DateTime when, Func<string, bool> exists)
    {
        string name = $"{prefix} {when:yyyy-MM-dd HHmmss}";
        if (!exists(name + ".png")) return name + ".png";
        for (int i = 2; ; i++)
            if (!exists($"{name} ({i}).png")) return $"{name} ({i}).png";
    }
}

public enum ClipKind { Text, Image, Files }

/// <summary>Un élément copié. Son contenu ne quitte jamais la mémoire de Nacre (sauf les épingles, chiffrées sur le PC).</summary>
public sealed class ClipItem
{
    public required ClipKind Kind { get; init; }
    /// <summary>Même contenu = même clé : copier deux fois la même chose ne fait qu'une ligne.</summary>
    public required string Key { get; init; }
    public string? Text { get; init; }
    public string[]? Files { get; init; }
    /// <summary>Image en PNG (bien plus léger en mémoire que les pixels).</summary>
    public byte[]? Png { get; init; }
    public int PixelWidth { get; init; }
    public int PixelHeight { get; init; }
    public bool Pinned { get; set; }
    public DateTime When { get; set; } = DateTime.Now;

    /// <summary>Le texte qu'on cherche : le texte copié, ou le nom des fichiers.</summary>
    public string SearchText => Kind switch
    {
        ClipKind.Text => Text ?? "",
        ClipKind.Files => string.Join(" ", (Files ?? Array.Empty<string>()).Select(System.IO.Path.GetFileName)),
        _ => "",
    };
}

/// <summary>L'historique : le plus récent en haut, les épingles jamais retirées, au plus <see cref="Max"/> éléments non épinglés.</summary>
public sealed class ClipList
{
    public const int Max = 30;
    public const int MaxPinned = 50;
    /// <summary>Place des images non épinglées : au-delà, les plus anciennes partent (une capture de grand écran pèse jusqu'à 15 Mo).</summary>
    public const long MaxImageBytes = 64L << 20;
    private readonly List<ClipItem> _items = new();

    public IReadOnlyList<ClipItem> Items => _items;

    /// <summary>Ajoute en haut. Un contenu déjà là remonte en haut (et garde son épingle).</summary>
    public ClipItem Add(ClipItem item)
    {
        int i = _items.FindIndex(x => x.Key == item.Key);
        if (i >= 0)
        {
            var old = _items[i];
            _items.RemoveAt(i);
            old.When = item.When;
            _items.Insert(0, old);
            return old;
        }
        _items.Insert(0, item);
        int unpinned = 0;
        for (int k = 0; k < _items.Count; k++)
            if (!_items[k].Pinned && ++unpinned > Max) { _items.RemoveAt(k); k--; }
        long bytes = 0;
        for (int k = 0; k < _items.Count; k++)
            if (!_items[k].Pinned && _items[k].Png is { } png && (bytes += png.Length) > MaxImageBytes && k > 0) { _items.RemoveAt(k); k--; }
        return item;
    }

    /// <summary>Épingler (vrai si accepté : au plus <see cref="MaxPinned"/> épingles).</summary>
    public bool Pin(ClipItem item, bool pinned)
    {
        if (pinned && !item.Pinned && _items.Count(x => x.Pinned) >= MaxPinned) return false;
        item.Pinned = pinned;
        return true;
    }

    public void Remove(ClipItem item) => _items.Remove(item);

    /// <summary>Tout ce qui n'est pas épinglé s'en va.</summary>
    public void ClearUnpinned() => _items.RemoveAll(x => !x.Pinned);

    /// <summary>Remet les épingles lues au démarrage (après les éléments déjà là, dans leur ordre).</summary>
    public void Restore(IEnumerable<ClipItem> pinned)
    {
        foreach (var p in pinned)
            if (!_items.Any(x => x.Key == p.Key)) { p.Pinned = true; _items.Add(p); }
    }

    /// <summary>Les éléments dont le texte contient tous les mots cherchés (sans tenir compte des majuscules ni des accents).</summary>
    public List<ClipItem> Search(string? query)
    {
        var words = Fold(query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return _items.ToList();
        return _items.Where(x => { var t = Fold(x.SearchText); return words.All(t.Contains); }).ToList();
    }

    public static string Fold(string s)
    {
        var d = s.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        var b = new System.Text.StringBuilder(d.Length);
        foreach (var c in d)
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark) b.Append(c);
        return b.ToString();
    }
}

/// <summary>Ce que l'historique garde ou non.</summary>
public static class ClipRules
{
    /// <summary>Au-delà (caractères), un texte n'est pas gardé : trop gros pour être utile ici.</summary>
    public const int MaxTextChars = 2_000_000;
    /// <summary>Au-delà (pixels), une image n'est pas gardée.</summary>
    public const long MaxImagePixels = 40_000_000;

    /// <summary>
    /// Garder ce qui vient d'être copié ? Non si l'appli l'a marqué « à exclure » (gestionnaires de mots de passe :
    /// ExcludeClipboardContentFromMonitorProcessing, CanIncludeInClipboardHistory = 0, Clipboard Viewer Ignore).
    /// </summary>
    public static bool Keep(bool excludeMarked, bool viewerIgnore, int? canIncludeInHistory) =>
        !excludeMarked && !viewerIgnore && canIncludeInHistory != 0;

    public static bool KeepText(string? text) => !string.IsNullOrWhiteSpace(text) && text.Length <= MaxTextChars;

    public static bool KeepImage(int width, int height) => width > 0 && height > 0 && (long)width * height <= MaxImagePixels;

    /// <summary>Un aperçu sur quelques lignes : espaces en trop retirés, coupé à <paramref name="max"/> caractères.</summary>
    public static string Preview(string text, int max = 240)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(4);
        var s = string.Join("\n", lines.Select(l => System.Text.RegularExpressions.Regex.Replace(l, @"\s+", " ")));
        return s.Length <= max ? s : s[..max].TrimEnd() + "…";
    }

    /// <summary>« À l'instant », « Il y a 5 min », « Il y a 2 h », « Hier », sinon la date.</summary>
    public static (string text, int n) Age(DateTime when, DateTime now)
    {
        var d = now - when;
        if (d.TotalMinutes < 1) return ("À l'instant", 0);
        if (d.TotalHours < 1) return ("Il y a {0} min", (int)d.TotalMinutes);
        if (when.Date == now.Date) return ("Il y a {0} h", (int)d.TotalHours);
        if (when.Date == now.Date.AddDays(-1)) return ("Hier", 0);
        return ("", 0);
    }
}
