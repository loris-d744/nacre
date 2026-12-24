using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Nacre.Views;

/// <summary>
/// Surface « verre liquide » : le fond d'écran situé derrière est flouté et éclairci,
/// avec un liseré lumineux et un reflet en haut, comme le verre de macOS / iOS.
/// Le flou est fait à partir de l'image de fond du bureau (<see cref="Backdrop"/>).
/// </summary>
[ContentProperty(nameof(Body))]
public class Glass : Grid
{
    /// <summary>L'élément qui sert de fond (l'image du bureau).</summary>
    public static FrameworkElement? Backdrop { get; set; }

    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(
        nameof(CornerRadius), typeof(double), typeof(Glass),
        new FrameworkPropertyMetadata(28.0, (d, _) => ((Glass)d).UpdateShape()));

    public double CornerRadius { get => (double)GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }

    public static readonly DependencyProperty TintProperty = DependencyProperty.Register(
        nameof(Tint), typeof(double), typeof(Glass), new FrameworkPropertyMetadata(1.0, (d, _) => ((Glass)d).UpdateTint()));

    /// <summary>Intensité du voile blanc (1 = normal, plus haut = verre plus dépoli).</summary>
    public double Tint { get => (double)GetValue(TintProperty); set => SetValue(TintProperty, value); }

    public static readonly DependencyProperty BlurOpacityProperty = DependencyProperty.Register(
        nameof(BlurOpacity), typeof(double), typeof(Glass), new FrameworkPropertyMetadata(1.0, (d, _) => { var g = (Glass)d; if (g._real != null) g._real.Opacity = g.BlurOpacity; }));

    /// <summary>Opacité du flou de Windows sous un verre flottant, pour l'ouvrir ou le fermer en fondu.</summary>
    public double BlurOpacity { get => (double)GetValue(BlurOpacityProperty); set => SetValue(BlurOpacityProperty, value); }

    // --- Apparence propre à ce verre (la barre) : les autres verres gardent les valeurs par défaut ---
    private double _fade = 1, _extraTint;
    private string _rimStyle = "thin";

    /// <summary>Opacité du verre (0 à 1), sans toucher à son contenu. À 0 le verre est invisible (fond <c>Background</c> seul, pour garder les clics).</summary>
    public double Fade { get => _fade; set { value = Math.Clamp(value, 0, 1); if (value == _fade) return; _fade = value; UpdateTint(); SyncReal(); } }
    /// <summary>Couleur du thème en plus (0 à 1) par-dessus le réglage commun.</summary>
    public double ExtraTint { get => _extraTint; set { value = Math.Clamp(value, 0, 1); if (value == _extraTint) return; _extraTint = value; UpdateTint(); } }
    /// <summary>« thin » (liseré lumineux), « none » (aucun) ou « accent » (couleur du thème).</summary>
    public string RimStyle { get => _rimStyle; set { value = value is "none" or "accent" ? value : "thin"; if (value == _rimStyle) return; _rimStyle = value; UpdateTint(); } }
    private double ColorTintNow => _colorTint + (1 - _colorTint) * _extraTint;

    private const double Bleed = 48; // le flou déborde pour ne pas assombrir les bords
    private readonly Rectangle _back;
    private readonly VisualBrush _brush;
    private readonly Border _dark, _tint, _rim, _shine;
    private Brush _thinRim = Brushes.Transparent;
    private UIElement? _body;

    // ------------------------------------------------------------ réglages communs (onglet « Personnaliser »)

    private static double _blur = 38, _frost = 1, _darkness, _colorTint, _rimStrength = 1, _roundness = 1;
    private static Color _tintColor = Colors.White;
    private static string _surface = "glass";
    private static bool _rimAccent;
    private static double _clarity = 0.67;

    /// <summary>Thème clair : la couleur des surfaces unies, presque blanche, teintée par la couleur du thème et assombrie par « Teinte sombre ».</summary>
    internal static Color LightBase(Color accent, double colorTint, double darkness)
    {
        double k = Math.Clamp(colorTint, 0, 1) * 0.4, d = 1 - Math.Clamp(darkness, 0, 0.6) * 0.45;
        byte M(byte x, byte y) => (byte)((x + (y - x) * k) * d);
        return Color.FromRgb(M(0xF7, accent.R), M(0xF4, accent.G), M(0xF1, accent.B));
    }

    /// <summary>
    /// Thème clair : le voile posé sur le verre. Assez dense pour qu'un texte noir se lise même devant une appli sombre.
    /// </summary>
    internal static Color LightVeil(Color accent, double clarity, double colorTint, double darkness)
    {
        var c = LightBase(accent, colorTint, darkness);
        return Color.FromArgb((byte)(255 * (0.68 + 0.26 * (1 - Math.Clamp(clarity, 0, 1)))), c.R, c.G, c.B);
    }

    /// <summary>Fond uni ou ombré choisi à la place du verre liquide (onglet « Personnaliser »).</summary>
    private static bool Solid => _surface is "solid" or "shaded";
    /// <summary>Verre brillant, façon années 2000 : un reflet net sur la moitié haute, une lueur en bas.</summary>
    private static bool Glossy => _surface == "gloss";

    /// <summary>Opacité de la couleur du thème dans le verre brillant, quand « Couleur dans le verre » est au maximum.</summary>
    internal const double GlossTint = 0xB0;

    private static readonly Brush SoftShine = Frozen(new LinearGradientBrush(
        new GradientStopCollection { new(Color.FromArgb(0x2E, 255, 255, 255), 0), new(Color.FromArgb(0x00, 255, 255, 255), 0.45) },
        new Point(0, 0), new Point(0, 1)));

    private static Brush Frozen(Brush b) { b.Freeze(); return b; }

    /// <summary>Le reflet brillant d'un verre de cette hauteur (sur un grand volet, il reste en haut, comme un bandeau).</summary>
    internal static Brush GlossShine(double height)
    {
        double h = Math.Max(1, height), edge = Math.Min(0.48, 44 / h), glow = 1 - Math.Min(0.4, 40 / h);
        static Color W(byte a) => Color.FromArgb(a, 255, 255, 255);
        return Frozen(new LinearGradientBrush(new GradientStopCollection
        {
            new(W(0x86), 0), new(W(0x3A), edge), new(W(0x06), edge + 0.5 / h), new(W(0x00), glow), new(W(0x30), 1),
        }, new Point(0, 0), new Point(0, 1)));
    }
    private static readonly List<WeakReference<Glass>> All = new();

    // ------------------------------------------------------------ lisibilité : clarté du fond derrière chaque verre du bureau

    private const int MapWidth = 96; // ~36 pixels par case sur un écran de 3440 : à peu près le flou du verre
    private static byte[]? _map;
    private static int _mapHeight;
    /// <summary>Clarté du fond derrière ce verre (0 = noir, 1 = blanc), dans sa partie la plus claire.</summary>
    private double _bright;

    /// <summary>L'image du bureau a changé : relève sa clarté, en tout petit.</summary>
    public static void ReadBackdrop(ImageSource? source)
    {
        (_map, _mapHeight) = MapOf(source);
        foreach (var w in All)
            if (w.TryGetTarget(out var g)) { g._lastView = default; g.UpdateBackdrop(); }
    }

    private static (byte[]? map, int height) MapOf(ImageSource? source)
    {
        try
        {
            if (source is { Width: > 0, Height: > 0 })
            {
                int h = Math.Clamp((int)Math.Round(MapWidth * source.Height / source.Width), 1, 400);
                var v = new DrawingVisual();
                RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.Fant); // moyenne des pixels, pas un sur trente
                using (var dc = v.RenderOpen()) dc.DrawImage(source, new Rect(0, 0, MapWidth, h));
                var small = new System.Windows.Media.Imaging.RenderTargetBitmap(MapWidth, h, 96, 96, PixelFormats.Pbgra32);
                small.Render(v);
                var px = new byte[MapWidth * h * 4];
                small.CopyPixels(px, MapWidth * 4, 0);
                var map = new byte[MapWidth * h];
                for (int i = 0; i < map.Length; i++) map[i] = (byte)(0.0722 * px[i * 4] + 0.7152 * px[i * 4 + 1] + 0.2126 * px[i * 4 + 2]);
                return (map, h);
            }
        }
        catch { } // sans relevé, le verre reste comme il est réglé
        return (null, 0);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ImageSource, Tuple<byte[]?, int>> Maps = new();

    /// <summary>Pour les aperçus des paramètres : clarté d'une image derrière <paramref name="r"/>, quand elle remplit (centrée) une scène de cette taille.</summary>
    internal static double BrightnessIn(ImageSource? source, Size scene, Rect r)
    {
        if (source == null) return 0;
        var (map, rows) = Maps.GetValue(source, s => MapOf(s).ToTuple());
        if (map == null) return 0;
        double k = Math.Max(scene.Width / source.Width, scene.Height / source.Height), w = source.Width * k, h = source.Height * k;
        double x = (r.X - (scene.Width - w) / 2) / w, y = (r.Y - (scene.Height - h) / 2) / h;
        return Brightness(map, MapWidth, rows, new Rect(x, y, r.Width / w, r.Height / h));
    }

    /// <summary>
    /// Le voile sombre d'un widget posé sur un fond de cette clarté (le même calcul pour le bureau et les aperçus).
    /// Le haut du verre est le plus clair : le voile y est plus dense (<paramref name="top"/>, 0 à 255), et le reflet s'y ajoute
    /// (sauf le verre brillant, dont c'est le style).
    /// </summary>
    internal static double AutoDark(double bright, double top, Color veil, double rim, bool glossy)
    {
        double dense = 1 - (1 - Math.Clamp(top / 255, 0, 1)) * (1 - (glossy ? 0 : 0.14 * rim));
        return DarkenFor(bright, dense, (0.2126 * veil.R + 0.7152 * veil.G + 0.0722 * veil.B) / 255);
    }

    /// <summary>Clarté d'un morceau de fond (en parts de l'image, 0 à 1) : on garde les cases claires, car un texte peut tomber dessus.</summary>
    internal static double Brightness(byte[] map, int width, int height, Rect part)
    {
        int x0 = Math.Clamp((int)(part.Left * width), 0, width - 1), x1 = Math.Clamp((int)(part.Right * width), x0, width - 1);
        int y0 = Math.Clamp((int)(part.Top * height), 0, height - 1), y1 = Math.Clamp((int)(part.Bottom * height), y0, height - 1);
        // Compté par clarté, sans liste ni tri : refait à chaque pas quand on glisse un widget
        Span<int> count = stackalloc int[256];
        count.Clear();
        for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) count[map[y * width + x]]++;
        int rank = (int)(((x1 - x0 + 1) * (y1 - y0 + 1) - 1) * 0.95), v = 0;
        for (int seen = count[0]; seen <= rank; seen += count[v]) v++;
        return v / 255.0;
    }

    /// <summary>
    /// Voile sombre à poser pour qu'un texte blanc se lise : le verre ne dépasse pas ce gris (contraste d'environ 6 pour 1).
    /// 0 si le fond est déjà assez sombre. <paramref name="veil"/> et <paramref name="veilLight"/> : opacité et clarté du voile du verre.
    /// </summary>
    internal static double DarkenFor(double bright, double veil, double veilLight)
    {
        const double target = 0.4;
        if (bright <= 0.01 || veil >= 1) return 0;
        double allowed = Math.Max(0, target - veil * veilLight) / (1 - veil);
        return Math.Clamp(1 - allowed / bright, 0, 0.88);
    }

    /// <summary>Change l'aspect de tous les verres, tout de suite.</summary>
    public static void Configure(double blur, double frost, double darkness, Color tint, double colorTint, double rim, double roundness, string surface = "glass", bool rimAccent = false)
    {
        _clarity = 1 - frost / 3;
        (_blur, _frost, _darkness, _tintColor, _colorTint, _rimStrength, _roundness) = (blur, frost, darkness, tint, colorTint, rim, roundness);
        _rimAccent = rimAccent;
        _surface = surface is "solid" or "shaded" or "gloss" ? surface : "glass";
        All.RemoveAll(w => !w.TryGetTarget(out _));
        foreach (var w in All)
            if (w.TryGetTarget(out var g)) { g.UpdateTint(); g.UpdateShape(); g._lastView = default; g.UpdateBackdrop(); }
    }

    // ------------------------------------------------------------ ombres (réglage « Ombre »)

    private static double _shadowFactor = 1;
    private static readonly List<(WeakReference<DropShadowEffect> effect, double baseOpacity)> Shadows = new();

    /// <summary>
    /// Range l'ombre portée d'un élément parmi celles que règle « Ombre » (docks, barre, volets, widgets).
    /// Son opacité d'origine est gardée : l'ombre choisie la multiplie (0,42 = comme avant).
    /// </summary>
    public static void Track(UIElement element)
    {
        if (element.Effect is not DropShadowEffect e) return;
        if (e.IsFrozen) element.Effect = e = e.Clone();
        if (Shadows.Any(s => s.effect.TryGetTarget(out var x) && ReferenceEquals(x, e))) return;
        Shadows.RemoveAll(s => !s.effect.TryGetTarget(out _));
        Shadows.Add((new WeakReference<DropShadowEffect>(e), e.Opacity));
        e.Opacity = Math.Min(1, e.Opacity * _shadowFactor);
    }

    /// <summary>Change la force de toutes les ombres rangées (0 à 1 ; <see cref="Nacre.Services.ThemeSettings.DefaultShadow"/> = comme avant).</summary>
    public static void SetShadow(double strength)
    {
        _shadowFactor = Math.Clamp(strength, 0, 1) / Nacre.Services.ThemeSettings.DefaultShadow;
        Shadows.RemoveAll(s => !s.effect.TryGetTarget(out _));
        foreach (var (effect, baseOpacity) in Shadows)
            if (effect.TryGetTarget(out var e)) e.Opacity = Math.Min(1, baseOpacity * _shadowFactor);
    }

    /// <summary>
    /// Ombre d'un verre flottant : on ne garde que ce qui dépasse autour du verre. Pleine, elle se verrait
    /// à travers (le verre flottant laisse voir ce qui est derrière lui).
    /// </summary>
    public static void HollowShadow(System.Windows.Controls.Border shadow)
    {
        Track(shadow);
        void Cut()
        {
            double w = shadow.ActualWidth, h = shadow.ActualHeight, r = shadow.CornerRadius.TopLeft;
            if (w <= 0 || h <= 0) return;
            shadow.Clip = new CombinedGeometry(GeometryCombineMode.Exclude,
                new RectangleGeometry(new Rect(-120, -120, w + 240, h + 240)),
                new RectangleGeometry(new Rect(0, 0, w, h), r, r));
        }
        shadow.SizeChanged += (_, _) => Cut();
        System.ComponentModel.DependencyPropertyDescriptor.FromProperty(System.Windows.Controls.Border.CornerRadiusProperty, typeof(System.Windows.Controls.Border))
            .AddValueChanged(shadow, (_, _) => Cut());
        Cut();
    }

    /// <summary>Facteur d'arrondi choisi (1 = normal), pour les éléments qui accompagnent le verre (ombres…).</summary>
    public static double Roundness => _roundness;

    public Glass()
    {
        _brush = new VisualBrush { ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
        _back = new Rectangle
        {
            Margin = new Thickness(-Bleed),
            Fill = _brush,
            Effect = new BlurEffect { Radius = 38, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance },
            IsHitTestVisible = false,
        };
        _dark = new Border { IsHitTestVisible = false };
        _tint = new Border { IsHitTestVisible = false };
        _shine = new Border
        {
            IsHitTestVisible = false,
            Background = SoftShine,
        };
        _rim = new Border
        {
            IsHitTestVisible = false,
            BorderThickness = new Thickness(1.2),
            BorderBrush = _thinRim = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new(Color.FromArgb(0xC0, 255, 255, 255), 0),
                    new(Color.FromArgb(0x26, 255, 255, 255), 0.38),
                    new(Color.FromArgb(0x14, 255, 255, 255), 0.62),
                    new(Color.FromArgb(0x70, 255, 255, 255), 1),
                },
                new Point(0, 0), new Point(1, 1)),
        };
        Children.Add(_back);
        Children.Add(_dark);
        Children.Add(_tint);
        Children.Add(_shine);
        Children.Add(_rim);
        All.Add(new WeakReference<Glass>(this));
        UpdateTint();
        UpdateShape();
        SizeChanged += (_, _) => { UpdateShape(); UpdateBackdrop(); };
        LayoutUpdated += (_, _) => UpdateBackdrop();
        IsVisibleChanged += (_, _) => { if (!IsVisible) _real?.Hide(); else UpdateBackdrop(); };
        Unloaded += (_, _) => { _real?.Dispose(); _real = null; _lastView = default; };
    }

    /// <summary>Le contenu posé sur le verre.</summary>
    public UIElement? Body
    {
        get => _body;
        set
        {
            if (_body != null) Children.Remove(_body);
            _body = value;
            if (value != null) Children.Insert(Children.IndexOf(_rim), value); // sous le liseré
        }
    }

    private void UpdateTint()
    {
        if (Solid)
        {
            // Fond uni (ou légèrement ombré) : gris foncé, teinté de la couleur du thème selon le réglage
            _back.Visibility = Visibility.Collapsed;
            _real?.Hide();
            Color Blend(Color a, Color b, double k) => Color.FromRgb((byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));
            var base0 = Blend(Color.FromRgb(0x26, 0x27, 0x30), _tintColor, ColorTintNow * 0.55);
            base0 = Ink.Light ? LightBase(_tintColor, ColorTintNow, _darkness) : Blend(base0, Colors.Black, _darkness);
            _tint.Background = _surface == "shaded"
                ? new LinearGradientBrush(new GradientStopCollection { new(Blend(base0, Colors.White, 0.10), 0), new(Blend(base0, Colors.Black, Ink.Light ? 0.1 : 0.28), 1) }, new Point(0, 0), new Point(0, 1))
                : new SolidColorBrush(base0);
            _dark.Background = null;
            _rim.Opacity = _shine.Opacity = _rimStrength * (_surface == "shaded" ? 0.8 : 0.45);
            ApplyFade();
            return;
        }
        _back.Visibility = _real == null ? Visibility.Visible : Visibility.Collapsed;
        // Voile : blanc (verre dépoli), plus ou moins teinté de la couleur du thème
        double strength = Tint * _frost;
        double ct = ColorTintNow;
        double top = Math.Max(0x2A * strength, 0x78 * ct), bottom = Math.Max(0x12 * strength, 0x50 * ct);
        if (Glossy) (top, bottom) = (Math.Max(top, GlossTint * ct), Math.Max(bottom, GlossTint * ct)); // couleur franche, comme un bouton brillant
        double hue = Math.Min(1, ct * 1.6); // la couleur prend vite le dessus sur le blanc
        byte Mix(byte channel) => (byte)Math.Round(255 + (channel - 255) * hue);
        Color veil(double alpha) => Color.FromArgb((byte)Math.Clamp(alpha, 0, 255), Mix(_tintColor.R), Mix(_tintColor.G), Mix(_tintColor.B));
        _tint.Background = new LinearGradientBrush(
            new GradientStopCollection { new(veil(top), 0), new(veil(bottom), 1) },
            new Point(0, 0), new Point(0, 1));
        _dark.Background = Ink.Light ? new SolidColorBrush(LightVeil(_tintColor, _clarity, ColorTintNow, _darkness)) : Dark();
        Brush? Dark()
        {
            double d = Math.Max(_darkness, AutoDark(_bright, top, veil(255), _rimStrength, Glossy));
            return d > 0 ? new SolidColorBrush(Color.FromArgb((byte)(d * 255), 0, 0, 0)) : null;
        }
        if (_back.Effect is BlurEffect blur) blur.Radius = _blur;
        _rim.Opacity = _shine.Opacity = _rimStrength;
        ApplyFade();
    }

    /// <summary>Opacité et liseré propres à ce verre (voir <see cref="Fade"/>, <see cref="RimStyle"/>).</summary>
    private void ApplyFade()
    {
        _back.Opacity = _dark.Opacity = _tint.Opacity = _fade;
        _rim.Opacity *= _fade;
        _shine.Opacity *= _fade;
        if (_rimStyle == "none") _rim.Opacity = 0;
        if (_rimStyle == "accent" || _rimAccent && _rimStyle == "thin")
        {
            _rim.BorderBrush = new SolidColorBrush(_tintColor);
            _rim.BorderThickness = new Thickness(1.5);
            _rim.Opacity = _fade;
        }
        else
        {
            _rim.BorderThickness = new Thickness(1.2);
            _rim.BorderBrush = _thinRim;
        }
    }

    private void UpdateShape()
    {
        double radius = CornerRadius * _roundness;
        var r = new System.Windows.CornerRadius(radius);
        _shine.Background = Glossy ? GlossShine(ActualHeight) : SoftShine;
        _dark.CornerRadius = _tint.CornerRadius = _rim.CornerRadius = _shine.CornerRadius = r;
        Clip = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight), radius, radius);
    }

    private Rect _lastView;
    private BlurBehind? _real;

    /// <summary>
    /// Verre posé dans une autre fenêtre que le bureau (dock, petits docks, volets) : il passe au-dessus
    /// des applis, donc c'est Windows qui floute ce qu'il y a vraiment derrière lui.
    /// </summary>
    private bool Floating => Backdrop == null || !SameWindow();

    /// <summary>Recale le flou de Windows sous chaque verre flottant (après un déplacement, une animation…).</summary>
    public static void SyncFloating(bool restack = false)
    {
        foreach (var w in All)
            if (w.TryGetTarget(out var g) && g._real != null) g.SyncReal(restack);
    }

    private static long _followUntil;

    /// <summary>Suit les verres flottants image par image pendant une animation (le dock qui sort ou rentre).</summary>
    public static void Follow(int milliseconds)
    {
        bool running = _followUntil > Environment.TickCount64;
        _followUntil = Math.Max(_followUntil, Environment.TickCount64 + milliseconds);
        if (!running) CompositionTarget.Rendering += OnFollow;
    }

    private static void OnFollow(object? s, EventArgs e)
    {
        SyncFloating();
        if (Environment.TickCount64 > _followUntil) { CompositionTarget.Rendering -= OnFollow; SyncFloating(); }
    }

    private bool _suspended;

    /// <summary>Verre effacé pour un moment (le dock pendant que le panneau est déplié) : le flou de Windows dessous aussi.</summary>
    public bool Suspended
    {
        get => _suspended;
        set { _suspended = value; if (value) _real?.Hide(); else SyncReal(restack: true); }
    }

    private void SyncReal(bool restack = false)
    {
        if (_real == null) return;
        if (Solid) { _real.Hide(); return; }
        if (_suspended) { _real.Hide(); return; }
        if (_fade <= 0.02) { _real.Hide(); return; }
        if (!IsVisible || ActualWidth <= 0 || PresentationSource.FromVisual(this) is not System.Windows.Interop.HwndSource src) { _real.Hide(); return; }
        Point p, q;
        try { (p, q) = (PointToScreen(new Point(0, 0)), PointToScreen(new Point(ActualWidth, ActualHeight))); }
        catch { _real.Hide(); return; }
        double scale = Math.Abs(q.X - p.X) / ActualWidth;
        int radius = (int)Math.Round(CornerRadius * _roundness * scale);
        _real.Place(src.Handle, (int)Math.Round(Math.Min(p.X, q.X)), (int)Math.Round(Math.Min(p.Y, q.Y)),
            (int)Math.Round(Math.Abs(q.X - p.X)), (int)Math.Round(Math.Abs(q.Y - p.Y)), radius, restack);
    }

    /// <summary>Recadre le fond flouté sur la portion d'écran située derrière le verre.</summary>
    private void UpdateBackdrop()
    {
        if (ActualWidth <= 0 || !IsVisible || PresentationSource.FromVisual(this) == null) return;
        if (Solid) { _real?.Hide(); return; }
        if (Floating)
        {
            if (_real == null)
            {
                _real = new BlurBehind { Opacity = BlurOpacity };
                _back.Visibility = Visibility.Collapsed; // plus besoin de l'image du bureau floutée
                _back.Effect = null;
                _brush.Visual = null;
            }
            SyncReal();
            return;
        }
        if (Backdrop == null || PresentationSource.FromVisual(Backdrop) == null) return;
        Point p, q;
        try
        {
            // Les deux coins : le verre peut être agrandi ou réduit (petits docks à 75 %)
            Point a = new(-Bleed, -Bleed), b = new(ActualWidth + Bleed, ActualHeight + Bleed);
            if (SameWindow())
            {
                var t = TransformToVisual(Backdrop);
                (p, q) = (t.Transform(a), t.Transform(b));
            }
            else
            {
                // Autre fenêtre (le dock) : on passe par la position à l'écran
                (p, q) = (Backdrop.PointFromScreen(PointToScreen(a)), Backdrop.PointFromScreen(PointToScreen(b)));
            }
        }
        catch { return; }
        var view = new Rect(p, q);
        if (view == _lastView) return;
        _lastView = view;
        if (_brush.Visual != Backdrop) _brush.Visual = Backdrop;
        _brush.Viewbox = view;

        // Fond clair derrière le verre : il s'assombrit de lui-même
        double bright = 0;
        if (_map != null && Backdrop.ActualWidth > 0 && Backdrop.ActualHeight > 0)
        {
            double w = Backdrop.ActualWidth, h = Backdrop.ActualHeight;
            var part = new Rect(new Point((p.X + Bleed) / w, (p.Y + Bleed) / h), new Point(Math.Max(p.X + Bleed, q.X - Bleed) / w, Math.Max(p.Y + Bleed, q.Y - Bleed) / h));
            bright = Brightness(_map, MapWidth, _mapHeight, part);
        }
        if (Math.Abs(bright - _bright) < 0.01) return;
        _bright = bright;
        UpdateTint();
    }

    private bool SameWindow() => Window.GetWindow(this) is Window w && Window.GetWindow(Backdrop!) == w;
}

