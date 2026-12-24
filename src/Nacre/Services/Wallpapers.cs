namespace Nacre.Services;

/// <param name="Id">Le fond dans <see cref="Backdrops"/> (nom du fichier sans extension).</param>
/// <param name="Name">Nom affiché, en français (traduit à l'affichage).</param>
/// <param name="Focus">Partie gardée quand l'écran est plus large que l'image : 0 = le haut, 0,5 = le milieu, 1 = le bas.</param>
public sealed record Wallpaper(string Id, string Name, double Focus = 0.5);

/// <summary>
/// Le catalogue de l'onglet « Fond d'écran » : les images de <c>Assets/Fonds</c> rangées par genre. Leur origine et leur licence
/// sont dans <c>Assets/Fonds/ORIGINES.md</c>. Une image absente d'ici (nouveau thème) apparaît quand même, avec les ambiances.
/// </summary>
public static class Wallpapers
{
    public const string Wide = "Ultra-large";

    private static readonly (string Name, Wallpaper[] Items)[] Catalog =
    {
        ("Ambiances de Nacre", new Wallpaper[]
        {
            new("nacre", "Nacre"), new("aurora", "Aurore"), new("retro", "Rétro"), new("foret", "Forêt"), new("ocean", "Océan"),
            new("desert", "Désert"), new("espace", "Cosmos"), new("neon", "Néon"),
        }),
        ("Nature", new Wallpaper[]
        {
            new("cervin", "Cervin", 0.35), new("cascade", "Cascade"), new("aurore-boreale", "Aurore boréale"), new("voie-lactee", "Voie lactée"),
            new("lac-automne", "Lac d'automne"), new("foret-givree", "Forêt givrée"), new("collines-bleues", "Collines bleues"), new("dunes", "Dunes"),
            new("mer-de-brume", "Mer de brume"), new("falaises-vertes", "Falaises vertes"), new("lac-gele", "Lac gelé"), new("cerisier", "Cerisier"),
        }),
        ("Villes", new Wallpaper[]
        {
            new("tokyo", "Tokyo", 0.1), new("carrefour-nuit", "Carrefour de nuit"), new("gratte-ciel", "Gratte-ciel"), new("passerelle", "Passerelle", 0.8),
            new("chicago", "Chicago", 0.3), new("tour-sombre", "Tour sombre", 0.25), new("pont-brume", "Pont dans la brume"),
        }),
        ("Espace et planètes", new Wallpaper[]
        {
            new("nebuleuse", "Nébuleuse"), new("montagne-mystique", "Montagne mystique"), new("helice", "Nébuleuse de l'Hélice"),
            new("saturne-ombre", "Saturne à contre-jour"), new("terre-aurore", "Aurore vue de l'espace"),
        }),
        ("Abstrait", new Wallpaper[] { new("marbre", "Marbre"), new("ecailles", "Écailles", 0.35), new("fumee-rose", "Fumée rose"), new("glace", "Glace") }),
        (Wide, new Wallpaper[]
        {
            new("nuages-soir", "Nuages du soir", 0.35), new("carene", "Nébuleuse de la Carène"), new("sapins-brume", "Sapins dans la brume"), new("patagonie", "Patagonie"),
            new("monument-valley", "Monument Valley"), new("dubai", "Dubaï"), new("singapour", "Singapour", 0.7), new("autoroute-nuit", "Autoroute de nuit"),
            new("alpes-aube", "Alpes à l'aube"), new("saturne", "Saturne", 0.65), new("croissant", "Croissant de lune", 0.4), new("cote-sauvage", "Côte sauvage"),
        }),
    };

    private static readonly Dictionary<string, Wallpaper> ById = Catalog.SelectMany(g => g.Items).ToDictionary(x => x.Id);

    public static double FocusOf(string id) => ById.TryGetValue(id, out var w) ? w.Focus : 0.5;

    /// <summary>
    /// Les genres dans l'ordre à montrer sur un écran de cette forme (largeur / hauteur) : sur un écran ultra-large, les images
    /// faites pour lui passent juste après celles des ambiances ; ailleurs, elles viennent en dernier (elles y seraient très coupées).
    /// </summary>
    public static IReadOnlyList<(string Name, IReadOnlyList<Wallpaper> Items)> For(double ratio)
    {
        var groups = Catalog.Select(g => (g.Name, Items: g.Items.Where(x => Backdrops.Ids.Contains(x.Id)).ToList())).ToList();
        foreach (var id in Backdrops.Ids.Where(id => !ById.ContainsKey(id)))
            groups[0].Items.Add(new(id, Styles.Ambiances.FirstOrDefault(a => a.Theme.Backdrop == id)?.Name ?? id));
        if (ratio >= 2)
        {
            var wide = groups.First(g => g.Name == Wide);
            groups.Remove(wide);
            groups.Insert(1, wide);
        }
        return groups.Select(g => (g.Name, (IReadOnlyList<Wallpaper>)g.Items)).ToList();
    }

    /// <summary>
    /// Le rectangle à garder d'une image de <paramref name="iw"/> × <paramref name="ih"/> pour remplir un cadre de cette forme sans la déformer.
    /// </summary>
    public static (int x, int y, int w, int h) Crop(int iw, int ih, double ratio, double focus)
    {
        int w = Math.Clamp((int)Math.Round(ih * ratio), 1, iw), h = Math.Clamp((int)Math.Round(iw / ratio), 1, ih);
        return ((iw - w) / 2, (int)Math.Round((ih - h) * Math.Clamp(focus, 0, 1)), w, h);
    }
}
