namespace Nacre.Services;

/// <summary>Un élément de la barre : sa place est donnée par son ancre, son écart avant lui et sa largeur, en cases entières.</summary>
public sealed class BarItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    /// <summary>Un des types de <see cref="BarTypes"/>.</summary>
    public string Type { get; set; } = "";
    /// <summary>left, center ou right.</summary>
    public string Anchor { get; set; } = "center";
    /// <summary>Cases vides juste avant l'élément (après l'élément précédent de la même ancre).</summary>
    public int Gap { get; set; }
    /// <summary>Largeur en cases. Ignorée pour les éléments à largeur variable (pinned, running) et flex.</summary>
    public int Span { get; set; }
    /// <summary>Réglages propres à l'élément (pour un mini-widget : « kind » = son type).</summary>
    public Dictionary<string, string> Data { get; set; } = new();
}

/// <summary>Types d'éléments de la barre.</summary>
public static class BarTypes
{
    public const string Apps = "apps", Search = "search", Pinned = "pinned", Running = "running", Clock = "clock",
        Tray = "tray", Lang = "lang", Network = "network", Sound = "sound", Bell = "bell", Bin = "bin",
        Power = "power", ShowDesktop = "showdesktop", Overview = "overview", Desktops = "desktops", Separator = "separator", Flex = "flex", Widget = "widget";

    public static readonly string[] All =
    {
        Apps, Search, Overview, Desktops, Pinned, Running, Clock, Tray, Lang, Network, Sound, Bell, Bin, Power, ShowDesktop, Separator, Flex, Widget
    };

    /// <summary>Un seul exemplaire par barre, sauf séparateur, espace flexible et mini-widget.</summary>
    public static bool IsUnique(string type) => type is not (Separator or Flex or Widget);

    /// <summary>Largeur par défaut en cases (0 = variable ou sans largeur).</summary>
    public static int DefaultSpan(string type) => type switch
    {
        Separator => 1,
        Desktops => 3,
        Clock => 4,
        Widget => 5,
        Flex or Pinned or Running => 0,
        _ => 2,
    };
}

/// <summary>Disposition par défaut et nettoyage d'une disposition enregistrée.</summary>
public static class BarLayout
{
    private static BarItem Make(string type, string anchor, string? kind = null)
    {
        var item = new BarItem { Type = type, Anchor = anchor, Span = BarTypes.DefaultSpan(type) };
        if (kind != null) item.Data["kind"] = kind;
        return item;
    }

    /// <summary>Gauche : météo. Centre : applis, recherche, vue d'ensemble, épinglées, ouvertes. Droite : zone de notification, heure…</summary>
    public static List<BarItem> Default() => new()
    {
        Make(BarTypes.Widget, "left", "weather"),
        Make(BarTypes.Apps, "center"),
        Make(BarTypes.Search, "center"),
        Make(BarTypes.Overview, "center"),
        Make(BarTypes.Desktops, "center"),
        Make(BarTypes.Pinned, "center"),
        Make(BarTypes.Running, "center"),
        Make(BarTypes.Tray, "right"),
        Make(BarTypes.Lang, "right"),
        Make(BarTypes.Network, "right"),
        Make(BarTypes.Sound, "right"),
        Make(BarTypes.Clock, "right"),
        Make(BarTypes.Bell, "right"),
        Make(BarTypes.ShowDesktop, "right"),
    };

    /// <summary>Plafonds : éléments en tout, mini-widgets, séparateurs et espaces flexibles (les surplus sont retirés).</summary>
    public const int MaxItems = 48, MaxWidgets = 8, MaxFillers = 8;

    /// <summary>
    /// Rend une disposition utilisable : types ou ancres inconnus corrigés, écarts et largeurs bornés, doublons
    /// d'éléments uniques retirés, nombre d'éléments plafonné. Null donne la disposition par défaut ; on garde toujours un accès aux applis.
    /// </summary>
    public static List<BarItem> Sanitize(List<BarItem>? items)
    {
        if (items == null) return Default();
        var result = new List<BarItem>();
        var seenTypes = new HashSet<string>();
        var seenIds = new HashSet<string>();
        int widgets = 0, fillers = 0;
        foreach (var src in items)
        {
            if (src == null) continue;
            var type = (src.Type ?? "").Trim().ToLowerInvariant();
            if (!BarTypes.All.Contains(type)) continue;
            if (BarTypes.IsUnique(type) && seenTypes.Contains(type)) continue;
            if (result.Count >= MaxItems) continue;
            if (type == BarTypes.Widget && widgets >= MaxWidgets) continue;
            if (type is BarTypes.Separator or BarTypes.Flex && fillers >= MaxFillers) continue;
            if (BarTypes.IsUnique(type)) seenTypes.Add(type);
            if (type == BarTypes.Widget) widgets++;
            else if (type is BarTypes.Separator or BarTypes.Flex) fillers++;

            var anchor = (src.Anchor ?? "").Trim().ToLowerInvariant();
            if (anchor is not ("left" or "center" or "right")) anchor = "center";

            var id = string.IsNullOrWhiteSpace(src.Id) || !seenIds.Add(src.Id) ? "" : src.Id;
            if (id == "") { do id = Guid.NewGuid().ToString("N")[..10]; while (!seenIds.Add(id)); }

            int span = type switch
            {
                BarTypes.Widget => Math.Clamp(src.Span, 3, 8),
                BarTypes.Flex or BarTypes.Pinned or BarTypes.Running => 0,
                _ => src.Span < 1 ? BarTypes.DefaultSpan(type) : Math.Min(src.Span, 12),
            };
            result.Add(new BarItem
            {
                Id = id, Type = type, Anchor = anchor,
                Gap = Math.Clamp(src.Gap, 0, 40), Span = span,
                Data = src.Data == null ? new() : new Dictionary<string, string>(src.Data),
            });
        }
        if (!result.Any(i => i.Type == BarTypes.Apps))
        {
            if (result.Count >= MaxItems) result.RemoveAt(result.Count - 1);
            var apps = Make(BarTypes.Apps, "center");
            int firstCenter = result.FindIndex(i => i.Anchor == "center");
            result.Insert(firstCenter >= 0 ? firstCenter : result.Count, apps);
        }
        return result;
    }
}

/// <summary>Une place calculée : case de départ et largeur (en cases) d'un élément.</summary>
public readonly record struct BarPlace(string Id, int Start, int Span);

/// <summary>
/// Résultat du calcul : les places, le nombre de fenêtres ouvertes affichées (les autres vont derrière « plus »)
/// et l'échelle (&lt; 1 si même ainsi la barre déborde : les places sont alors calculées sur plus de cases que l'écran).
/// </summary>
public sealed record BarArrangement(IReadOnlyList<BarPlace> Places, int RunningShown, double Scale);

/// <summary>Calcul pur de la grille invisible de la barre.</summary>
public static class BarGrid
{
    /// <summary>
    /// Les éléments flex ont une place de largeur 0 (leur position seulement). <paramref name="cellsPerWindow"/> : largeur
    /// d'une fenêtre ouverte (2 cases en icône seule, plus avec son nom) ; spanOf(running) en est un multiple.
    /// </summary>
    public static BarArrangement Arrange(IReadOnlyList<BarItem> items, Func<BarItem, int> spanOf, int totalCells, int cellsPerWindow = 2)
    {
        int per = Math.Max(1, cellsPerWindow);
        var run = items.FirstOrDefault(i => i.Type == BarTypes.Running);
        int count = run == null ? 0 : Math.Max(0, spanOf(run) / per);
        int shown = count;

        int Span(BarItem i) =>
            i.Type == BarTypes.Flex ? 0
            : i == run && shown < count ? shown * per + 1   // + 1 case pour le bouton « plus »
            : Math.Max(0, spanOf(i));
        int Width(BarItem i) => i.Type == BarTypes.Flex ? 0 : Math.Max(0, i.Gap) + Span(i);
        int Sum(List<BarItem> g) => g.Sum(Width);

        var left = items.Where(i => i.Anchor == "left").ToList();
        var center = items.Where(i => i.Anchor == "center").ToList();
        var right = items.Where(i => i.Anchor == "right").ToList();
        int Total() => Sum(left) + Sum(center) + Sum(right);

        while (Total() > totalCells && shown > 1) shown--;

        int sum = Total();
        double scale = 1;
        int t = totalCells;
        if (sum > totalCells && sum > 0) { scale = totalCells / (double)sum; t = sum; }

        int wL = Sum(left), wC = Sum(center), wR = Sum(right);
        int free = t - wL - wC - wR;
        int pad = free >= 2 ? 1 : 0;
        int lo = wL + (wL > 0 ? pad : 0);
        int hi = t - wR - (wR > 0 ? pad : 0) - wC;
        int cs = Math.Max(lo, Math.Min(hi, (t - wC) / 2));
        bool cFull = center.Any(i => i.Type != BarTypes.Flex && Span(i) + i.Gap > 0);

        var places = new List<BarPlace>();
        int Stack(List<BarItem> g, int pos)
        {
            foreach (var i in g)
            {
                if (i.Type == BarTypes.Flex) { places.Add(new BarPlace(i.Id, pos, 0)); continue; }
                int start = pos + Math.Max(0, i.Gap), span = Span(i);
                places.Add(new BarPlace(i.Id, start, span));
                pos = start + span;
            }
            return pos;
        }

        // Gauche : ce qui suit un espace flexible est collé au centre
        int flexL = left.FindIndex(i => i.Type == BarTypes.Flex);
        int flexR = right.FindIndex(i => i.Type == BarTypes.Flex);
        // Sans centre, deux espaces flexibles (gauche et droite) se partagent le vide à parts égales : jamais de chevauchement
        int mid = (wL + (t - wR)) / 2;
        bool shared = !cFull && flexL >= 0 && flexR >= 0;
        if (flexL < 0) Stack(left, 0);
        else
        {
            int e1 = Stack(left.Take(flexL + 1).ToList(), 0);
            var after = left.Skip(flexL + 1).ToList();
            int limit = cFull ? cs - pad : shared ? mid : (wR > 0 ? t - wR - pad : t);
            Stack(after, Math.Max(e1, limit - Sum(after)));
        }

        Stack(center, cs);

        // Droite : ce qui précède un espace flexible est collé au centre
        if (flexR < 0) Stack(right, t - wR);
        else
        {
            var before = right.Take(flexR + 1).ToList();
            var after = right.Skip(flexR + 1).ToList();
            int wa = Sum(after), wb = Sum(before);
            int centerEnd = cFull ? cs + wC + pad : shared ? mid : (wL > 0 ? wL + pad : 0);
            int beforeStart = Math.Max(0, Math.Min(centerEnd, t - wa - wb));
            Stack(before, beforeStart);
            Stack(after, t - wa);
        }

        return new BarArrangement(places, shown, scale);
    }

    /// <summary>
    /// Où tombe un élément déposé sur la case <paramref name="cell"/> : l'ancre (tiers gauche, milieu, tiers droit),
    /// son rang dans cette ancre, l'écart avant lui, et la variation d'écart de l'élément suivant pour qu'il reste
    /// exactement à sa place (nombre négatif ou nul).
    /// </summary>
    public static (string anchor, int index, int gap, int nextGapDelta) DropAt(
        IReadOnlyList<BarItem> items, string movingId, int cell, Func<BarItem, int> spanOf, int totalCells, int cellsPerWindow = 2)
    {
        var moving = items.FirstOrDefault(i => i.Id == movingId);
        var others = items.Where(i => i.Id != movingId).ToList();
        var arr = Arrange(others, spanOf, totalCells, cellsPerWindow);
        var at = arr.Places.ToDictionary(p => p.Id);

        string anchor = cell < totalCells / 3.0 ? "left" : cell >= totalCells * 2 / 3.0 ? "right" : "center";
        var group = others.Where(i => i.Anchor == anchor).ToList();

        int index = group.Count(i => at[i.Id].Start < cell);
        int prevEnd;
        if (index > 0) { var p = at[group[index - 1].Id]; prevEnd = p.Start + p.Span; }
        else if (group.Count > 0) prevEnd = at[group[0].Id].Start - group[0].Gap;
        else prevEnd = anchor == "left" ? 0 : cell;
        int gap = Math.Max(0, cell - prevEnd);
        int start = prevEnd + gap;   // le dépôt dans l'élément précédent est repoussé juste après lui

        int delta = 0;
        if (index < group.Count && moving != null)
        {
            var next = group[index];
            int newGap = Math.Max(0, at[next.Id].Start - (start + Math.Max(0, spanOf(moving))));
            delta = newGap - next.Gap;
        }
        return (anchor, index, gap, delta);
    }

    /// <summary>
    /// Applique un dépôt calculé par <see cref="DropAt"/> : l'élément quitte sa place (s'il était déjà dans la liste),
    /// prend l'ancre et l'écart donnés et se range à son rang dans l'ancre ; l'élément qui le suit voit son écart corrigé
    /// pour rester où il était.
    /// </summary>
    public static void ApplyDrop(List<BarItem> items, BarItem moving, (string anchor, int index, int gap, int nextGapDelta) drop)
    {
        items.Remove(moving);
        var group = items.Where(i => i.Anchor == drop.anchor).ToList();
        moving.Anchor = drop.anchor;
        moving.Gap = Math.Max(0, drop.gap);
        int index = Math.Clamp(drop.index, 0, group.Count);
        if (index < group.Count)
        {
            var next = group[index];
            next.Gap = Math.Max(0, next.Gap + drop.nextGapDelta);
            items.Insert(items.IndexOf(next), moving);
        }
        else if (group.Count > 0) items.Insert(items.IndexOf(group[^1]) + 1, moving);
        else items.Add(moving);
    }

    /// <summary>
    /// Retire un élément : le trou se referme (l'élément suivant de la même ancre garde son propre écart et vient se coller
    /// à la place de celui qui part). Le bouton des applis reste toujours. Renvoie false si rien n'a été retiré.
    /// </summary>
    public static bool Remove(List<BarItem> items, BarItem item)
    {
        if (item.Type == BarTypes.Apps) return false;
        return items.Remove(item);
    }

    /// <summary>
    /// Change la largeur d'un élément ; l'élément qui le suit dans la même ancre prend ou rend la différence sur son écart
    /// (tant qu'il le peut) pour ne pas bouger.
    /// </summary>
    public static void Resize(List<BarItem> items, BarItem item, int span)
    {
        int delta = span - item.Span;
        item.Span = span;
        var next = items.SkipWhile(i => i != item).Skip(1).FirstOrDefault(i => i.Anchor == item.Anchor);
        if (next != null) next.Gap = Math.Max(0, next.Gap - delta);
    }
}
