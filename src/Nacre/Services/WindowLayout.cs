using System.Windows;

namespace Nacre.Services;

/// <summary>La place d'un aperçu et sa visibilité (0 = invisible, 1 = net).</summary>
public readonly record struct TilePlace(Rect Rect, double Opacity);

/// <summary>
/// Où poser les aperçus des fenêtres : le carrousel d'Alt+Tab et la grille de la vue d'ensemble.
/// Calcul pur, sans fenêtre : les aperçus ne se chevauchent jamais et restent dans la place donnée.
/// </summary>
public static class WindowLayout
{
    /// <summary>Proportions d'une fenêtre, sans les extrêmes (une bande très étroite resterait illisible).</summary>
    private static double Aspect(double a) => Math.Clamp(double.IsFinite(a) && a > 0 ? a : 1.6, 0.35, 3.6);

    // ------------------------------------------------------------ carrousel

    /// <summary>Taille et visibilité selon l'éloignement de la fenêtre choisie (0 = au milieu, 1 = voisine…).</summary>
    private static readonly (double scale, double opacity)[] Falloff = { (1, 1), (0.54, 0.95), (0.42, 0.8), (0.34, 0.6), (0.28, 0.35) };

    private static (double scale, double opacity) At(double distance)
    {
        distance = Math.Min(Math.Abs(distance), Falloff.Length - 1);
        int i = Math.Min((int)distance, Falloff.Length - 2);
        double f = distance - i;
        return (Falloff[i].scale + (Falloff[i + 1].scale - Falloff[i].scale) * f, Falloff[i].opacity + (Falloff[i + 1].opacity - Falloff[i].opacity) * f);
    }

    /// <summary>
    /// Les aperçus côte à côte, celui de <paramref name="position"/> en grand au milieu. La position peut tomber entre deux
    /// fenêtres (1,5) : c'est ce qui fait glisser le carrousel. Près des bords, ils rapetissent et s'effacent.
    /// </summary>
    /// <param name="aspects">Largeur divisée par hauteur de chaque fenêtre.</param>
    public static TilePlace[] Carousel(IReadOnlyList<double> aspects, double position, Size area, double gap)
    {
        int n = aspects.Count;
        if (n == 0 || area.Width <= 0 || area.Height <= 0) return Array.Empty<TilePlace>();
        position = Math.Clamp(position, 0, n - 1);
        double widest = Math.Min(area.Width * 0.48, area.Height * 1.9);
        var sizes = new Size[n];
        var centers = new double[n];
        for (int i = 0; i < n; i++)
        {
            double k = At(i - position).scale, a = Aspect(aspects[i]), w = Math.Min(widest * k, area.Height * k * a);
            sizes[i] = new Size(w, w / a);
            centers[i] = i == 0 ? 0 : centers[i - 1] + (sizes[i - 1].Width + w) / 2 + gap;
        }
        int low = (int)position, high = Math.Min(n - 1, low + 1);
        double shift = area.Width / 2 - (centers[low] + (centers[high] - centers[low]) * (position - low));
        var places = new TilePlace[n];
        for (int i = 0; i < n; i++)
        {
            var r = new Rect(centers[i] + shift - sizes[i].Width / 2, (area.Height - sizes[i].Height) / 2, sizes[i].Width, sizes[i].Height);
            // Au bord, l'aperçu se réduit à la place qui reste, puis s'efface (il déborderait du panneau)
            double left = Math.Max(0, r.Left), right = Math.Min(area.Width, r.Right), part = Math.Max(0, (right - left) / r.Width);
            if (part is > 0 and < 1) r = new Rect(left, (area.Height - r.Height * part) / 2, right - left, r.Height * part);
            places[i] = new TilePlace(r, At(i - position).opacity * Math.Clamp((part - 0.3) / 0.3, 0, 1));
        }
        return places;
    }

    /// <summary>La largeur à donner au carrousel : toute la place, ou moins s'il y a peu de fenêtres (le panneau se resserre).</summary>
    public static double CarouselWidth(IReadOnlyList<double> aspects, Size area, double gap)
    {
        double half = 0;
        for (int i = 0; i < aspects.Count; i++)
        {
            var p = Carousel(aspects, i, area, gap);
            half = Math.Max(half, Math.Max(area.Width / 2 - p[0].Rect.Left, p[^1].Rect.Right - area.Width / 2));
        }
        return Math.Min(area.Width, half * 2);
    }

    // ------------------------------------------------------------ vue d'ensemble

    /// <summary>
    /// Toutes les fenêtres en lignes centrées, de même hauteur, aussi grandes que possible sans dépasser leur vraie taille.
    /// L'ordre de lecture est celui de la liste.
    /// </summary>
    /// <param name="sizes">Taille réelle de chaque fenêtre.</param>
    /// <param name="caption">Place du titre sous chaque aperçu (comprise dans la zone, pas dans les rectangles rendus).</param>
    /// <param name="minWidth">Largeur réservée au moins à chaque fenêtre, pour que son titre se lise. Elle est réduite s'il y a
    /// vraiment beaucoup de fenêtres : mieux vaut un titre coupé qu'un aperçu minuscule.</param>
    public static Rect[] Grid(IReadOnlyList<Size> sizes, Rect area, double gap, double caption, ref double minWidth)
    {
        int n = sizes.Count;
        if (n == 0 || area.Width <= 0 || area.Height <= 0) return Array.Empty<Rect>();
        var aspects = sizes.Select(s => Aspect(s.Width / s.Height)).ToArray();
        double tallest = Math.Min(area.Height * 0.7, sizes.Max(s => s.Height));

        List<(int from, int count)>? best = null;
        double height = 0;
        for (int rows = 1; rows <= n; rows++)
        {
            double h = Math.Min(tallest, (area.Height - gap * (rows - 1)) / rows - caption);
            if (h <= Math.Max(8, height)) break; // plus de lignes ne ferait que rétrécir
            var fit = Break(aspects, h, area.Width, gap, minWidth, rows);
            if (fit == null)
            {
                // La plus grande hauteur qui tient en autant de lignes (recherche par moitiés)
                double lo = 0, hi = h;
                for (int k = 0; k < 20; k++)
                {
                    double mid = (lo + hi) / 2;
                    if (Break(aspects, mid, area.Width, gap, minWidth, rows) is { } f) { lo = mid; fit = f; }
                    else hi = mid;
                }
                h = lo;
            }
            if (fit != null && h > height) (height, best) = (h, fit);
        }
        if (height < 90 && minWidth > 40)
        {
            double tighter = minWidth * 0.6;
            var packed = Grid(sizes, area, Math.Max(10, gap * 0.6), caption, ref tighter);
            if (best == null || packed.Max(r => r.Height) > height * 1.1) { minWidth = tighter; return packed; }
        }
        if (best == null) return new Rect[n];

        double cellMin = minWidth;

        var result = new Rect[n];
        double y = area.Top + (area.Height - best.Count * (height + caption) - gap * (best.Count - 1)) / 2;
        foreach (var (from, count) in best)
        {
            double Cell(int i) => Math.Max(cellMin, aspects[i] * height);
            double x = area.Left + (area.Width - Enumerable.Range(from, count).Sum(Cell) - gap * (count - 1)) / 2;
            for (int i = from; i < from + count; i++)
            {
                // Posée au milieu de sa place, dans ses vraies proportions ; une petite fenêtre n'est pas grossie
                double k = Math.Min(Math.Min(aspects[i] * height / sizes[i].Width, height / sizes[i].Height), Math.Max(1, 40 / sizes[i].Height));
                double w = sizes[i].Width * k, h = sizes[i].Height * k;
                result[i] = new Rect(x + (Cell(i) - w) / 2, y + (height - h) / 2, w, h);
                x += Cell(i) + gap;
            }
            y += height + caption + gap;
        }
        return result;
    }

    /// <summary>Coupe la liste en lignes équilibrées, pour cette hauteur ; null si elle ne tient pas.</summary>
    private static List<(int from, int count)>? Break(double[] aspects, double h, double width, double gap, double minWidth, int rows)
    {
        double Cell(int i) => Math.Max(minWidth, aspects[i] * h);
        double ideal = (Enumerable.Range(0, aspects.Length).Sum(Cell) + gap * (aspects.Length - 1)) / rows;
        var list = new List<(int, int)>();
        int start = 0;
        double w = 0;
        for (int i = 0; i < aspects.Length; i++)
        {
            double cell = Cell(i);
            if (cell > width) return null;
            double with = i == start ? cell : w + gap + cell;
            bool balanced = list.Count < rows - 1 && with - ideal > ideal - w; // couper ici tombe plus près de l'équilibre
            if (i > start && (with > width || balanced))
            {
                list.Add((start, i - start));
                if (list.Count >= rows) return null;
                (start, w) = (i, cell);
            }
            else w = with;
        }
        list.Add((start, aspects.Length - start));
        return list;
    }

    /// <summary>La fenêtre voisine dans une direction (flèches) ; la même s'il n'y en a pas.</summary>
    public static int Neighbour(IReadOnlyList<Rect> rects, int from, int dx, int dy)
    {
        if (from < 0 || from >= rects.Count) return rects.Count > 0 ? 0 : -1;
        if (dx != 0) return Math.Clamp(from + dx, 0, rects.Count - 1); // ordre de lecture : on passe à la ligne
        static Point Center(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
        var c = Center(rects[from]);
        // La ligne la plus proche d'abord (à une demi-hauteur près), puis l'aperçu le plus en face
        double tall = rects.Max(r => r.Height);
        var next = Enumerable.Range(0, rects.Count).Select(i => (i, p: Center(rects[i]))).Where(x => (x.p.Y - c.Y) * dy > tall / 2).ToList();
        if (next.Count == 0) return from;
        double row = next.Min(x => Math.Abs(x.p.Y - c.Y));
        return next.Where(x => Math.Abs(x.p.Y - c.Y) < row + tall / 2).OrderBy(x => Math.Abs(x.p.X - c.X)).First().i;
    }
}
