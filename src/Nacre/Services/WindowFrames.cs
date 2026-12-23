using System.Windows;
using System.Windows.Media;
using static Nacre.Native.NativeMethods;

namespace Nacre.Services;

/// <summary>
/// L'habillage des fenêtres des autres applis, par Windows lui-même (DWM) : contour de la fenêtre active à la couleur de
/// l'ambiance, coins selon l'arrondi de l'ambiance, et (option avancée) barre de titre teintée. Rien n'est dessiné par Nacre
/// et l'intérieur des applis n'est pas touché.
/// <para>Tout ce qui est changé est noté : <see cref="Stop"/> le remet comme Windows l'avait. Si Nacre plante, la marque
/// « frames » de <c>a-remettre.json</c> fait tout remettre au démarrage suivant (<see cref="RecoverAfterCrash"/>).</para>
/// </summary>
public static class WindowFrames
{
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWA_BORDER_COLOR = 34, DWMWA_CAPTION_COLOR = 35, DWMWA_TEXT_COLOR = 36;
    /// <summary>« Comme Windows l'aurait fait » pour les couleurs (DWMWA_COLOR_DEFAULT).</summary>
    private const int ColorDefault = unchecked((int)0xFFFFFFFF);

    private static IntPtr _bordered;
    private static int _borderColor = ColorDefault;
    private static int _corner; // 0 = comme Windows (rond)
    private static int _caption = ColorDefault;
    private static readonly HashSet<IntPtr> _cornered = new(), _captioned = new();
    private static bool _started;

    /// <summary>Option avancée : la barre de titre des fenêtres prend une teinte de l'ambiance.</summary>
    public static bool Caption { get; private set; }

    public static void Start()
    {
        if (_started) return;
        _started = true;
        FullScreen.Foreground += OnForeground;
        Theme.Changed += Refresh;
        Refresh();
    }

    /// <summary>Nacre se ferme : tout est remis comme Windows l'avait.</summary>
    public static void Stop()
    {
        if (!_started) return;
        _started = false;
        FullScreen.Foreground -= OnForeground;
        Theme.Changed -= Refresh;
        ResetBorder();
        foreach (var h in _cornered) SetInt(h, DWMWA_WINDOW_CORNER_PREFERENCE, 0);
        foreach (var h in _captioned) { SetInt(h, DWMWA_CAPTION_COLOR, ColorDefault); SetInt(h, DWMWA_TEXT_COLOR, ColorDefault); }
        _cornered.Clear();
        _captioned.Clear();
        (_corner, _caption, _borderColor) = (0, ColorDefault, ColorDefault);
        Recovery.Set("frames", null);
    }

    /// <summary>Option avancée « barre de titre teintée ».</summary>
    public static void SetCaption(bool on)
    {
        Caption = on;
        Refresh();
    }

    /// <summary>L'arrondi des coins pour une ambiance : droits, petits, ou ronds comme Windows (0).</summary>
    public static int CornerOf(double roundness) => roundness < 0.35 ? 1 /* DWMWCP_DONOTROUND */ : roundness < 0.8 ? 3 /* DWMWCP_ROUNDSMALL */ : 0;

    /// <summary>Couleur au format de Windows (0x00BBGGRR).</summary>
    public static int ColorRef(Color c) => c.R | c.G << 8 | c.B << 16;

    /// <summary>Les réglages ou l'ambiance ont changé : on remet chaque fenêtre déjà habillée à jour, sans en chercher d'autres.</summary>
    public static void Refresh()
    {
        if (!_started) return;
        var t = Theme.Current;

        int corner = t.WindowCorners ? CornerOf(t.Roundness) : 0;
        if (corner != _corner)
        {
            _corner = corner;
            foreach (var h in _cornered) SetInt(h, DWMWA_WINDOW_CORNER_PREFERENCE, corner);
            if (corner == 0) _cornered.Clear();
            else EnumWindows((h, _) => { Dress(h); return true; }, IntPtr.Zero); // les fenêtres déjà ouvertes prennent les nouveaux coins
        }

        int caption = Caption ? ColorRef(CaptionColor(t)) : ColorDefault;
        if (caption != _caption)
        {
            _caption = caption;
            foreach (var h in _captioned) { SetInt(h, DWMWA_CAPTION_COLOR, caption); SetInt(h, DWMWA_TEXT_COLOR, Caption ? CaptionText : ColorDefault); }
            if (!Caption) _captioned.Clear();
            else EnumWindows((h, _) => { Dress(h); return true; }, IntPtr.Zero);
        }

        int border = t.WindowBorder ? ColorRef(Theme.AccentOf(t)) : ColorDefault;
        if (border != _borderColor)
        {
            ResetBorder();
            _borderColor = border;
        }
        if (_bordered == IntPtr.Zero) OnForeground(GetForegroundWindow());
        Mark();
    }

    /// <summary>Le texte des barres de titre : clair, ou presque noir avec un thème clair.</summary>
    private static int CaptionText => Nacre.Views.Ink.Light ? 0x00141317 : 0x00F2F2F2;

    /// <summary>La teinte des barres de titre : le fond des panneaux de l'ambiance, opaque.</summary>
    private static Color CaptionColor(ThemeSettings t)
    {
        if (Application.Current?.Resources["PanelBack"] is SolidColorBrush b) return Color.FromRgb(b.Color.R, b.Color.G, b.Color.B);
        return Color.FromRgb(0x1B, 0x1D, 0x24);
    }

    private static void OnForeground(IntPtr h)
    {
        if (!_started || h == IntPtr.Zero) return;
        // Une fenêtre de Nacre (recherche, volet…) passe devant : la fenêtre d'avant garde son contour
        if (GetWindowThreadProcessId(h, out uint pid) != 0 && pid == (uint)Environment.ProcessId && !WindowTracker.IsOwn(h)) return;
        if (h != _bordered) ResetBorder();
        if (!WindowSnap.IsAppWindow(h) || FullScreen.Active && h == FullScreen.Window) return;
        Dress(h);
        if (_borderColor != ColorDefault && SetInt(h, DWMWA_BORDER_COLOR, _borderColor)) _bordered = h;
        Mark();
    }

    /// <summary>Coins et barre de titre d'une fenêtre (contour : seulement la fenêtre active).</summary>
    private static void Dress(IntPtr h)
    {
        if (_corner == 0 && _caption == ColorDefault) return;
        if (!WindowSnap.IsAppWindow(h)) return;
        if (_corner != 0 && !_cornered.Contains(h) && SetInt(h, DWMWA_WINDOW_CORNER_PREFERENCE, _corner)) _cornered.Add(h);
        // Jamais sur l'explorateur de Nacre : il dessine sa barre lui-même, celle de Windows se verrait derrière les onglets
        if (_caption != ColorDefault && !WindowTracker.IsOwn(h) && !_captioned.Contains(h) && SetInt(h, DWMWA_CAPTION_COLOR, _caption))
        {
            SetInt(h, DWMWA_TEXT_COLOR, CaptionText);
            _captioned.Add(h);
        }
        if (_cornered.Count + _captioned.Count > 256) Prune();
    }

    private static void ResetBorder()
    {
        if (_bordered != IntPtr.Zero) SetInt(_bordered, DWMWA_BORDER_COLOR, ColorDefault);
        _bordered = IntPtr.Zero;
    }

    /// <summary>Oublie les fenêtres fermées.</summary>
    private static void Prune()
    {
        _cornered.RemoveWhere(h => !IsWindow(h));
        _captioned.RemoveWhere(h => !IsWindow(h));
    }

    /// <summary>
    /// Note qu'une fenêtre a été habillée. La marque reste jusqu'à <see cref="Stop"/> : l'enlever dès que la fenêtre active perd son
    /// contour réécrirait le fichier à chaque clic sur le bureau (une marque en trop ne fait que tout remettre après un plantage).
    /// </summary>
    private static void Mark()
    {
        if (_bordered != IntPtr.Zero || _cornered.Count > 0 || _captioned.Count > 0) Recovery.Set("frames", 1);
    }

    /// <summary>Nacre s'est arrêté sans remettre les fenêtres comme avant : on remet celles qui sont encore ouvertes.</summary>
    internal static void RecoverAfterCrash()
    {
        if (Recovery.Get("frames") == null) return;
        EnumWindows((h, _) =>
        {
            if (!WindowSnap.IsAppWindow(h)) return true;
            SetInt(h, DWMWA_BORDER_COLOR, ColorDefault);
            SetInt(h, DWMWA_WINDOW_CORNER_PREFERENCE, 0);
            SetInt(h, DWMWA_CAPTION_COLOR, ColorDefault);
            SetInt(h, DWMWA_TEXT_COLOR, ColorDefault);
            return true;
        }, IntPtr.Zero);
        Recovery.Set("frames", null);
    }

    /// <summary>Change un réglage de la fenêtre ; faux si Windows refuse (fenêtre administrateur, fermée…).</summary>
    private static bool SetInt(IntPtr h, int attr, int value) => DwmSetWindowAttribute(h, attr, ref value, sizeof(int)) == 0;
}
