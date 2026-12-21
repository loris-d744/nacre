using System.Windows;

namespace Nacre.Services;

/// <summary>Les effets des fenêtres : comment une fenêtre apparaît, disparaît, va vers son icône ou change de place.</summary>
public enum WindowFx
{
    /// <summary>Grandit un peu en apparaissant (Nacre).</summary>
    Zoom,
    /// <summary>Monte un peu en apparaissant (Aurore).</summary>
    Rise,
    Fade,
    /// <summary>Arrive du bas (ou y redescend en se réduisant).</summary>
    Slide,
    /// <summary>Jaillit de plus loin, avec un rebond.</summary>
    Pop,
    /// <summary>Rétrécit en volant vers l'icône (ou en sort).</summary>
    Fly,
    /// <summary>S'efface sur place en rétrécissant à peine.</summary>
    Sink,
    /// <summary>S'aspire en entonnoir dans l'icône (option avancée).</summary>
    Genie,
    /// <summary>Se couche en arrière comme une carte (option avancée, fermeture).</summary>
    Tilt,
    /// <summary>Glisse d'une place à l'autre (rangement, agrandir).</summary>
    Move,
}

/// <summary>
/// Un morceau de l'image d'une fenêtre à poser à l'écran : <paramref name="Source"/> dans l'image (en pixels de la fenêtre),
/// <paramref name="Dest"/> à l'écran, et son opacité. Un effet simple n'a qu'un morceau ; le génie et la bascule découpent
/// la fenêtre en bandes.
/// </summary>
public readonly record struct FxPiece(Rect Source, Rect Dest, double Opacity);

/// <summary>
/// Les calculs des animations de fenêtres, sans fenêtre (testés par <c>--tests</c>). Tout est décrit par la
/// <b>présence</b> <c>v</c> : 1 = la fenêtre est à sa place, 0 = elle a disparu (ou est dans son icône, ou à son ancienne place
/// pour <see cref="WindowFx.Move"/>). Une ouverture fait aller v de 0 à 1, une fermeture de 1 à 0. Un ressort peut dépasser 1.
/// </summary>
public static class WindowFxMath
{
    /// <summary>Le nombre de morceaux de l'effet (bandes du génie et de la bascule).</summary>
    public static int PiecesOf(WindowFx fx) => fx switch { WindowFx.Genie => 40, WindowFx.Tilt => 24, _ => 1 };

    /// <summary>
    /// Une image de l'animation. <paramref name="size"/> : taille de l'image de la fenêtre ; <paramref name="win"/> : sa place à
    /// l'écran ; <paramref name="other"/> : l'icône (réduction, génie, sortie de l'icône) ou l'ancienne place (<see cref="WindowFx.Move"/>).
    /// <paramref name="into"/> doit avoir au moins <see cref="PiecesOf"/> cases ; un morceau caché a une opacité nulle.
    /// </summary>
    public static void Frame(WindowFx fx, double v, Size size, Rect win, Rect other, FxPiece[] into)
    {
        var all = new Rect(0, 0, size.Width, size.Height);
        double fade = Math.Clamp(v, 0, 1);
        switch (fx)
        {
            case WindowFx.Genie: Genie(v, size, win, other, into); return;
            case WindowFx.Tilt: Tilt(v, size, win, into); return;
            case WindowFx.Zoom: into[0] = new(all, Scale(win, 0.86 + 0.14 * v), Math.Clamp(v * 1.6, 0, 1)); return;
            case WindowFx.Pop: into[0] = new(all, Scale(win, 0.55 + 0.45 * v), Math.Clamp(v * 2.2, 0, 1)); return;
            case WindowFx.Sink: into[0] = new(all, Scale(win, 0.9 + 0.1 * v), fade); return;
            case WindowFx.Fade: into[0] = new(all, win, fade); return;
            case WindowFx.Rise:
            {
                var r = Scale(win, 0.97 + 0.03 * v);
                r.Offset(0, (1 - v) * Math.Min(48, win.Height * 0.1));
                into[0] = new(all, r, Math.Clamp(v * 1.3, 0, 1));
                return;
            }
            case WindowFx.Slide:
            {
                var r = win;
                r.Offset(0, (1 - v) * Math.Min(win.Height * 0.5, 320));
                into[0] = new(all, r, Math.Clamp(v * 2.5, 0, 1));
                return;
            }
            case WindowFx.Fly:
                into[0] = new(all, Lerp(Fit(win, other), win, v), Math.Clamp(v * 4, 0, 1)); // s'efface en arrivant dans l'icône
                return;
            default: // Move
                into[0] = new(all, Lerp(other, win, v), 1);
                return;
        }
    }

    /// <summary>Agrandit ou rétrécit autour du centre.</summary>
    public static Rect Scale(Rect r, double s)
    {
        if (s <= 0) return new Rect(r.X + r.Width / 2, r.Y + r.Height / 2, 0, 0);
        double w = r.Width * s, h = r.Height * s;
        return new Rect(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
    }

    public static Rect Lerp(Rect a, Rect b, double t) => new(
        a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t,
        Math.Max(0, a.Width + (b.Width - a.Width) * t), Math.Max(0, a.Height + (b.Height - a.Height) * t));

    /// <summary>La plus grande place aux proportions de <paramref name="win"/> dans l'icône, au milieu.</summary>
    public static Rect Fit(Rect win, Rect icon)
    {
        if (win.Width <= 0 || win.Height <= 0) return icon;
        double s = Math.Min(icon.Width / win.Width, icon.Height / win.Height), w = win.Width * s, h = win.Height * s;
        return new Rect(icon.X + (icon.Width - w) / 2, icon.Y + (icon.Height - h) / 2, w, h);
    }

    private static double Smooth(double t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }

    /// <summary>
    /// Le génie : les bords de la fenêtre se resserrent vers l'icône (d'abord en bas, comme un entonnoir), puis le contenu
    /// y glisse et disparaît. Icône au-dessus (barre en haut) : la même chose à l'envers.
    /// </summary>
    private static void Genie(double v, Size size, Rect win, Rect icon, FxPiece[] into)
    {
        int n = PiecesOf(WindowFx.Genie);
        double q = 1 - Math.Clamp(v, 0, 1); // 0 = fenêtre, 1 = dans l'icône
        double bend = Smooth(q / 0.55), slide = Smooth((q - 0.3) / 0.7);
        bool down = icon.Y + icon.Height / 2 >= win.Y + win.Height / 2;
        // Tout est calculé « vers le bas » ; vers le haut, les hauteurs sont retournées
        double top = down ? win.Top : -win.Bottom, h = win.Height;
        double mouth = down ? icon.Top : -icon.Bottom, drain = down ? icon.Bottom : -icon.Top;
        if (mouth < top + h * 0.2) mouth = top + h * 0.2; // icône à côté de la fenêtre : l'entonnoir reste visible
        if (drain < mouth) drain = mouth;
        double shift = slide * (drain - top);
        double opacity = Math.Clamp(q > 0.9 ? (1 - q) / 0.1 : 1, 0, 1);

        for (int i = 0; i < n; i++)
        {
            double u0 = (double)i / n, u1 = (double)(i + 1) / n;
            double y0 = Math.Round(top + u0 * h + shift), y1 = Math.Round(top + u1 * h + shift);
            if (y0 >= drain || y1 <= y0) { into[i] = new(Rect.Empty, Rect.Empty, 0); continue; }
            double cut = y1 > drain ? (drain - y0) / (y1 - y0) : 1; // la partie déjà entrée dans l'icône est cachée
            double yEnd = y0 + (y1 - y0) * cut, mid = (y0 + yEnd) / 2;
            double k = Smooth((mid - top) / Math.Max(1, mouth - top)) * bend;
            double left = Math.Round(win.Left + (icon.Left - win.Left) * k), right = Math.Round(win.Right + (icon.Right - win.Right) * k);
            if (right - left < 1) right = left + 1;
            // Morceau de l'image : bande i (retournée si on monte)
            double s0 = u0, s1 = u0 + (u1 - u0) * cut;
            var src = down
                ? new Rect(0, s0 * size.Height, size.Width, (s1 - s0) * size.Height)
                : new Rect(0, (1 - s1) * size.Height, size.Width, (s1 - s0) * size.Height);
            var dst = down ? new Rect(left, y0, right - left, yEnd - y0) : new Rect(left, -yEnd, right - left, yEnd - y0);
            into[i] = new(src, dst, opacity);
        }
    }

    /// <summary>La bascule : la fenêtre se couche en arrière autour de son bord du bas, en perspective, et s'efface.</summary>
    private static void Tilt(double v, Size size, Rect win, FxPiece[] into)
    {
        int n = PiecesOf(WindowFx.Tilt);
        double q = 1 - Math.Clamp(v, 0, 1);
        double angle = q * 80 * Math.PI / 180, cos = Math.Cos(angle), sin = Math.Sin(angle);
        double f = Math.Max(win.Width, win.Height) * 1.6, cx = win.X + win.Width / 2, bottom = win.Bottom;
        double opacity = Math.Clamp(1 - q * q * 1.1, 0, 1);
        // Hauteur à l'écran d'une ligne de la fenêtre (d = distance au bord du bas)
        double Y(double d) => bottom - d * cos * f / (f + d * sin);
        for (int i = 0; i < n; i++)
        {
            double u0 = (double)i / n, u1 = (double)(i + 1) / n; // u = 0 en haut
            double d0 = (1 - u0) * win.Height, d1 = (1 - u1) * win.Height;
            double y0 = Math.Round(Y(d0)), y1 = Math.Round(Y(d1));
            double scale = f / (f + (d0 + d1) / 2 * sin), half = win.Width / 2 * scale;
            var src = new Rect(0, u0 * size.Height, size.Width, (u1 - u0) * size.Height);
            into[i] = y1 <= y0 ? new(Rect.Empty, Rect.Empty, 0) : new(src, new Rect(Math.Round(cx - half), y0, Math.Max(1, Math.Round(2 * half)), y1 - y0), opacity);
        }
    }

    // ------------------------------------------------------------ choix

    /// <summary>L'effet d'ouverture et de fermeture d'après le choix « Ouverture » et les mouvements de l'ambiance (« auto »).</summary>
    public static WindowFx OpenFx(string style, string motion) => style switch
    {
        "zoom" or "retro" => WindowFx.Zoom,
        "rise" => WindowFx.Rise,
        "fade" => WindowFx.Fade,
        "slide" => WindowFx.Slide,
        "pop" => WindowFx.Pop,
        _ => motion == "soft" ? WindowFx.Rise : WindowFx.Zoom,
    };

    /// <summary>Animation saccadée en quelques images (style Rétro, ou « auto » avec des mouvements vifs ou secs).</summary>
    public static int StepsOf(string style, string motion) =>
        style == "retro" || style is "auto" or "" && motion is "sharp" or "stepped" ? 6 : 0;

    /// <summary>L'effet de réduction : le choix « Réduction » ; le génie (option avancée) remplace « Vole vers l'icône » seulement.</summary>
    public static WindowFx MinimizeFx(string style, bool genie) => style switch
    {
        "fade" => WindowFx.Sink,
        "drop" => WindowFx.Slide,
        _ => genie ? WindowFx.Genie : WindowFx.Fly,
    };

    /// <summary>Les choix proposés dans les Paramètres (nom affiché, valeur enregistrée).</summary>
    public static readonly (string Name, string Id)[] OpenStyles =
    {
        ("Selon l'ambiance", "auto"), ("Zoom doux", "zoom"), ("Monte un peu", "rise"), ("Fondu", "fade"),
        ("Glisse depuis le bas", "slide"), ("Rebond", "pop"), ("Rétro, en quelques images", "retro"),
    };

    public static readonly (string Name, string Id)[] MinimizeStyles =
    {
        ("Vole vers l'icône", "fly"), ("Fondu sur place", "fade"), ("Descend et s'efface", "drop"),
    };
}
