using System.Text.Json.Serialization;

namespace Nacre.Services;

/// <summary>Une ligne d'un menu de Windows, lue par <see cref="Native.ShellMenuHost"/>.</summary>
public sealed class ShellMenuNode
{
    /// <summary>Numéro à rendre à Windows pour lancer l'action (0 : trait ou sous-menu).</summary>
    public int Id { get; set; }
    public string Text { get; set; } = "";
    /// <summary>Nom interne de l'action (« open », « cut »…), quand il y en a un.</summary>
    public string? Verb { get; set; }
    public bool Enabled { get; set; } = true;
    public bool Checked { get; set; }
    public bool Line { get; set; }
    /// <summary>Petite image : largeur, hauteur et points (BGRA prémultiplié).</summary>
    public int W { get; set; }
    public int H { get; set; }
    public byte[]? Pixels { get; set; }
    public List<ShellMenuNode>? Sub { get; set; }
}

/// <summary>Ce qu'on demande au lecteur de menus : les éléments choisis, ou le fond d'un dossier.</summary>
public sealed class ShellMenuRequest
{
    public string Folder { get; set; } = "";
    public List<string> Paths { get; set; } = new();
    /// <summary>Demander le nom interne des actions (une extension mal faite peut planter là : on réessaie sans).</summary>
    public bool Verbs { get; set; } = true;
    /// <summary>Seulement montrer le menu de Windows : rien à lire.</summary>
    public bool ShowOnly { get; set; }
}

[JsonSerializable(typeof(List<ShellMenuNode>)), JsonSerializable(typeof(ShellMenuRequest))]
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
internal sealed partial class ShellMenuJson : JsonSerializerContext { }

/// <summary>La logique des menus, sans fenêtre (vérifiée par <c>--tests</c>).</summary>
public static class MenuMath
{
    /// <summary>Un texte affiché tel quel : dans un menu, « _ » soulignerait la lettre suivante (fichier « mon_image »).</summary>
    public static string Plain(string text) => text.Replace("_", "__");

    /// <summary>
    /// Un texte de menu de Windows (« &amp;Ouvrir\tCtrl+O ») : le texte avec sa lettre soulignée à la façon de WPF, et le raccourci.
    /// </summary>
    public static (string text, string keys) Label(string raw)
    {
        int tab = raw.IndexOf('\t');
        string keys = tab >= 0 ? raw[(tab + 1)..].Trim() : "";
        string t = Plain((tab >= 0 ? raw[..tab] : raw).Trim());
        var s = new System.Text.StringBuilder(t.Length);
        bool marked = false;
        for (int i = 0; i < t.Length; i++)
        {
            if (t[i] != '&') { s.Append(t[i]); continue; }
            if (i + 1 < t.Length && t[i + 1] == '&') { s.Append('&'); i++; } // « && » : un vrai &
            else if (!marked && i + 1 < t.Length && char.IsLetterOrDigit(t[i + 1])) { s.Append('_'); marked = true; }
        }
        return (s.ToString(), keys);
    }

    /// <summary>Les actions de Windows que le menu de Nacre a déjà (ou qui n'ont de sens que dans l'Explorateur).</summary>
    private static readonly HashSet<string> Ours = new(StringComparer.OrdinalIgnoreCase)
    {
        "open", "opennewwindow", "opennewtab", "opennewprocess", "openas", "openwith", "cut", "copy", "paste", "delete", "rename", "properties",
        "copyaspath", "Windows.CopyAsPath", "Windows.ModernShare", "pintohome", "unpinfromhome", "pintohomefile", "unpinfromhomefile", "New",
    };

    public static bool IsOurs(string? verb) => verb != null && Ours.Contains(verb);

    /// <summary>
    /// Ce qui vient des autres applis (et le reste de Windows) : sans ce que Nacre montre déjà, sans lignes vides,
    /// sans sous-menus vides, et sans traits au bord ou en double.
    /// </summary>
    /// <param name="hide">Pour écarter en plus un sous-menu que Nacre a déjà et que Windows laisse sans nom interne (« Ouvrir avec »).</param>
    public static List<ShellMenuNode> Others(IEnumerable<ShellMenuNode> all, Func<ShellMenuNode, bool>? hide = null)
    {
        var kept = new List<ShellMenuNode>();
        foreach (var n in all)
        {
            if (n.Line) { kept.Add(n); continue; }
            if (IsOurs(n.Verb) || hide?.Invoke(n) == true || Label(n.Text).text.Length == 0) continue;
            if (n.Sub != null)
            {
                n.Sub = Others(n.Sub);
                if (!n.Sub.Any(s => s.Enabled && !s.Line)) continue; // vide, ou seulement « Recherche en cours… »
            }
            kept.Add(n);
        }
        return Trim(kept, n => n.Line);
    }

    /// <summary>Retire les traits du début, de la fin et ceux qui se suivent.</summary>
    public static List<T> Trim<T>(IEnumerable<T> items, Func<T, bool> isLine)
    {
        var l = new List<T>();
        foreach (var i in items)
            if (!isLine(i) || l.Count > 0 && !isLine(l[^1])) l.Add(i);
        if (l.Count > 0 && isLine(l[^1])) l.RemoveAt(l.Count - 1);
        return l;
    }

    /// <summary>
    /// La place des boutons du haut puis des lignes : la largeur de chacun et la hauteur de la rangée. Les boutons ont tous
    /// la même largeur et remplissent la rangée.
    /// </summary>
    /// <param name="widest">Le bouton le plus large.</param>
    public static (double tile, double width) Tiles(int count, double widest, double rows) =>
        count == 0 ? (0, rows) : (Math.Max(widest, rows / count), Math.Max(widest * count, rows));

    /// <summary>D'où le menu grandit : le coin le plus proche de l'endroit cliqué (0 = haut ou gauche, 1 = bas ou droite).</summary>
    public static (double x, double y) Origin(double left, double top, double width, double height, double px, double py) =>
        (width > 0 && px > left + width / 2 ? 1 : 0, height > 0 && py > top + height / 2 ? 1 : 0);

    /// <summary>Lit la liste des types que Windows propose dans « Nouveau » : une seule fois chacun, le texte toujours présent.</summary>
    public static List<string> NewTypes(IEnumerable<string> listed)
    {
        var l = listed.Where(e => e.Length > 1 && e[0] == '.' && !e.Equals(".lnk", StringComparison.OrdinalIgnoreCase) && !e.Equals(".library-ms", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.ToLowerInvariant()).Distinct().ToList();
        l.Remove(".txt");
        l.Insert(0, ".txt");
        return l;
    }
}
