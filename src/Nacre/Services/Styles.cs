using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Nacre.Services;

/// <summary>Ce qu'un style change quand on l'applique.</summary>
public enum StyleScope
{
    /// <summary>Tout (styles enregistrés ou importés).</summary>
    All,
    /// <summary>Le look seulement : couleurs, matière, formes, police, horloge, fond, mouvements (une ambiance).</summary>
    Look,
    /// <summary>Le dock ou la barre seulement : forme, taille, éléments (une disposition).</summary>
    Layout,
}

/// <summary>
/// Un style : l'apparence (thème, dock ou barre) et la disposition de la barre, sous un nom.
/// Jamais de donnée personnelle : voir <see cref="Styles"/>.
/// </summary>
public sealed class NacreStyle
{
    public string Name { get; set; } = "";
    public int Version { get; set; } = 1;
    public ThemeSettings Theme { get; set; } = new();
    /// <summary>Disposition de la barre ; null = le style ne touche pas à la disposition.</summary>
    public List<BarItem>? BarItems { get; set; }
    /// <summary>Jamais enregistré : seuls les styles de Nacre (ambiances, dispositions) ne changent qu'une partie.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public StyleScope Scope { get; init; }
}

/// <summary>
/// Styles tout prêts, styles perso et partage en fichier <c>.nacre-style</c> (JSON).
/// Un style ne garde que l'apparence et la disposition : aucun réglage de <see cref="Settings"/> hors du thème
/// (clé et compte Steam, fond d'écran, notifications, étagère…), seulement « kind » dans les données des mini-widgets
/// (pas de texte de note, de ville, de clé d'IA…), et pas les réglages de comportement de <see cref="NotStyle"/>.
/// </summary>
public static class Styles
{
    public const string Extension = ".nacre-style";
    /// <summary>Taille maximale d'un fichier de style lu à l'import (1 Mo).</summary>
    public const long MaxFileBytes = 1024 * 1024;

    /// <summary>
    /// Réglages du thème qui ne sont pas de l'apparence mais des choix de l'utilisateur (ce que montre l'île,
    /// les notifications) : ni écrits dans un style, ni lus, ni changés quand on en applique un.
    /// </summary>
    public static readonly IReadOnlySet<string> NotStyle = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        nameof(ThemeSettings.IslandEnabled), nameof(ThemeSettings.IslandMusic), nameof(ThemeSettings.IslandShelf),
        nameof(ThemeSettings.IslandApps), nameof(ThemeSettings.IslandZone),
        nameof(ThemeSettings.NotifBell), nameof(ThemeSettings.NotifToasts),
        nameof(ThemeSettings.ClockFormat), nameof(ThemeSettings.ClockDate), nameof(ThemeSettings.AutoHideDock),
        nameof(ThemeSettings.AutoHideCorners), nameof(ThemeSettings.DockPreviews), nameof(ThemeSettings.DockReveal),
        nameof(ThemeSettings.BarAutoHide), nameof(ThemeSettings.KeepWallpaper), nameof(ThemeSettings.KeepBackdrop),
        nameof(ThemeSettings.AltTab), nameof(ThemeSettings.Overview), nameof(ThemeSettings.OverviewButton),
        nameof(ThemeSettings.Desktops), nameof(ThemeSettings.DesktopsButton),
        nameof(ThemeSettings.Snap), nameof(ThemeSettings.SnapLayout), nameof(ThemeSettings.SnapKeys),
        nameof(ThemeSettings.WindowBorder), nameof(ThemeSettings.WindowCorners),
        nameof(ThemeSettings.WindowAnimations), nameof(ThemeSettings.WindowOpenStyle), nameof(ThemeSettings.WindowMinimizeStyle),
        nameof(ThemeSettings.WindowPlaceAnimation),
        nameof(ThemeSettings.VolumeOsd), nameof(ThemeSettings.BrightnessKeys), nameof(ThemeSettings.CaptureTool),
        nameof(ThemeSettings.ClipboardHistory), nameof(ThemeSettings.FileExplorer), nameof(ThemeSettings.Menus),
    };

    /// <summary>
    /// Réglages du dock et de la barre : une disposition ne change qu'eux, une ambiance change tous les autres
    /// (sauf <see cref="NotStyle"/> et le réglage « Animations », un choix de confort de l'utilisateur).
    /// </summary>
    public static readonly IReadOnlySet<string> LayoutProps = new HashSet<string>
    {
        nameof(ThemeSettings.DockIcon), nameof(ThemeSettings.Magnify),
        nameof(ThemeSettings.BarMode), nameof(ThemeSettings.BarPosition), nameof(ThemeSettings.BarHeight), nameof(ThemeSettings.BarShape),
        nameof(ThemeSettings.BarMargin), nameof(ThemeSettings.BarWidth), nameof(ThemeSettings.BarLabels), nameof(ThemeSettings.BarGroupWindows),
        nameof(ThemeSettings.BarOpacity), nameof(ThemeSettings.BarTint), nameof(ThemeSettings.BarBorder), nameof(ThemeSettings.BarIcon),
    };

    /// <summary>Le style touche-t-il à ce réglage ?</summary>
    private static bool Touches(StyleScope scope, string prop) => !NotStyle.Contains(prop) && scope switch
    {
        StyleScope.Look => !LayoutProps.Contains(prop) && prop != nameof(ThemeSettings.Animations),
        StyleScope.Layout => LayoutProps.Contains(prop),
        _ => true,
    };

    private static readonly PropertyInfo[] ThemeProps = typeof(ThemeSettings)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanRead && p.CanWrite && !NotStyle.Contains(p.Name)).ToArray();

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // accents lisibles dans le fichier
    };

    private static readonly JsonSerializerOptions ReadItem = new() { PropertyNameCaseInsensitive = true };

    // ------------------------------------------------------------ styles tout prêts

    /// <summary>Dispositions toutes prêtes : le dock, ou une barre et ses éléments. Elles gardent le look en cours.</summary>
    public static IReadOnlyList<NacreStyle> BuiltIn { get; } = MakeBuiltIn();

    /// <summary>
    /// Les ambiances : un look complet chacune (couleurs, matière, formes, police, horloge, fond, mouvements).
    /// Elles gardent le dock ou la barre en cours. Pour en ajouter une : une entrée ici, et son fond dans <see cref="Backdrops"/>.
    /// </summary>
    public static IReadOnlyList<NacreStyle> Ambiances { get; } = new NacreStyle[]
    {
        new() { Name = "Nacre", Scope = StyleScope.Look, Theme = new() { Backdrop = "nacre" } },
        new()
        {
            Name = "Aurore", Scope = StyleScope.Look, Theme = new()
            {
                Accent = "#A56BFA", Blur = 46, Clarity = 0.6, Darkness = 0.14, ColorTint = 0.3, Rim = 0.8, Roundness = 1.4, Shadow = 0.5,
                ClockFont = "Segoe UI Variable Display", ClockWeight = "Thin", ClockSize = 170, ClockColor = "#EDE4FF",
                Backdrop = "aurora", Motion = "soft",
            },
        },
        new()
        {
            Name = "Rétro", Scope = StyleScope.Look, Theme = new()
            {
                Accent = "#2A86F3", Surface = "gloss", Blur = 24, Clarity = 0.7, Darkness = 0.2, ColorTint = 0.85, Rim = 1, Roundness = 0.6, Shadow = 0.6,
                UiFont = "Tahoma", ClockFont = "Trebuchet MS", ClockWeight = "Normal", ClockSize = 150, ClockColor = "#FFFFFF",
                Backdrop = "retro", Motion = "sharp",
            },
        },
        new()
        {
            Name = "Forêt", Scope = StyleScope.Look, Theme = new()
            {
                Accent = "#4CA46B", Surface = "glass", Blur = 42, Clarity = 0.58, Darkness = 0.22, ColorTint = 0.24, Rim = 0.72, Roundness = 1.15, Shadow = 0.55,
                UiFont = "Segoe UI", ClockFont = "Palatino Linotype", ClockWeight = "Normal", ClockSize = 158, ClockColor = "#EDF5EC",
                Backdrop = "foret", Motion = "soft",
            },
        },
        new()
        {
            Name = "Océan", Scope = StyleScope.Look, Theme = new()
            {
                Accent = "#1FA8D8", Surface = "glass", Blur = 30, Clarity = 0.86, Darkness = 0.12, ColorTint = 0.2, Rim = 1, Roundness = 1.4, Shadow = 0.45,
                ClockFont = "Segoe UI Variable Display", ClockWeight = "Light", ClockSize = 160, ClockColor = "#E3F6FF",
                Backdrop = "ocean", Motion = "soft",
            },
        },
        new()
        {
            Name = "Désert", Scope = StyleScope.Look, Theme = new()
            {
                Accent = "#C4512D", Surface = "glass", Light = true, Blur = 40, Clarity = 0.7, Darkness = 0, ColorTint = 0.16, Rim = 0.9, Roundness = 1, Shadow = 0.35,
                ClockFont = "Segoe UI Variable Display", ClockWeight = "Thin", ClockSize = 176, ClockColor = "#35130C",
                Backdrop = "desert", Motion = "soft",
            },
        },
        new()
        {
            Name = "Cosmos", Scope = StyleScope.Look, Theme = new()
            {
                Accent = "#5CB8FF", Surface = "glass", Blur = 44, Clarity = 0.72, Darkness = 0.36, ColorTint = 0.1, Rim = 0.7, Roundness = 0.55, Shadow = 0.7,
                ClockFont = "Bahnschrift", ClockWeight = "Light", ClockSize = 150, ClockColor = "#DDF0FF",
                Backdrop = "espace", Motion = "sharp",
            },
        },
    };

    /// <summary>
    /// Est-ce l'ambiance ou la disposition en cours, d'après les réglages ? (non si l'utilisateur a retouché quelque chose ;
    /// le fond d'écran ne compte pas : on peut le changer et garder son ambiance)
    /// </summary>
    public static bool IsCurrent(NacreStyle st, ThemeSettings current)
    {
        var a = Bound(st.Theme.Copy());
        var b = Bound(current.Copy());
        return ThemeProps.Where(p => Touches(st.Scope, p.Name) && p.Name != nameof(ThemeSettings.Backdrop)).All(p => Equals(p.GetValue(a), p.GetValue(b)));
    }

    /// <summary>L'ambiance en cours ; si l'utilisateur l'a retouchée, celle qui y ressemble le plus.</summary>
    public static NacreStyle AmbianceOf(ThemeSettings current)
    {
        var b = Bound(current.Copy());
        return Ambiances.MaxBy(st => { var a = Bound(st.Theme.Copy()); return ThemeProps.Count(p => Touches(StyleScope.Look, p.Name) && p.Name != nameof(ThemeSettings.Backdrop) && Equals(p.GetValue(a), p.GetValue(b))); })!;
    }

    private static BarItem Item(string type, string anchor, int gap = 0, int span = -1, string? kind = null)
    {
        var i = new BarItem { Type = type, Anchor = anchor, Gap = gap, Span = span < 0 ? BarTypes.DefaultSpan(type) : span };
        if (kind != null) i.Data["kind"] = kind;
        return i;
    }

    private static List<NacreStyle> MakeBuiltIn()
    {
        // Dock : les réglages par défaut, en mode Dock
        var dock = new NacreStyle { Name = "Dock", Scope = StyleScope.Layout, Theme = new ThemeSettings { BarMode = "dock" } };

        // Windows : barre collée en bas, 48 px, disposition par défaut
        var windows = new NacreStyle
        {
            Name = "Windows", Scope = StyleScope.Layout,
            Theme = new ThemeSettings
            {
                BarMode = "bar", BarPosition = "bottom", BarShape = "docked", BarWidth = "full", BarHeight = 48,
                BarBorder = "thin", BarOpacity = 1, BarTint = 0, BarIcon = 26,
            },
            BarItems = BarLayout.Default(),
        };

        // Minimal : petite barre flottante ajustée au contenu, épinglées + ouvertes + heure, très transparente
        var minimal = new NacreStyle
        {
            Name = "Minimal", Scope = StyleScope.Layout,
            Theme = new ThemeSettings
            {
                BarMode = "bar", BarPosition = "bottom", BarShape = "floating", BarWidth = "fit", BarHeight = 40, BarMargin = 10,
                BarOpacity = 0.4, BarBorder = "none", BarIcon = 24,
            },
            BarItems = new()
            {
                Item(BarTypes.Apps, "center"), Item(BarTypes.Pinned, "center"), Item(BarTypes.Running, "center"),
                Item(BarTypes.Separator, "center"), Item(BarTypes.Clock, "center"),
            },
        };

        // Gamer : barre en haut, teintée de la couleur du thème, mini-widgets système et musique
        var gamer = new NacreStyle
        {
            Name = "Gamer", Scope = StyleScope.Layout,
            Theme = new ThemeSettings
            {
                BarMode = "bar", BarPosition = "top", BarShape = "docked", BarWidth = "full", BarHeight = 44,
                BarTint = 0.35, BarBorder = "accent", BarIcon = 26,
            },
            BarItems = new()
            {
                Item(BarTypes.Widget, "left", span: 5, kind: "system"), Item(BarTypes.Widget, "left", 1, 6, "music"),
                Item(BarTypes.Apps, "center"), Item(BarTypes.Search, "center"), Item(BarTypes.Overview, "center"), Item(BarTypes.Desktops, "center"), Item(BarTypes.Pinned, "center"), Item(BarTypes.Running, "center"),
                Item(BarTypes.Tray, "right"), Item(BarTypes.Network, "right"), Item(BarTypes.Sound, "right"),
                Item(BarTypes.Clock, "right"), Item(BarTypes.Bell, "right"),
            },
        };

        // Productif : barre en bas avec météo, horloges du monde, minuteur et note ; icônes et noms
        var productive = new NacreStyle
        {
            Name = "Productif", Scope = StyleScope.Layout,
            Theme = new ThemeSettings
            {
                BarMode = "bar", BarPosition = "bottom", BarShape = "docked", BarWidth = "full", BarHeight = 48,
                BarLabels = true, BarIcon = 26,
            },
            BarItems = new()
            {
                Item(BarTypes.Widget, "left", span: 4, kind: "weather"), Item(BarTypes.Widget, "left", 1, 5, "worldclock"),
                Item(BarTypes.Apps, "center"), Item(BarTypes.Search, "center"), Item(BarTypes.Overview, "center"), Item(BarTypes.Desktops, "center"), Item(BarTypes.Pinned, "center"), Item(BarTypes.Running, "center"),
                Item(BarTypes.Widget, "right", span: 4, kind: "timer"), Item(BarTypes.Widget, "right", 1, 4, "note"),
                Item(BarTypes.Separator, "right", 1), Item(BarTypes.Tray, "right"), Item(BarTypes.Network, "right"), Item(BarTypes.Sound, "right"),
                Item(BarTypes.Clock, "right"), Item(BarTypes.Bell, "right"), Item(BarTypes.ShowDesktop, "right"),
            },
        };

        return new() { dock, windows, minimal, gamer, productive };
    }

    // ------------------------------------------------------------ capturer, appliquer

    /// <summary>Le style des réglages enregistrés.</summary>
    public static NacreStyle Capture(string name, Settings s) => Capture(name, s.Theme, s.BarItems);

    /// <summary>Le style d'un thème et d'une disposition (ceux de l'aperçu en cours dans les paramètres).</summary>
    public static NacreStyle Capture(string name, ThemeSettings theme, List<BarItem>? items) => new()
    {
        Name = CleanName(name),
        Theme = Bound(theme.Copy()),
        BarItems = Clean(BarLayout.Sanitize(items)),
    };

    /// <summary>Applique un style aux réglages (sans enregistrer).</summary>
    public static void Apply(NacreStyle st, Settings s)
    {
        s.Theme = MergeTheme(st, s.Theme);
        if (st.BarItems != null) s.BarItems = MergeItems(st, s.BarItems);
    }

    /// <summary>
    /// Le thème obtenu en appliquant le style à <paramref name="current"/> : ce que le style change (voir
    /// <see cref="StyleScope"/>) ; tout le reste, dont <see cref="NotStyle"/> (île, notifications), reste à l'utilisateur.
    /// </summary>
    public static ThemeSettings MergeTheme(NacreStyle st, ThemeSettings current)
    {
        var t = Bound(st.Theme.Copy());
        foreach (var p in typeof(ThemeSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            if (p.CanRead && p.CanWrite && !Touches(st.Scope, p.Name)) p.SetValue(t, p.GetValue(current));
        if (current.KeepBackdrop) t.Backdrop = current.Backdrop;
        return t;
    }

    /// <summary>
    /// La disposition du style, en gardant les données des mini-widgets de l'utilisateur : un mini-widget du style qui
    /// a le même type qu'un mini-widget déjà posé (dans <paramref name="current"/> puis dans <paramref name="more"/>)
    /// reprend son identifiant et ses données (ville, texte de la note…) ; les autres partent de zéro.
    /// </summary>
    public static List<BarItem> MergeItems(NacreStyle st, List<BarItem>? current, List<BarItem>? more = null)
    {
        var pool = (current ?? new()).Concat(more ?? new())
            .Where(i => i?.Type == BarTypes.Widget && i.Data != null && !string.IsNullOrEmpty(i.Data.GetValueOrDefault("kind")))
            .GroupBy(i => i.Id).Select(g => g.First()).ToList();
        var result = new List<BarItem>();
        foreach (var src in Clean(BarLayout.Sanitize(st.BarItems)))
        {
            var item = new BarItem { Type = src.Type, Anchor = src.Anchor, Gap = src.Gap, Span = src.Span, Data = new(src.Data) };
            if (item.Type == BarTypes.Widget && pool.FirstOrDefault(p => p.Data["kind"] == item.Data["kind"]) is { } mine)
            {
                pool.Remove(mine);
                item.Id = mine.Id;
                item.Data = new Dictionary<string, string>(mine.Data);
            }
            result.Add(item);
        }
        return BarLayout.Sanitize(result);
    }

    // ------------------------------------------------------------ fichier .nacre-style

    /// <summary>Écrit le style en JSON indenté (sans rien de personnel, même si le style en contenait).</summary>
    public static void Export(NacreStyle st, string path) => File.WriteAllText(path, ToJson(st));

    public static string ToJson(NacreStyle st)
    {
        var theme = new JsonObject();
        var bounded = Bound(st.Theme.Copy());
        foreach (var p in ThemeProps) theme[p.Name] = JsonSerializer.SerializeToNode(p.GetValue(bounded), p.PropertyType, Json);
        var root = new JsonObject
        {
            ["Name"] = CleanName(st.Name),
            ["Version"] = 1,
            ["Theme"] = theme,
        };
        if (st.BarItems != null)
        {
            var arr = JsonSerializer.SerializeToNode(Clean(BarLayout.Sanitize(st.BarItems)), Json)!.AsArray();
            foreach (var n in arr) n?.AsObject().Remove("Id"); // les identifiants sont refaits à l'import
            root["BarItems"] = arr;
        }
        return root.ToJsonString(Json);
    }

    /// <summary>
    /// Lit un style : null si le fichier est illisible ou n'est pas un style. Seuls les réglages d'apparence connus
    /// sont lus, chacun borné (une valeur fausse garde la valeur par défaut) ; la disposition est nettoyée.
    /// </summary>
    public static NacreStyle? Import(string path)
    {
        try
        {
            if (new FileInfo(path).Length > MaxFileBytes) return null; // un style fait quelques Ko
            return FromJson(File.ReadAllText(path));
        }
        catch { return null; }
    }

    public static NacreStyle? FromJson(string text)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(text); }
        catch { return null; }
        if (root is not JsonObject obj) return null;
        var o = new Dictionary<string, JsonNode?>(obj, StringComparer.OrdinalIgnoreCase);
        if (o.GetValueOrDefault("Theme") is not JsonObject themeNode) return null;

        var theme = new ThemeSettings();
        foreach (var (key, value) in themeNode)
        {
            var p = ThemeProps.FirstOrDefault(x => x.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
            if (p == null || value == null) continue;
            try { p.SetValue(theme, value.Deserialize(p.PropertyType, Json)); }
            catch { /* valeur du mauvais type : on garde la valeur par défaut */ }
        }

        List<BarItem>? items = null;
        if (o.GetValueOrDefault("BarItems") is JsonArray arr)
        {
            items = new();
            foreach (var n in arr)
                try { if (n is JsonObject && n.Deserialize<BarItem>(ReadItem) is { } i) items.Add(i); }
                catch { /* élément illisible : retiré */ }
            items = Clean(BarLayout.Sanitize(items));
        }

        string name = "";
        try { name = o.GetValueOrDefault("Name")?.GetValue<string>() ?? ""; } catch { }
        return new NacreStyle { Name = CleanName(name), Theme = Bound(theme), BarItems = items };
    }

    // ------------------------------------------------------------ nettoyage

    /// <summary>Le nom d'un style : une ligne, 40 caractères au plus.</summary>
    public static string CleanName(string? name)
    {
        var n = new string((name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (n.Length > 40) n = n[..40].Trim();
        return n.Length == 0 ? L.T("Mon style") : n;
    }

    private static readonly Regex Hex = new("^#[0-9A-Fa-f]{6}$");
    private static readonly Regex Kind = new("^[a-z0-9]{1,24}$");

    /// <summary>
    /// Données gardées dans un style, par type d'élément : le type d'un mini-widget, l'heure sur une ou deux lignes,
    /// la recherche en champ. Tout le reste (texte de note, ville, clé d'IA…) est retiré ; un mini-widget sans type aussi.
    /// </summary>
    public static List<BarItem> Clean(List<BarItem> items)
    {
        var result = new List<BarItem>();
        foreach (var i in items)
        {
            var data = new Dictionary<string, string>();
            var src = i.Data ?? new();
            switch (i.Type)
            {
                case BarTypes.Widget:
                    var kind = src.GetValueOrDefault("kind") ?? "";
                    if (!Kind.IsMatch(kind)) continue;
                    data["kind"] = kind;
                    break;
                case BarTypes.Clock when src.GetValueOrDefault("lines") == "1":
                    data["lines"] = "1";
                    break;
                case BarTypes.Search when src.GetValueOrDefault("style") == "field":
                    data["style"] = "field";
                    break;
            }
            result.Add(new BarItem { Id = i.Id, Type = i.Type, Anchor = i.Anchor, Gap = i.Gap, Span = i.Span, Data = data });
        }
        return result;
    }

    /// <summary>Borne chaque réglage d'apparence (valeurs venues d'un fichier écrit à la main ou d'une autre version).</summary>
    public static ThemeSettings Bound(ThemeSettings t)
    {
        var d = new ThemeSettings();
        static double N(double v, double min, double max, double def) => double.IsFinite(v) ? Math.Clamp(v, min, max) : def;
        static string Pick(string? v, string def, params string[] allowed) => v != null && allowed.Contains(v) ? v : def;

        t.Accent = t.Accent == "windows" ? "windows" : t.Accent != null && Hex.IsMatch(t.Accent) ? t.Accent.ToUpperInvariant() : d.Accent;
        t.Surface = Pick(t.Surface, d.Surface, "glass", "gloss", "solid", "shaded");
        t.Blur = N(t.Blur, 0, 60, d.Blur);
        t.Clarity = N(t.Clarity, 0, 1, d.Clarity);
        t.Darkness = N(t.Darkness, 0, 0.6, d.Darkness);
        t.ColorTint = N(t.ColorTint, 0, 1, d.ColorTint);
        t.Rim = N(t.Rim, 0, 1, d.Rim);
        t.Roundness = N(t.Roundness, 0.1, 1.4, d.Roundness);
        t.DockIcon = N(t.DockIcon, 40, 80, d.DockIcon);
        t.Magnify = N(t.Magnify, 1, 1.6, d.Magnify);
        t.DockReveal = Pick(t.DockReveal, d.DockReveal, "dock", "edge");
        t.IslandZone = N(t.IslandZone, 120, 900, d.IslandZone);
        t.ClockSize = N(t.ClockSize, 60, 260, d.ClockSize);
        t.ClockFont = !string.IsNullOrWhiteSpace(t.ClockFont) && t.ClockFont.Length <= 64 && !t.ClockFont.Any(char.IsControl) ? t.ClockFont.Trim() : d.ClockFont;
        t.ClockWeight = Pick(t.ClockWeight, d.ClockWeight, "Thin", "Light", "Normal", "Bold");
        t.ClockColor = t.ClockColor == "accent" ? "accent" : t.ClockColor != null && Hex.IsMatch(t.ClockColor) ? t.ClockColor.ToUpperInvariant() : d.ClockColor;
        t.ClockFormat = Pick(t.ClockFormat, d.ClockFormat, "24", "24s", "12");
        // Les réglages de la barre se bornent eux-mêmes à la lecture : on fige la valeur bornée
        t.BarMode = t.BarMode; t.BarPosition = t.BarPosition; t.BarShape = t.BarShape; t.BarWidth = t.BarWidth;
        t.BarHeight = t.BarHeight; t.BarMargin = t.BarMargin; t.BarBorder = t.BarBorder;
        t.BarOpacity = t.BarOpacity; t.BarTint = t.BarTint; t.BarIcon = t.BarIcon;
        t.UiFont = t.UiFont; t.Animations = t.Animations; t.Shadow = t.Shadow;
        t.Backdrop = t.Backdrop; t.Motion = t.Motion;
        return t;
    }
}
