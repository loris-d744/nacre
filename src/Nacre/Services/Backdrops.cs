using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nacre.Services;

/// <summary>
/// Les fonds d'écran des ambiances, dessinés par Nacre (aucune image dans le programme). Ils suivent la couleur du thème.
/// Seul le bureau de Nacre change : le fond de Windows et Wallpaper Engine ne sont jamais touchés.
/// </summary>
public static class Backdrops
{
    /// <summary>
    /// Fonds connus. « » = pas de fond d'ambiance : celui de l'utilisateur. « neon » n'a plus d'ambiance pour l'instant,
    /// mais un style déjà enregistré avec ce fond doit continuer à marcher.
    /// </summary>
    public static readonly IReadOnlyList<string> Ids = new[] { "aurora", "neon", "retro" };

    private static readonly Dictionary<string, ImageSource> Thumbs = new();

    /// <summary>Petite image gardée en mémoire, pour les aperçus des Paramètres (vidée à leur fermeture).</summary>
    public static ImageSource? Thumb(string id, Color accent)
    {
        if (!Ids.Contains(id)) return null;
        var key = id + accent;
        if (!Thumbs.TryGetValue(key, out var img)) Thumbs[key] = img = Draw(id, accent, 640, 360)!;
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
                default: return null;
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

    // ------------------------------------------------------------ Rétro : l'écran d'un vieux terminal

    private static void Retro(DrawingContext dc, Color accent, int w, int h)
    {
        Color black = Color.FromRgb(0x05, 0x08, 0x06);
        dc.DrawRectangle(new SolidColorBrush(Mix(black, accent, 0.05)), null, new Rect(0, 0, w, h));
        dc.DrawEllipse(new RadialGradientBrush(A(accent, 0.15), A(accent, 0)), null, new Point(w / 2.0, h / 2.0), w * 0.62, h * 0.8);
        // Un quadrillage discret et les lignes de balayage de l'écran
        double cell = h / 18.0, pen = Math.Max(0.5, h / 1400.0);
        var grid = new Pen(new SolidColorBrush(A(accent, 0.07)), pen);
        for (double x = (w / 2.0) % cell; x < w; x += cell) dc.DrawLine(grid, new Point(x, 0), new Point(x, h));
        for (double y = 0; y < h; y += cell) dc.DrawLine(grid, new Point(0, y), new Point(w, y));
        double line = Math.Max(2, Math.Round(h / 270.0));
        var scan = new SolidColorBrush(Color.FromArgb(0x38, 0, 0, 0));
        for (double y = 0; y < h; y += line * 2) dc.DrawRectangle(scan, null, new Rect(0, y, w, line));
        dc.DrawRectangle(new RadialGradientBrush(new GradientStopCollection { new(Color.FromArgb(0, 0, 0, 0), 0.6), new(Color.FromArgb(0x90, 0, 0, 0), 1) }) { RadiusX = 0.75, RadiusY = 0.75 }, null, new Rect(0, 0, w, h));
    }
}
