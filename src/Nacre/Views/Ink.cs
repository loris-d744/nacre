using System.Windows.Media;
using Nacre.Services;

namespace Nacre.Views;

/// <summary>
/// L'encre : la couleur des textes, des icônes et des voiles discrets posés sur les surfaces de Nacre. Blanche d'habitude,
/// noire avec un thème clair (<see cref="ThemeSettings.Light"/>). Les pinceaux sont partagés et changent de couleur sur place :
/// tout ce qui les utilise suit en direct. Ne jamais les figer (<c>Freeze</c>) ni les prendre hors du fil de l'interface.
/// Dans le XAML : <c>{DynamicResource Ink26}</c> (voir <see cref="Theme"/>).
/// Restent en vrai blanc : ce qui est posé sur la couleur du thème, sur une image ou sur un voile toujours sombre.
/// </summary>
public static class Ink
{
    private static readonly Color Dark = Color.FromRgb(0x17, 0x13, 0x14);
    private static readonly Dictionary<byte, SolidColorBrush> Inks = new();
    private static readonly Dictionary<(byte, Color), SolidColorBrush> Wells = new();
    private static SolidColorBrush? _on;

    /// <summary>Thème clair en ce moment : textes noirs.</summary>
    public static bool Light { get; private set; }

    /// <summary>
    /// Couleur de l'encre, avec cette opacité (pensée pour le blanc sur fond sombre). En noir sur clair, les voiles discrets
    /// paraissent plus lourds et les textes adoucis plus pâles : les premiers sont allégés, les seconds renforcés.
    /// </summary>
    public static Color Of(bool light, byte alpha)
    {
        if (!light) return Color.FromArgb(alpha, 255, 255, 255);
        double a = alpha < 0x50 ? alpha * 0.7 : alpha >= 0x90 ? alpha + (255 - alpha) * 0.4 : alpha;
        return Color.FromArgb((byte)a, Dark.R, Dark.G, Dark.B);
    }

    /// <summary>
    /// Couleur d'un creux ou d'un voile qui aide à lire l'encre : noir (ou <paramref name="dark"/>) d'habitude, blanc et plus dense en clair.
    /// </summary>
    public static Color WellOf(bool light, byte alpha, Color dark) =>
        light ? Color.FromArgb((byte)Math.Min(255, alpha * 1.7), 0xFF, 0xFC, 0xF8) : Color.FromArgb(alpha, dark.R, dark.G, dark.B);

    public static SolidColorBrush A(byte alpha) => Inks.TryGetValue(alpha, out var b) ? b : Inks[alpha] = new SolidColorBrush(Of(Light, alpha));

    /// <summary>L'encre pleine : textes et icônes.</summary>
    public static SolidColorBrush Full => A(0xFF);

    /// <summary>Ce qui se lit sur un fond d'encre pleine (bouton lecture, bouton principal).</summary>
    public static SolidColorBrush On => _on ??= new SolidColorBrush(OnOf(Light));
    public static Color OnOf(bool light) => light ? Colors.White : Color.FromRgb(0x11, 0x11, 0x11);

    /// <summary>Un creux (champ de saisie) ou un voile sous du texte.</summary>
    public static SolidColorBrush Well(byte alpha, byte r = 0, byte g = 0, byte b = 0)
    {
        var dark = Color.FromRgb(r, g, b);
        return Wells.TryGetValue((alpha, dark), out var x) ? x : Wells[(alpha, dark)] = new SolidColorBrush(WellOf(Light, alpha, dark));
    }

    /// <summary>L'encre d'un thème précis (aperçus des Paramètres) : elle ne change pas avec le thème en cours.</summary>
    public static SolidColorBrush For(ThemeSettings t, byte alpha) => new(Of(t.Light, alpha));

    internal static void Set(bool light)
    {
        if (light == Light) return;
        Light = light;
        foreach (var (a, b) in Inks) b.Color = Of(light, a);
        foreach (var ((a, dark), b) in Wells) b.Color = WellOf(light, a, dark);
        if (_on != null) _on.Color = OnOf(light);
    }
}
