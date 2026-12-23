using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Nacre.Views;

namespace Nacre.Services;

/// <summary>
/// Applique l'onglet « Personnaliser » à tout Nacre, en direct : couleur du thème,
/// verre liquide (flou, transparence, teinte, reflets, arrondi) et taille du dock.
/// </summary>
public static class Theme
{
    public static readonly Color DefaultAccent = Color.FromRgb(0x5B, 0x7C, 0xFA);

    /// <summary>« normal », « reduced » ou « none » : ressorts et rebonds, fondus courts seulement, ou rien.</summary>
    public static string Animations => Current.Animations;
    /// <summary>Ouverture des volets : en fondu, ou d'un coup si les animations sont coupées.</summary>
    public static System.Windows.Controls.Primitives.PopupAnimation Flyout => NoAnimation ? System.Windows.Controls.Primitives.PopupAnimation.None : System.Windows.Controls.Primitives.PopupAnimation.Fade;
    /// <summary>Plus aucun ressort ni rebond (réduit ou aucune animation).</summary>
    public static bool NoSpring => Current.Animations != "normal";
    /// <summary>Aucune animation : tout change d'un coup.</summary>
    public static bool NoAnimation => Current.Animations == "none";

    /// <summary>Les réglages appliqués en ce moment (aperçu compris).</summary>
    public static ThemeSettings Current { get; private set; } = new();

    /// <summary>Le dock et les panneaux se remettent à jour (taille des icônes, arrondi…).</summary>
    public static event Action? Changed;

    /// <summary>À appeler une fois au démarrage, avant d'ouvrir les fenêtres.</summary>
    public static void Init(ThemeSettings t)
    {
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            // La couleur d'accent de Windows a changé : on suit si c'est le réglage choisi
            if (Current.Accent == "windows") Application.Current.Dispatcher.BeginInvoke(() => Apply(Current));
        };
        Apply(t);
    }

    public static void Apply(ThemeSettings t)
    {
        Current = t.Copy();
        var c = AccentOf(t);
        SetBrush("Accent", c);
        SetBrush("AccentSoft", Color.FromArgb(0x40, c.R, c.G, c.B));
        SetBrush("AccentHover", Color.FromArgb(0x33, c.R, c.G, c.B));
        SetInk(t.Light);
        SetPanels(t, c);

        SetFont(t.UiFont);
        Glass.SetShadow(t.Shadow);
        Glass.Configure(
            blur: Math.Clamp(t.Blur, 0, 60),
            frost: (1 - Math.Clamp(t.Clarity, 0, 1)) * 3,
            darkness: Math.Clamp(t.Darkness, 0, 0.6),
            tint: c,
            colorTint: Math.Clamp(t.ColorTint, 0, 1),
            rim: Math.Clamp(t.Rim, 0, 1),
            roundness: Math.Clamp(t.Roundness, 0.1, 1.4),
            surface: t.Surface,
            rimAccent: t.RimAccent);
        Changed?.Invoke();
    }

    private static readonly Dictionary<string, byte> InkKeys = new()
    {
        ["TextMain"] = 0xF2, ["TextDim"] = 0xA6, ["Hover"] = 0x1F, ["Pressed"] = 0x33, ["Glass"] = 0x24, ["GlassBorder"] = 0x30,
        ["Ink14"] = 0x14, ["Ink1A"] = 0x1A, ["Ink1F"] = 0x1F, ["Ink22"] = 0x22, ["Ink26"] = 0x26, ["Ink2E"] = 0x2E,
        ["Ink33"] = 0x33, ["Ink38"] = 0x38, ["Ink40"] = 0x40, ["Ink4D"] = 0x4D, ["InkD9"] = 0xD9, ["InkF2"] = 0xF2,
        ["InkFF"] = 0xFF,
    };

    /// <summary>Textes blancs, ou noirs avec un thème clair : l'encre du code (<see cref="Ink"/>) et celle du XAML (App.xaml).</summary>
    private static void SetInk(bool light)
    {
        Ink.Set(light);
        foreach (var (key, alpha) in InkKeys) SetBrush(key, Ink.Of(light, alpha));
        SetBrush("OnInk", Ink.OnOf(light));
        SetBrush("InkWell", Ink.WellOf(light, 0x33, Colors.Black));
        SetBrush("EditBack", Ink.WellOf(light, light ? (byte)0x80 : (byte)0x59, Color.FromRgb(0x10, 0x12, 0x18)));
    }

    /// <summary>
    /// Les surfaces pleines (fenêtres, menus, bulles d'aide, boutons) suivent l'ambiance : fond sombre à peine teinté,
    /// bord et arrondi. Avec les réglages par défaut : les couleurs et les formes d'origine.
    /// </summary>
    private static void SetPanels(ThemeSettings t, Color accent)
    {
        Color Tinted(byte r, byte g, byte b)
        {
            double k = Math.Clamp(t.ColorTint, 0, 1) * 0.35, d = 1 - Math.Clamp(t.Darkness, 0, 0.6) * 0.7;
            byte M(byte x, byte y) => (byte)((x + (y - x) * k) * d);
            return Color.FromArgb(0xF2, M(r, accent.R), M(g, accent.G), M(b, accent.B));
        }
        var light = Glass.LightBase(accent, t.ColorTint * 0.6, t.Darkness);
        SetBrush("PanelBack", t.Light ? Color.FromArgb(0xF2, light.R, light.G, light.B) : Tinted(0x1B, 0x1D, 0x24));
        SetBrush("MenuBack", t.Light ? Color.FromArgb(0xF7, light.R, light.G, light.B) : Tinted(0x1E, 0x20, 0x28));
        SetBrush("PanelEdge", t.RimAccent ? Color.FromArgb(0x99, accent.R, accent.G, accent.B) : Ink.Of(t.Light, 0x33));
        // Les arrondis ne dépassent pas leur forme d'origine (une pastille reste une pastille), mais peuvent devenir droits
        double k = Math.Clamp(t.Roundness, 0.1, 1);
        foreach (var (key, radius) in new[] { ("PanelRadius", 14.0), ("MenuRadius", 10), ("ItemRadius", 6), ("ChipRadius", 17), ("SegmentRadius", 20), ("ButtonRadius", 20), ("PrimaryRadius", 12), ("FlatRadius", 10) })
        {
            var r = new CornerRadius(Math.Round(radius * k));
            if (Application.Current.Resources[key] is not CornerRadius old || old != r) Application.Current.Resources[key] = r;
        }
    }

    private static string _font = "";

    /// <summary>Change la police de toute l'interface. « Segoe UI » garde la police habituelle de Windows 11 (Segoe UI Variable).</summary>
    private static void SetFont(string name)
    {
        if (name == _font) return;
        _font = name;
        const string Default = "Segoe UI Variable Display, Segoe UI";
        var family = name.Equals("Segoe UI", StringComparison.OrdinalIgnoreCase) ? Default : name + ", Segoe UI";
        try { Application.Current.Resources["UiFont"] = new FontFamily(family); }
        catch { Application.Current.Resources["UiFont"] = new FontFamily(Default); } // nom de police illisible : police habituelle
    }

    /// <summary>
    /// Remplace le pinceau (WPF fige les couleurs des ressources de l'appli, on ne peut pas les modifier sur place).
    /// Les éléments qui l'utilisent par référence ({DynamicResource}) suivent tout seuls ; les widgets se redessinent.
    /// </summary>
    private static void SetBrush(string key, Color c)
    {
        var res = Application.Current.Resources;
        if (res[key] is SolidColorBrush old && old.Color == c) return;
        var b = new SolidColorBrush(c);
        b.Freeze();
        res[key] = b;
    }

    public static Color AccentOf(ThemeSettings t)
    {
        if (t.Accent == "windows") return WindowsAccent() ?? DefaultAccent;
        try { return (Color)ColorConverter.ConvertFromString(t.Accent); }
        catch { return DefaultAccent; }
    }

    /// <summary>La couleur d'accent choisie dans Windows (Paramètres › Personnalisation › Couleurs).</summary>
    public static Color? WindowsAccent()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (k?.GetValue("AccentColor") is int abgr)
                return Color.FromRgb((byte)(abgr & 0xFF), (byte)((abgr >> 8) & 0xFF), (byte)((abgr >> 16) & 0xFF));
        }
        catch { }
        return null;
    }

    /// <summary>Couleur en texte « #RRGGBB ».</summary>
    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}
