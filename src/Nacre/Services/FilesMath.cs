using System.Runtime.InteropServices;
using System.Windows;

namespace Nacre.Services;

/// <summary>Un fichier, un dossier ou un disque montré par l'explorateur.</summary>
public sealed class FileEntry
{
    public string Path { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>Le nom montré (sans l'extension si Windows est réglé pour la cacher).</summary>
    public string Label { get; init; } = "";
    public bool IsFolder { get; init; }
    public long Size { get; init; }
    public DateTime Modified { get; init; }
    public DateTime Created { get; init; }
    public FileAttributes Attributes { get; init; }
    /// <summary>Disque ou favori de la page d'accueil : ni renommé, ni déplacé, ni supprimé.</summary>
    public bool IsPlace { get; init; }
    /// <summary>Dans une archive zip (voir <see cref="Zips"/>) : ce chemin n'existe que pour Nacre, et rien ne s'y change.</summary>
    public bool InZip { get; init; }
    /// <summary>Disque : la part occupée (0 à 1).</summary>
    public double? Used { get; init; }
    /// <summary>Petit texte en plus (place libre d'un disque, dossier d'un résultat de recherche).</summary>
    public string? Detail { get; init; }
    /// <summary>Dimensions, durée ou nombre d'éléments (voir <see cref="FileDetails"/>) ; null : pas encore cherché.</summary>
    public string? More { get; set; }

    public bool Selected { get; set; }
    /// <summary>Coupé (Ctrl + X) : estompé en attendant d'être collé.</summary>
    public bool Cut { get; set; }

    private string? _ext;
    public string Ext => _ext ??= IsFolder ? "" : System.IO.Path.GetExtension(Name).ToLowerInvariant();
    /// <summary>Fichier resté dans le nuage (OneDrive…) : le lire le téléchargerait.</summary>
    public bool IsOnline => ((int)Attributes & (0x00400000 /* RECALL_ON_DATA_ACCESS */ | 0x00040000 /* RECALL_ON_OPEN */ | 0x1000 /* OFFLINE */)) != 0;
    public bool IsHidden => (Attributes & FileAttributes.Hidden) != 0;

    /// <summary>Le même fichier, inchangé : on garde l'ancien objet (sélection et miniature comprises).</summary>
    public bool SameAs(FileEntry o) => Name == o.Name && Size == o.Size && Modified == o.Modified && Attributes == o.Attributes && IsFolder == o.IsFolder && Label == o.Label && Used == o.Used && Detail == o.Detail;
}

/// <summary>
/// Le tri de l'explorateur : les dossiers d'abord, puis le critère choisi, puis le nom (« 2 » avant « 10 »).
/// Par date, dossiers et fichiers se mélangent : c'est l'ordre du temps, le plus récent est vraiment en premier.
/// </summary>
public static class FileSort
{
    public const string Name = "name", Date = "date", Created = "created", Type = "type", Size = "size";

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] private static extern int StrCmpLogicalW(string a, string b);

    public static bool IsTime(string by) => by is Date or Created;

    public static int Natural(string a, string b) => StrCmpLogicalW(a, b);

    public static int Compare(FileEntry a, FileEntry b, string by, bool descending)
    {
        if (a.IsFolder != b.IsFolder && !IsTime(by)) return a.IsFolder ? -1 : 1;
        int c = by switch
        {
            Date => a.Modified.CompareTo(b.Modified),
            Created => a.Created.CompareTo(b.Created),
            Type => string.CompareOrdinal(a.Ext, b.Ext),
            Size => a.IsFolder ? 0 : a.Size.CompareTo(b.Size),
            _ => 0,
        };
        if (c == 0)
        {
            c = Natural(a.Name, b.Name);
            if (by != Name) return c; // à égalité, toujours de A à Z
        }
        return descending ? -c : c;
    }

    public static List<FileEntry> Sort(IEnumerable<FileEntry> items, string by, bool descending)
    {
        var list = items.ToList();
        list.Sort((a, b) => Compare(a, b, by, descending));
        return list;
    }

    /// <summary>
    /// Un dossier relu : les fichiers inchangés gardent leur objet (sélection, miniature) et leur place ; seuls les nouveaux sont
    /// triés, puis glissés parmi les autres. Rien n'a changé : la même liste <paramref name="old"/> est rendue.
    /// <paramref name="by"/> null : l'ordre de <paramref name="now"/> est gardé. <paramref name="sorted"/> : old est déjà dans cet ordre.
    /// </summary>
    public static List<FileEntry> Renew(List<FileEntry> old, List<FileEntry> now, string? by, bool descending, bool sorted)
    {
        if (old.Count == 0) return now.Count == 0 ? old : by == null ? now : Sort(now, by, descending);
        var known = new Dictionary<string, int>(old.Count, StringComparer.Ordinal);
        for (int i = 0; i < old.Count; i++) known[old[i].Path] = i;
        var kept = new FileEntry?[old.Count];
        var fresh = new List<FileEntry>();
        for (int i = 0; i < now.Count; i++)
        {
            var e = now[i];
            if (known.TryGetValue(e.Path, out int at))
            {
                var o = old[at];
                if (o.SameAs(e)) { now[i] = kept[at] = o; continue; }
                (e.Selected, e.Cut) = (o.Selected, o.Cut);
            }
            fresh.Add(e);
        }
        bool same = fresh.Count == 0 && now.Count == old.Count;
        if (by == null) return same ? old : now;
        if (!sorted) return Sort(now, by, descending);
        if (same) return old;
        fresh = Sort(fresh, by, descending);
        var all = new List<FileEntry>(now.Count);
        int next = 0;
        foreach (var o in kept)
        {
            if (o == null) continue;
            while (next < fresh.Count && Compare(fresh[next], o, by, descending) < 0) all.Add(fresh[next++]);
            all.Add(o);
        }
        while (next < fresh.Count) all.Add(fresh[next++]);
        return all;
    }

    /// <summary>Sens de départ quand on choisit un critère : les plus récents et les plus gros d'abord.</summary>
    public static bool StartsDescending(string by) => IsTime(by) || by == Size;
}

/// <summary>Où est chaque élément dans la grille ou la liste (calcul pur : seuls les éléments visibles sont dessinés).</summary>
public readonly record struct FileLayout(bool Grid, double Width, int Count, double CellW, double CellH, double Pad)
{
    public int Columns => Grid ? Math.Max(1, (int)((Width - 2 * Pad) / CellW)) : 1;
    public int Rows => Count == 0 ? 0 : (Count + Columns - 1) / Columns;
    public double Height => Rows * CellH + 2 * Pad;
    /// <summary>Les colonnes se partagent toute la largeur.</summary>
    public double RealW => Math.Max(1, (Width - 2 * Pad) / Columns);

    public Rect Cell(int i) => new(Pad + i % Columns * RealW, Pad + i / Columns * CellH, RealW, CellH);

    public int IndexAt(double x, double y)
    {
        if (x < Pad || y < Pad || x >= Width - Pad) return -1;
        int col = Math.Min(Columns - 1, (int)((x - Pad) / RealW)), row = (int)((y - Pad) / CellH);
        int i = row * Columns + col;
        return i >= 0 && i < Count ? i : -1;
    }

    /// <summary>Les éléments visibles entre deux hauteurs : premier et dernier + 1.</summary>
    public (int first, int end) Range(double top, double bottom)
    {
        if (Count == 0 || bottom <= top) return (0, 0);
        int a = Math.Max(0, (int)((top - Pad) / CellH)), b = Math.Max(0, (int)Math.Ceiling((bottom - Pad) / CellH));
        return (Math.Min(Count, a * Columns), Math.Min(Count, b * Columns));
    }

    /// <summary>Les éléments touchés par le cadre de sélection.</summary>
    public IEnumerable<int> Inside(Rect r)
    {
        var (first, end) = Range(r.Top, r.Bottom);
        for (int i = first; i < end; i++)
        {
            var c = Cell(i);
            c.Inflate(-4, -2); // l'espace entre deux éléments ne compte pas
            if (c.Left < r.Right && c.Right > r.Left && c.Top < r.Bottom && c.Bottom > r.Top) yield return i;
        }
    }

    /// <summary>L'élément atteint en se déplaçant de (dx, dy) cases ; reste sur place au bord.</summary>
    public int Step(int from, int dx, int dy)
    {
        if (Count == 0) return -1;
        if (from < 0) return 0;
        if (!Grid) { dy += dx; dx = 0; if (dy == 0) return from; }
        if (dx != 0) return Math.Clamp(from + dx, 0, Count - 1);
        int to = from + dy * Columns;
        if (to < 0) return dy == -1 ? from : from % Columns;
        if (to < Count) return to;
        // Dernière ligne incomplète : le dernier élément, si on n'y est pas déjà
        return from / Columns == (Count - 1) / Columns ? from : Count - 1;
    }
}

/// <summary>Les règles de sélection (clic, Ctrl, Maj), comme dans Windows.</summary>
public sealed class FileSelection
{
    public IReadOnlyList<FileEntry> Items { get; private set; } = Array.Empty<FileEntry>();
    /// <summary>L'élément « courant » (clavier) et celui d'où part une sélection avec Maj.</summary>
    public int Focus { get; private set; } = -1;
    public int Anchor { get; private set; } = -1;

    /// <summary>Nouvelle liste : l'élément courant est retrouvé s'il y est encore.</summary>
    public void Reset(IReadOnlyList<FileEntry> items)
    {
        var focus = Focus >= 0 && Focus < Items.Count ? Items[Focus] : null;
        int old = Focus;
        Items = items;
        int at = focus == null ? -1 : IndexOf(focus.Name, focus.Path);
        // Élément supprimé : le clavier reprend à la même place
        Focus = Anchor = at >= 0 ? at : focus == null || items.Count == 0 ? -1 : Math.Min(old, items.Count - 1);
    }

    private int IndexOf(string name, string path)
    {
        for (int i = 0; i < Items.Count; i++) if (Items[i].Name == name && Items[i].Path == path) return i;
        return -1;
    }

    public void Only(int i) { foreach (var e in Items) e.Selected = false; if (Ok(i)) Items[i].Selected = true; Focus = Anchor = i; }
    public void Clear() { foreach (var e in Items) e.Selected = false; }
    public void All() { foreach (var e in Items) e.Selected = true; if (Focus < 0 && Items.Count > 0) Focus = Anchor = 0; }
    private bool Ok(int i) => i >= 0 && i < Items.Count;

    public void Click(int i, bool ctrl, bool shift)
    {
        if (!Ok(i)) { if (!ctrl && !shift) Clear(); return; }
        if (shift)
        {
            int a = Ok(Anchor) ? Anchor : i;
            if (!ctrl) Clear();
            for (int k = Math.Min(a, i); k <= Math.Max(a, i); k++) Items[k].Selected = true;
            (Anchor, Focus) = (a, i);
        }
        else if (ctrl) { Items[i].Selected = !Items[i].Selected; Focus = Anchor = i; }
        else Only(i);
    }

    /// <summary>Cadre de sélection : ce qui était choisi au départ, plus (ou moins, si déjà choisi) ce qu'il touche.</summary>
    public void Band(ISet<FileEntry> before, IEnumerable<int> inside)
    {
        var touched = inside.ToHashSet();
        for (int i = 0; i < Items.Count; i++) Items[i].Selected = before.Contains(Items[i]) ^ touched.Contains(i);
    }

    public List<FileEntry> Selected() => Items.Where(e => e.Selected).ToList();

    /// <summary>Taper des lettres va au prochain nom qui commence ainsi (la même lettre répétée passe au suivant).</summary>
    public int Find(string typed)
    {
        if (typed.Length == 0 || Items.Count == 0) return -1;
        bool same = typed.All(c => char.ToLowerInvariant(c) == char.ToLowerInvariant(typed[0]));
        string q = same ? typed[..1] : typed;
        int start = Math.Max(0, Focus) + (same ? 1 : 0);
        for (int k = 0; k < Items.Count; k++)
        {
            int i = (start + k) % Items.Count;
            if (Items[i].Label.StartsWith(q, StringComparison.CurrentCultureIgnoreCase)) return i;
        }
        return -1;
    }
}

/// <summary>Précédent / suivant d'un onglet.</summary>
public sealed class FileHistory
{
    private readonly List<string> _paths = new();
    private int _at = -1;
    public string Current => _at >= 0 ? _paths[_at] : "";
    public bool CanBack => _at > 0;
    public bool CanForward => _at < _paths.Count - 1;

    public void Go(string path)
    {
        if (_at >= 0 && string.Equals(_paths[_at], path, StringComparison.OrdinalIgnoreCase)) return;
        _paths.RemoveRange(_at + 1, _paths.Count - _at - 1);
        _paths.Add(path);
        if (_paths.Count > 100) _paths.RemoveAt(0);
        _at = _paths.Count - 1;
    }

    public string Back() { if (CanBack) _at--; return Current; }
    public string Forward() { if (CanForward) _at++; return Current; }
}

/// <summary>Une action de l'explorateur qu'on peut défaire.</summary>
public enum UndoKind { Copy, Move, Rename, New, Delete }

/// <param name="From">Où c'était (vide pour une copie ou un nouveau dossier).</param>
/// <param name="To">Où c'est maintenant (pour une suppression : la place dans la corbeille).</param>
public readonly record struct UndoItem(string From, string To);

public sealed record UndoStep(UndoKind Kind, IReadOnlyList<UndoItem> Items);

/// <summary>Règles pures de l'explorateur : noms, chemins, glisser-déposer, annulation, textes.</summary>
public static class FileRules
{
    // ------------------------------------------------------------ noms

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>Ce qui ne va pas dans un nom (texte à traduire), ou null s'il convient.</summary>
    public static string? NameProblem(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Le nom ne peut pas être vide.";
        if (name.IndexOfAny(new[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' }) >= 0 || name.Any(char.IsControl)) return "Un nom ne peut pas contenir \\ / : * ? \" < > |";
        if (name.EndsWith('.') || name.EndsWith(' ')) return "Un nom ne peut pas finir par un point ou une espace.";
        if (name.Length > 255) return "Ce nom est trop long.";
        return Reserved.Contains(name.Split('.')[0].TrimEnd()) ? "Windows garde ce nom pour lui : choisis-en un autre." : null;
    }

    /// <summary>En renommant, seul le nom est sélectionné, pas l'extension.</summary>
    public static int BaseLength(string name, bool folder)
    {
        int dot = folder ? -1 : name.LastIndexOf('.');
        return dot > 0 ? dot : name.Length;
    }

    /// <summary>« Nouveau dossier », puis « Nouveau dossier (2) »…</summary>
    /// <summary>Un nom de type (« Document texte ») sans les signes qu'un nom de fichier refuse.</summary>
    public static string SafeName(string name) => string.Concat(name.Select(c => c is '\\' or '/' or ':' or '*' or '?' or '"' or '<' or '>' or '|' || char.IsControl(c) ? ' ' : c)).Trim();

    public static string FreeName(string name, Func<string, bool> taken)
    {
        if (!taken(name)) return name;
        for (int i = 2; ; i++) if (!taken($"{name} ({i})")) return $"{name} ({i})";
    }

    // ------------------------------------------------------------ chemins

    /// <summary>Sans barre à la fin, sauf la racine d'un disque (« C:\ »).</summary>
    public static string Clean(string path)
    {
        path = path.Trim().Trim('"').Replace('/', '\\');
        if (path.Length == 2 && path[1] == ':') return path + "\\";
        while (path.Length > 3 && path.EndsWith('\\')) path = path[..^1];
        return path;
    }

    public static bool Same(string a, string b) => string.Equals(Clean(a), Clean(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>Le dossier au-dessus ; « » (l'accueil) au-dessus d'un disque ou d'un partage réseau.</summary>
    public static string Parent(string path) => path.Length == 0 ? "" : Path.GetDirectoryName(Clean(path)) ?? "";

    public static bool IsInside(string path, string folder)
    {
        path = Clean(path); folder = Clean(folder);
        return path.Length > folder.Length && path.StartsWith(folder.EndsWith('\\') ? folder : folder + "\\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Le chemin, morceau par morceau, pour la barre d'adresse : (nom, chemin jusque-là).</summary>
    public static List<(string name, string path)> Crumbs(string path)
    {
        var list = new List<(string, string)>();
        for (path = path.Length == 0 ? "" : Clean(path); path.Length > 0; path = Parent(path))
        {
            string name = Path.GetFileName(path);
            list.Insert(0, (name.Length > 0 ? name : path.TrimEnd('\\'), path));
        }
        return list;
    }

    // ------------------------------------------------------------ glisser-déposer

    public enum Drop { None, Copy, Move }

    /// <summary>
    /// Ce que fait un dépôt dans un dossier, comme dans Windows : déplacer sur le même disque, copier vers un autre ;
    /// Ctrl copie, Maj déplace. Rien si ça ne changerait rien, ou si on dépose un dossier dans lui-même.
    /// </summary>
    public static Drop DropEffect(IReadOnlyList<string> sources, string target, bool ctrl, bool shift)
    {
        if (target.Length == 0 || sources.Count == 0) return Drop.None;
        if (sources.Any(s => Same(s, target) || IsInside(target, s))) return Drop.None;
        if (ctrl) return Drop.Copy;
        if (sources.All(s => Same(Parent(s), target))) return Drop.None; // déjà là
        if (shift) return Drop.Move;
        return sources.All(s => string.Equals(Path.GetPathRoot(s), Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase)) ? Drop.Move : Drop.Copy;
    }

    // ------------------------------------------------------------ annulation

    /// <summary>Une chose faite par Windows : d'où, vers où, et si le nom d'arrivée existait déjà avant.</summary>
    public readonly record struct Done(string From, string To, bool Existed);

    /// <summary>
    /// Ce qu'on pourra défaire. Un élément qui a remplacé un fichier ou s'est fondu dans un dossier déjà là n'en fait pas
    /// partie : le défaire emporterait aussi ce qui s'y trouvait avant.
    /// </summary>
    public static UndoStep? Plan(UndoKind kind, IEnumerable<Done> done)
    {
        var items = done.Where(d => d.To.Length > 0 && !d.Existed && !(kind == UndoKind.Rename && d.From == d.To))
            .Select(d => new UndoItem(kind is UndoKind.Copy or UndoKind.New ? "" : d.From, d.To)).ToList();
        return items.Count == 0 ? null : new UndoStep(kind, items);
    }

    // ------------------------------------------------------------ textes

    public static string SizeText(long bytes)
    {
        if (bytes < 1024) return T("{0} o", bytes);
        double v = bytes / 1024.0;
        foreach (var unit in new[] { "{0} Ko", "{0} Mo", "{0} Go" })
        {
            if (v < 1000) return T(unit, Short(v));
            v /= 1024;
        }
        return T("{0} To", Short(v));
        static string Short(double v) => v.ToString(v < 10 ? "0.#" : "0", L.Culture);
    }

    public static string DateText(DateTime d, DateTime now)
    {
        if (d.Year < 1990) return "";
        if (d.Date == now.Date) return T("Aujourd'hui, {0}", d.ToString("t", L.Culture));
        if (d.Date == now.Date.AddDays(-1)) return T("Hier, {0}", d.ToString("t", L.Culture));
        return d.ToString("d MMM yyyy", L.Culture);
    }

    public static string CountText(int n) => n == 0 ? T("Aucun élément") : n == 1 ? T("1 élément") : T("{0} éléments", n.ToString("N0", L.Culture));

    /// <summary>« 1920 × 1080 · 3:05 » : ce qui est connu d'une image, d'une vidéo ou d'un son (durée en 100 ns, comme Windows).</summary>
    public static string MediaText(uint w, uint h, ulong ticks)
    {
        string size = w > 0 && h > 0 ? $"{w} × {h}" : "";
        if (ticks == 0) return size;
        long s = (long)Math.Round(ticks / 10_000_000.0);
        string time = s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}";
        return Join(size, time);
    }

    /// <summary>Les morceaux qui disent quelque chose, séparés par un point.</summary>
    public static string Join(params string?[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrEmpty(p)));

    /// <summary>Recherche : tous les mots, dans n'importe quel ordre, sans tenir compte des accents ni des majuscules.</summary>
    public static bool Matches(string name, string[] words)
    {
        foreach (var w in words)
            if (L.Culture.CompareInfo.IndexOf(name, w, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) < 0) return false;
        return true;
    }

    // ------------------------------------------------------------ aperçu

    private static readonly HashSet<string> Texts = new()
    {
        ".txt", ".md", ".log", ".json", ".xml", ".csv", ".ini", ".cfg", ".yml", ".yaml", ".cs", ".js", ".ts", ".css", ".html", ".htm", ".py", ".ps1", ".bat", ".cmd",
        ".sh", ".c", ".cpp", ".h", ".java", ".rs", ".go", ".php", ".sql", ".lua", ".srt", ".toml", ".xaml", ".reg", ".inf",
    };
    private static readonly HashSet<string> Images = new() { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".tif", ".tiff", ".ico", ".webp", ".heic", ".jfif" };
    private static readonly HashSet<string> Medias = new() { ".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv", ".webm", ".mp3", ".wav", ".m4a", ".aac", ".flac", ".wma" };
    private static readonly HashSet<string> Sounds = new() { ".mp3", ".wav", ".m4a", ".aac", ".flac", ".wma" };

    public static bool IsText(string ext) => Texts.Contains(ext);
    public static bool IsImage(string ext) => Images.Contains(ext);
    public static bool IsMedia(string ext) => Medias.Contains(ext);
    public static bool IsSound(string ext) => Sounds.Contains(ext);
}

/// <summary>Les réglages de l'explorateur (sur ce PC seulement : jamais dans un style exporté).</summary>
public sealed class FilesSettings
{
    /// <summary>Favoris : « known:Desktop »… ou un chemin. null = ceux de départ.</summary>
    public List<string>? Favorites { get; set; }
    /// <summary>Présentation choisie dossier par dossier : « grid|name|0 » (mode, tri, sens).</summary>
    public Dictionary<string, string> Views { get; set; } = new();
    /// <summary>La présentation des dossiers sans choix particulier (même écriture) ; null = grille, par nom.</summary>
    public string? Everywhere { get; set; }
    public bool Preview { get; set; } = true;
    public bool ShowHidden { get; set; }
    /// <summary>« Plus d'infos » : type, taille, dates, dimensions… sous chaque nom.</summary>
    public bool Details { get; set; }
    /// <summary>Taille des vignettes de la grille.</summary>
    public double Icon { get; set; } = 96;
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }

    public static readonly string[] DefaultFavorites = { "known:Desktop", "known:Downloads", "known:Documents", "known:Pictures", "known:Music", "known:Videos" };
    private const int MaxViews = 300;

    public (bool grid, string sort, bool desc) ViewOf(string path) =>
        Views.TryGetValue(path.ToLowerInvariant(), out var v) && Parse(v) is { } own ? own : (path.Length > 0 ? Parse(Everywhere) : null) /* l'accueil reste une grille */ ?? (true, FileSort.Name, false);

    private static (bool, string, bool)? Parse(string? v) => v?.Split('|') is not { Length: 3 } p ? null
        : (p[0] != "list", p[1] is FileSort.Date or FileSort.Created or FileSort.Type or FileSort.Size ? p[1] : FileSort.Name, p[2] == "1");

    private static string Write(bool grid, string sort, bool desc) => $"{(grid ? "grid" : "list")}|{sort}|{(desc ? 1 : 0)}";

    public void Remember(string path, bool grid, string sort, bool desc)
    {
        string key = path.ToLowerInvariant();
        Views.Remove(key);
        if (ViewOf(path) == (grid, sort, desc)) return; // comme les autres dossiers : rien à retenir
        Views[key] = Write(grid, sort, desc);
        while (Views.Count > MaxViews) Views.Remove(Views.Keys.First());
    }

    /// <summary>Cette présentation pour tous les dossiers : les choix faits dossier par dossier sont oubliés.</summary>
    public void UseEverywhere(bool grid, string sort, bool desc) { Views.Clear(); Everywhere = Write(grid, sort, desc); }
}
