using static Nacre.Native.NativeMethods;

namespace Nacre.Services;

/// <summary>Une zone, en fractions de la zone de travail (0 à 1).</summary>
public readonly record struct ZoneFrac(double X, double Y, double W, double H);

/// <summary>Un modèle de rangement : des zones qui couvrent l'écran sans se chevaucher.</summary>
public sealed record SnapLayout(string Id, string Name, ZoneFrac[] Zones);

/// <summary>Une place des raccourcis Windows + flèches.</summary>
public enum SnapSpot { None, Left2, Left3, Left23, Right2, Right3, Right23 }

/// <summary>
/// Le rangement des fenêtres, sans Windows (pour les tests) : les modèles de zones, leur place en pixels, la zone sous
/// la souris (deux zones voisines fusionnent près de leur bord commun) et les places successives de Windows + ← / →.
/// </summary>
internal static class SnapZones
{
    private static ZoneFrac Z(double x, double y, double w, double h) => new(x, y, w, h);

    /// <summary>Les modèles proposés dans les Paramètres (« auto » choisit selon la forme de l'écran).</summary>
    public static IReadOnlyList<SnapLayout> Layouts { get; } = new SnapLayout[]
    {
        new("halves", "Moitiés", new[] { Z(0, 0, .5, 1), Z(.5, 0, .5, 1) }),
        new("thirds", "Tiers", new[] { Z(0, 0, 1 / 3.0, 1), Z(1 / 3.0, 0, 1 / 3.0, 1), Z(2 / 3.0, 0, 1 / 3.0, 1) }),
        new("quarters", "Quarts", new[] { Z(0, 0, .5, .5), Z(.5, 0, .5, .5), Z(0, .5, .5, .5), Z(.5, .5, .5, .5) }),
        new("main", "Un grand + deux petits", new[] { Z(0, 0, .6, 1), Z(.6, 0, .4, .5), Z(.6, .5, .4, .5) }),
        new("wide", "Centre large", new[] { Z(0, 0, .25, 1), Z(.25, 0, .5, 1), Z(.75, 0, .25, 1) }),
        new("grid6", "Six cases", new[] { Z(0, 0, 1 / 3.0, .5), Z(1 / 3.0, 0, 1 / 3.0, .5), Z(2 / 3.0, 0, 1 / 3.0, .5), Z(0, .5, 1 / 3.0, .5), Z(1 / 3.0, .5, 1 / 3.0, .5), Z(2 / 3.0, .5, 1 / 3.0, .5) }),
    };

    /// <summary>Le modèle choisi ; « auto » (ou inconnu) : des tiers sur un écran très large (21:9 et plus), des moitiés sinon.</summary>
    public static SnapLayout Resolve(string? id, int width, int height)
    {
        var found = Layouts.FirstOrDefault(l => l.Id == id);
        if (found != null) return found;
        bool ultraWide = height > 0 && width / (double)height >= 2.1;
        return Layouts.First(l => l.Id == (ultraWide ? "thirds" : "halves"));
    }

    /// <summary>Une zone en pixels. Les bords sont arrondis de la même façon pour deux zones voisines : ni trou, ni chevauchement.</summary>
    public static RECT Place(ZoneFrac z, RECT work)
    {
        int w = work.Right - work.Left, h = work.Bottom - work.Top;
        int X(double f) => work.Left + (int)Math.Round(f * w);
        int Y(double f) => work.Top + (int)Math.Round(f * h);
        return new RECT { Left = X(z.X), Top = Y(z.Y), Right = X(z.X + z.W), Bottom = Y(z.Y + z.H) };
    }

    public static RECT[] Place(SnapLayout layout, RECT work) => layout.Zones.Select(z => Place(z, work)).ToArray();

    private static bool Inside(RECT r, int x, int y) => x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom;

    public static RECT Union(RECT a, RECT b) => new()
    {
        Left = Math.Min(a.Left, b.Left), Top = Math.Min(a.Top, b.Top), Right = Math.Max(a.Right, b.Right), Bottom = Math.Max(a.Bottom, b.Bottom),
    };

    /// <summary>
    /// La zone sous la souris (index), et la zone voisine avec qui elle fusionne quand la souris est à moins de
    /// <paramref name="merge"/> pixels de leur bord commun (-1 sinon). Hors de toute zone : (-1, -1).
    /// Deux zones ne fusionnent que si elles partagent tout un côté : le résultat reste un rectangle sans morceau d'une autre.
    /// </summary>
    public static (int zone, int with) Hit(RECT[] zones, int x, int y, int merge)
    {
        int i = Array.FindIndex(zones, r => Inside(r, x, y));
        if (i < 0) return (-1, -1);
        var a = zones[i];
        int best = -1, bestDist = merge + 1;
        for (int j = 0; j < zones.Length; j++)
        {
            if (j == i) continue;
            var b = zones[j];
            int dist = int.MaxValue;
            if (b.Top == a.Top && b.Bottom == a.Bottom)
            {
                if (b.Left == a.Right) dist = a.Right - x;
                else if (b.Right == a.Left) dist = x - a.Left;
            }
            else if (b.Left == a.Left && b.Right == a.Right)
            {
                if (b.Top == a.Bottom) dist = a.Bottom - y;
                else if (b.Bottom == a.Top) dist = y - a.Top;
            }
            if (dist < bestDist) (best, bestDist) = (j, dist);
        }
        return (i, best);
    }

    /// <summary>Le rectangle visé : la zone, ou les deux zones fusionnées.</summary>
    public static RECT? Target(RECT[] zones, (int zone, int with) hit) =>
        hit.zone < 0 ? null : hit.with < 0 ? zones[hit.zone] : Union(zones[hit.zone], zones[hit.with]);

    // ------------------------------------------------------------ Windows + flèches

    public static RECT Place(SnapSpot spot, RECT work) => Place(spot switch
    {
        SnapSpot.Left2 => Z(0, 0, .5, 1),
        SnapSpot.Left3 => Z(0, 0, 1 / 3.0, 1),
        SnapSpot.Left23 => Z(0, 0, 2 / 3.0, 1),
        SnapSpot.Right2 => Z(.5, 0, .5, 1),
        SnapSpot.Right3 => Z(2 / 3.0, 0, 1 / 3.0, 1),
        SnapSpot.Right23 => Z(1 / 3.0, 0, 2 / 3.0, 1),
        _ => Z(0, 0, 1, 1),
    }, work);

    /// <summary>La place qu'occupe une fenêtre (à quelques pixels près), ou <see cref="SnapSpot.None"/>.</summary>
    public static SnapSpot SpotOf(RECT window, RECT work, int tolerance = 6)
    {
        foreach (var s in Enum.GetValues<SnapSpot>())
        {
            if (s == SnapSpot.None) continue;
            var r = Place(s, work);
            if (Math.Abs(r.Left - window.Left) <= tolerance && Math.Abs(r.Top - window.Top) <= tolerance
                && Math.Abs(r.Right - window.Right) <= tolerance && Math.Abs(r.Bottom - window.Bottom) <= tolerance) return s;
        }
        return SnapSpot.None;
    }

    /// <summary>
    /// La place suivante pour Windows + ← (<paramref name="left"/>) ou → : moitié, puis tiers, puis deux tiers, puis de
    /// nouveau moitié. Depuis l'autre côté, la fenêtre revient à sa taille d'avant (<see cref="SnapSpot.None"/>).
    /// </summary>
    public static SnapSpot Next(SnapSpot current, bool left)
    {
        bool onLeft = current is SnapSpot.Left2 or SnapSpot.Left3 or SnapSpot.Left23;
        bool onRight = current is SnapSpot.Right2 or SnapSpot.Right3 or SnapSpot.Right23;
        if (left ? onRight : onLeft) return SnapSpot.None;
        return current switch
        {
            SnapSpot.Left2 => SnapSpot.Left3,
            SnapSpot.Left3 => SnapSpot.Left23,
            SnapSpot.Right2 => SnapSpot.Right3,
            SnapSpot.Right3 => SnapSpot.Right23,
            _ => left ? SnapSpot.Left2 : SnapSpot.Right2,
        };
    }

    /// <summary>Une place au milieu de l'écran pour une fenêtre dont on ne connaît pas la taille d'avant (deux tiers de l'écran).</summary>
    public static RECT Centered(RECT work) => Place(Z(1 / 6.0, 1 / 6.0, 2 / 3.0, 2 / 3.0), work);
}
