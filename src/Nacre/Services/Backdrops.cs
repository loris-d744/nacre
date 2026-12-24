using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nacre.Services;

/// <summary>
/// Les fonds d'écran de Nacre (rangés dans <see cref="Wallpapers"/>) : dessinés (ils suivent la couleur du thème), ou une image de <c>Assets/Fonds</c>
/// (« foret.jpg » donne le fond « foret », sans rien écrire ici ; voir <c>docs/guide-themes.md</c>).
/// Seul le bureau de Nacre change : le fond de Windows et Wallpaper Engine ne sont jamais touchés.
/// </summary>
public static class Backdrops
{
    /// <summary>
    /// Fonds connus. « » = pas de fond d'ambiance : celui de l'utilisateur. « neon » n'a plus d'ambiance pour l'instant,
    /// mais un style déjà enregistré avec ce fond doit continuer à marcher.
    /// </summary>
    public static readonly IReadOnlyList<string> Ids = new[] { "aurora", "neon", "retro" }.Concat(Pictures()).ToArray();

    private const string PicturePrefix = "Nacre.Fonds.";

    /// <summary>Les images du dossier <c>Assets/Fonds</c>, rangées dans le programme à la construction.</summary>
    private static IEnumerable<string> Pictures() => typeof(Backdrops).Assembly.GetManifestResourceNames()
        .Where(n => n.StartsWith(PicturePrefix, StringComparison.Ordinal)).Select(n => Path.GetFileNameWithoutExtension(n[PicturePrefix.Length..])).Order();

    /// <summary>
    /// L'image remplit l'écran sans se déformer : ce qui dépasse est coupé (voir <see cref="Wallpaper.Focus"/> pour la partie gardée).
    /// Jamais agrandie ici : une image plus petite que l'écran est rendue à sa taille, la carte graphique l'étire.
    /// </summary>
    private static ImageSource? Picture(string id, int w, int h)
    {
        if (Resource(PicturePrefix, id) is not { } name) return null;
        var asm = typeof(Backdrops).Assembly;
        int pw, ph;
        using (var s = asm.GetManifestResourceStream(name)!) { var f = BitmapFrame.Create(s, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None); (pw, ph) = (f.PixelWidth, f.PixelHeight); }
        double ratio = (double)w / h;
        // Lue directement à la bonne taille : moins de mémoire
        int width = Math.Min(pw, (int)Math.Ceiling(Math.Max(w, (double)h * pw / ph)));
        var img = Load(name, width);
        // Copiée : un simple « CroppedBitmap » garderait aussi en mémoire les bords coupés
        return Cut(img, ratio, Wallpapers.FocusOf(id), copy: true);
    }

    /// <summary>Une photo ne dépend pas de la couleur du thème ; un fond dessiné, si.</summary>
    public static bool IsPicture(string id) => Resource(PicturePrefix, id) != null;

    private static string? Resource(string prefix, string id) => typeof(Backdrops).Assembly.GetManifestResourceNames().FirstOrDefault(n => n.StartsWith(prefix + id + ".", StringComparison.Ordinal));

    private static BitmapImage Load(string resource, int width = 0)
    {
        using var s = typeof(Backdrops).Assembly.GetManifestResourceStream(resource)!;
        var b = new BitmapImage();
        b.BeginInit();
        (b.CacheOption, b.StreamSource) = (BitmapCacheOption.OnLoad, s);
        if (width > 0) b.DecodePixelWidth = width;
        b.EndInit();
        b.Freeze();
        return b;
    }

    private static BitmapSource Cut(BitmapSource img, double ratio, double focus, bool copy = false)
    {
        var (x, y, w, h) = Wallpapers.Crop(img.PixelWidth, img.PixelHeight, ratio, focus);
        if (w == img.PixelWidth && h == img.PixelHeight) return img;
        BitmapSource cut = new CroppedBitmap(img, new Int32Rect(x, y, w, h));
        if (copy) cut = new WriteableBitmap(cut);
        cut.Freeze();
        return cut;
    }

    /// <summary>
    /// La taille à demander pour l'écran : une photo se lit à sa vraie taille (sinon elle est floue) ; un fond dessiné, fait de dégradés
    /// et de lignes, se contente de 1920 points de large et pèse moins.
    /// </summary>
    public static (int w, int h) SizeFor(string id, int screenW, int screenH)
    {
        if (Resource(PicturePrefix, id) != null || screenW <= 1920) return (screenW, screenH);
        return (1920, (int)Math.Round(1920.0 * screenH / screenW));
    }

    /// <summary>Force du voile sombre du bureau : « retro » et « nacre » (déjà noir en haut, sous l'heure) gardent leur éclat, les autres ont le voile habituel.</summary>
    public static double Shade(string id) => id is "retro" or "nacre" ? 0.3 : 1;

    private static readonly Dictionary<string, ImageSource> Thumbs = new();

    /// <summary>
    /// Petite image gardée en mémoire, pour les aperçus des Paramètres (vidée à leur fermeture), à la forme de l'écran :
    /// on y voit ce qui restera de l'image une fois posée.
    /// </summary>
    public static ImageSource? Thumb(string id, Color accent)
    {
        if (!Ids.Contains(id)) return null;
        var small = Resource("Nacre.Vignettes.", id);
        var key = small != null ? id : id + accent;
        if (Thumbs.TryGetValue(key, out var img)) return img;
        double ratio = Math.Max(1.5, Screens.Ratio);
        return Thumbs[key] = small != null ? Cut(Load(small), ratio, Wallpapers.FocusOf(id)) : Draw(id, accent, 640, (int)Math.Round(640 / ratio))!;
    }

    /// <summary>L'image d'une case de la galerie : la même, plus petite (il y en a une cinquantaine à la fois).</summary>
    /// <param name="width">Largeur de la case, en pixels de l'écran : l'image n'est pas lue plus grande qu'elle ne s'affiche.</param>
    public static ImageSource? Tile(string id, Color accent, int width)
    {
        if (Resource("Nacre.Vignettes.", id) is not { } small) return Thumb(id, accent);
        var key = "case " + id;
        if (!Thumbs.TryGetValue(key, out var img)) Thumbs[key] = img = Cut(Load(small, Math.Min(420, width)), Math.Max(1.5, Screens.Ratio), Wallpapers.FocusOf(id), copy: true);
        return img;
    }

    public static void ForgetThumbs() => Thumbs.Clear();

    /// <summary>Dessine le fond à la taille voulue (null si l'identifiant est inconnu). L'image est figée.</summary>
    public static ImageSource? Draw(string id, Color accent, int w, int h)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
            switch (id)
            {
                case "aurora": Aurora(dc, accent, w, h); break;
                case "neon": Neon(dc, accent, w, h); break;
                case "retro": Retro(dc, accent, w, h); break;
                default: return Picture(id, w, h);
            }
        }
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        return Grain(rtb, w, h);
    }

    /// <summary>Un grain à peine visible : sans lui, les dégradés sombres se voient en bandes.</summary>
    private static BitmapSource Grain(BitmapSource src, int w, int h)
    {
        var px = new byte[w * h * 4];
        src.CopyPixels(px, w * 4, 0);
        uint seed = 2463534242;
        for (int i = 0; i < px.Length; i += 4)
        {
            seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
            int n = (int)(seed % 5) - 2;
            for (int k = 0; k < 3; k++) px[i + k] = (byte)Math.Clamp(px[i + k] + n, 0, 255);
        }
        var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4);
        b.Freeze();
        return b;
    }

    private static Color Mix(Color a, Color b, double k) => Color.FromRgb((byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));
    private static Color A(Color c, double a) => Color.FromArgb((byte)(255 * a), c.R, c.G, c.B);
    private static Brush Vertical(params (Color c, double at)[] stops) => new LinearGradientBrush(new GradientStopCollection(stops.Select(s => new GradientStop(s.c, s.at))), 90);

    // ------------------------------------------------------------ Aurore : voiles de lumière sur un ciel de nuit

    private static void Aurora(DrawingContext dc, Color accent, int w, int h)
    {
        Color night = Color.FromRgb(0x0E, 0x0B, 0x26), teal = Color.FromRgb(0x2E, 0xC4, 0xC9), rose = Color.FromRgb(0xF2, 0x7A, 0xB8);
        dc.DrawRectangle(Vertical((night, 0), (Mix(night, accent, 0.30), 0.65), (Mix(night, teal, 0.35), 1)), null, new Rect(0, 0, w, h));
        void Glow(double x, double y, double rx, double ry, Color c, double a) =>
            dc.DrawEllipse(new RadialGradientBrush(new GradientStopCollection { new(A(c, a), 0), new(A(c, a * 0.45), 0.5), new(A(c, 0), 1) }), null, new Point(x * w, y * h), rx * w, ry * h);
        Glow(0.18, 0.72, 0.5, 0.62, accent, 0.75);
        Glow(0.86, 0.18, 0.46, 0.55, teal, 0.5);
        Glow(0.62, 0.95, 0.5, 0.5, teal, 0.6);
        Glow(0.46, 0.28, 0.36, 0.42, rose, 0.28);

        // Les voiles : des bandes ondulées, lumineuses en bas, qui s'effacent vers le haut
        void Veil(double y, double amp, double phase, double height, Color c, double a)
        {
            var g = new StreamGeometry();
            using (var s = g.Open())
            {
                double Y(double x) => (y + amp * Math.Sin(x * 5.2 + phase) + amp * 0.5 * Math.Sin(x * 11 + phase * 2.3)) * h;
                s.BeginFigure(new Point(0, Y(0)), true, true);
                for (int i = 1; i <= 80; i++) s.LineTo(new Point(i / 80.0 * w, Y(i / 80.0)), false, true);
                for (int i = 80; i >= 0; i--) s.LineTo(new Point(i / 80.0 * w, Y(i / 80.0) - height * h * (0.75 + 0.25 * Math.Sin(i / 80.0 * 7 + phase))), false, true);
            }
            dc.DrawGeometry(Vertical((A(c, 0), 0), (A(c, a * 0.35), 0.55), (A(c, a), 0.97), (A(c, 0), 1)), null, g);
        }
        Veil(0.60, 0.07, 0.4, 0.55, accent, 0.50);
        Veil(0.74, 0.06, 2.1, 0.45, teal, 0.45);
        Veil(0.88, 0.05, 4.0, 0.38, Mix(accent, rose, 0.5), 0.35);
    }

    // ------------------------------------------------------------ Néon : soleil et grille lumineuse

    private static void Neon(DrawingContext dc, Color accent, int w, int h)
    {
        Color dark = Color.FromRgb(0x07, 0x06, 0x10), violet = Color.FromRgb(0x5B, 0x2E, 0xFF);
        double hz = h * 0.64, r = h * 0.20, cx = w / 2.0;
        dc.DrawRectangle(Vertical((dark, 0), (Mix(dark, violet, 0.16), 0.75), (Mix(dark, accent, 0.28), 1)), null, new Rect(0, 0, w, hz));
        dc.DrawEllipse(new RadialGradientBrush(A(accent, 0.45), A(accent, 0)), null, new Point(cx, hz), r * 3.4, r * 2.6);
        // Le soleil, coupé de bandes sombres de plus en plus épaisses
        var sun = new EllipseGeometry(new Point(cx, hz - r * 0.35), r, r);
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, hz)));
        dc.DrawGeometry(Vertical((Mix(accent, Color.FromRgb(0xFF, 0xC8, 0x5A), 0.65), 0), (accent, 0.7), (Mix(accent, violet, 0.5), 1)), null, sun);
        dc.PushClip(sun);
        for (int i = 0; i < 6; i++)
            dc.DrawRectangle(new SolidColorBrush(Mix(dark, accent, 0.10)), null, new Rect(cx - r, hz - r * 0.62 + i * r * 0.13, r * 2, r * (0.012 + i * 0.010)));
        dc.Pop();
        dc.Pop();
        // Le sol et sa grille en perspective
        dc.DrawRectangle(Vertical((Mix(dark, accent, 0.22), 0), (dark, 0.7)), null, new Rect(0, hz, w, h - hz));
        double pen = Math.Max(0.6, h / 900.0);
        for (int i = 0; i <= 14; i++)
        {
            double k = i / 14.0, y = hz + (h - hz) * k * k;
            dc.DrawLine(new Pen(new SolidColorBrush(A(accent, 0.25 + 0.45 * k)), pen), new Point(0, y), new Point(w, y));
        }
        var rays = new LinearGradientBrush(A(accent, 0.15), A(accent, 0.65), 90) { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, hz), EndPoint = new Point(0, h) };
        for (int i = -24; i <= 24; i++)
            dc.DrawLine(new Pen(rays, pen), new Point(cx + i * w * 0.028, hz), new Point(cx + i * w * 0.16, h));
        dc.DrawRectangle(new SolidColorBrush(A(Mix(accent, Colors.White, 0.55), 0.9)), null, new Rect(0, hz - pen, w, pen * 2));
    }

    // ------------------------------------------------------------ Rétro : les années 2000 (ciel, colline, bulles brillantes)

    private static void Retro(DrawingContext dc, Color accent, int w, int h)
    {
        Color sky = Mix(Color.FromRgb(0x1C, 0x6F, 0xE0), accent, 0.35), aqua = Color.FromRgb(0x5F, 0xD0, 0xF5), lime = Color.FromRgb(0x9B, 0xD6, 0x2E), grass = Color.FromRgb(0x2F, 0x8A, 0x1E);
        var rnd = new Random(2001); // toujours le même dessin
        dc.DrawRectangle(Vertical((Mix(sky, Colors.Black, 0.28), 0), (sky, 0.30), (Mix(aqua, sky, 0.35), 0.58), (Mix(aqua, Colors.White, 0.60), 0.80)), null, new Rect(0, 0, w, h));
        void Glow(double x, double y, double rx, double ry, Color c, double a) =>
            dc.DrawEllipse(new RadialGradientBrush(new GradientStopCollection { new(A(c, a), 0), new(A(c, a * 0.40), 0.45), new(A(c, 0), 1) }), null, new Point(x, y), rx, ry);
        Glow(w * 0.88, h * 0.06, h * 0.75, h * 0.75, Colors.White, 0.55); // le soleil, hors du cadre

        // Les nuages : des bouffées rondes, plus denses au milieu et plates en dessous
        void Cloud(double x, double y, double size, double a)
        {
            for (int i = 0; i < 46; i++)
            {
                double k = rnd.NextDouble() * 2 - 1, up = (1 - k * k) * rnd.NextDouble();
                double r = size * (0.12 + 0.17 * (1 - Math.Abs(k)) * (0.5 + rnd.NextDouble() * 0.5));
                Glow(x + k * size, y - up * size * 0.30, r * 1.35, r, Mix(Colors.White, sky, up < 0.15 ? 0.10 : 0), a);
            }
        }
        Cloud(w * 0.17, h * 0.34, h * 0.26, 0.42);
        Cloud(w * 0.34, h * 0.50, h * 0.17, 0.32);
        Cloud(w * 0.73, h * 0.40, h * 0.30, 0.40);
        Cloud(w * 0.94, h * 0.54, h * 0.18, 0.34);
        Cloud(w * 0.53, h * 0.60, h * 0.14, 0.26);

        // Les rubans de lumière
        void Ribbon(double y, double amp, double phase, double thick, double a)
        {
            var g = new StreamGeometry();
            using (var s = g.Open())
            {
                double Y(double x, double d) => (y + amp * Math.Sin(x * 3.4 + phase + d * 0.35) - d * thick * Math.Sin(x * Math.PI)) * h;
                s.BeginFigure(new Point(0, Y(0, 0)), true, true);
                for (int i = 1; i <= 90; i++) s.LineTo(new Point(i / 90.0 * w, Y(i / 90.0, 0)), false, true);
                for (int i = 90; i >= 0; i--) s.LineTo(new Point(i / 90.0 * w, Y(i / 90.0, 1)), false, true);
            }
            dc.DrawGeometry(Vertical((A(Colors.White, a), 0), (A(Colors.White, 0.02), 1)), null, g);
        }
        Ribbon(0.50, 0.13, 0.6, 0.16, 0.30);
        Ribbon(0.56, 0.10, 1.5, 0.10, 0.24);

        // Deux collines, la plus proche éclairée par le soleil
        Geometry Hill(double y, double amp, double phase)
        {
            var g = new StreamGeometry();
            using (var s = g.Open())
            {
                s.BeginFigure(new Point(0, h), true, true);
                for (int i = 0; i <= 120; i++) s.LineTo(new Point(i / 120.0 * w, (y - amp * Math.Sin(i / 120.0 * 3.5 + phase)) * h), false, true);
                s.LineTo(new Point(w, h), false, true);
            }
            g.Freeze();
            return g;
        }
        Brush Slope(double top, Color a, Color b, Color c) => new LinearGradientBrush(new GradientStopCollection { new(a, 0), new(b, 0.35), new(c, 1) })
            { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, top * h), EndPoint = new Point(0, h) };
        dc.DrawGeometry(Slope(0.70, Mix(lime, aqua, 0.35), Mix(grass, aqua, 0.22), grass), null, Hill(0.80, 0.07, 2.2));
        var near = Hill(0.84, 0.10, -0.35);
        dc.DrawGeometry(Slope(0.74, Mix(lime, Colors.White, 0.18), Mix(lime, grass, 0.45), Mix(grass, Colors.Black, 0.35)), null, near);
        dc.PushClip(near);
        for (int i = 0; i < 16; i++) // ombres et lumières douces dans l'herbe
            Glow(rnd.NextDouble() * w, h * (0.80 + 0.2 * rnd.NextDouble()), w * (0.08 + 0.10 * rnd.NextDouble()), h * 0.035, i % 2 == 0 ? lime : Mix(grass, Colors.Black, 0.5), 0.28);
        dc.Pop();

        // Les bulles : bord clair, reflet en haut, lueur en bas
        void Bubble(double x, double y, double r)
        {
            var c = new Point(x, y);
            dc.DrawEllipse(new RadialGradientBrush(new GradientStopCollection { new(A(Colors.White, 0.02), 0), new(A(aqua, 0.10), 0.70), new(A(Colors.White, 0.55), 0.97), new(A(Colors.White, 0.25), 1) }), null, c, r, r);
            dc.DrawEllipse(Vertical((A(Colors.White, 0.75), 0), (A(Colors.White, 0.05), 1)), null, new Point(x, y - r * 0.46), r * 0.66, r * 0.40);
            Glow(x, y + r * 0.62, r * 0.55, r * 0.28, Mix(aqua, Colors.White, 0.5), 0.6);
        }
        foreach (var (x, y, r) in new[] { (0.065, 0.66, 0.060), (0.115, 0.52, 0.026), (0.035, 0.46, 0.016), (0.905, 0.71, 0.046), (0.955, 0.60, 0.022), (0.865, 0.60, 0.014), (0.30, 0.22, 0.013), (0.66, 0.20, 0.018) })
            Bubble(x * w, y * h, r * h);
    }
}
