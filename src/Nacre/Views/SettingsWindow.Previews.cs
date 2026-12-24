using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Nacre.Models;
using Nacre.Services;

namespace Nacre.Views;

/// <summary>
/// Paramètres : les petits éléments de mise en page (titre de page, cartes, interrupteurs) et les aperçus en direct
/// (dock et verre, horloge, île et notifications). Les aperçus sont dessinés dans la fenêtre : ils n'enregistrent rien.
/// </summary>
public static partial class SettingsWindow
{
    private static readonly Brush DimText = Ink.A(0xB3);

    // =================================================================== mise en page

    /// <summary>Titre de la page et une phrase qui dit à quoi elle sert.</summary>
    private static StackPanel PageHeader(string title, string subtitle) => new()
    {
        Margin = new Thickness(0, 0, 0, 14),
        Children =
        {
            new TextBlock { Text = title, FontSize = 22, FontWeight = FontWeights.SemiBold },
            new TextBlock { Text = subtitle, FontSize = 13, Foreground = DimText, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) },
        },
    };

    /// <summary>Une carte arrondie : un titre, une phrase d'explication (facultative), puis ses réglages.</summary>
    private static Border Card(string? title, string? hint, params UIElement[] content)
    {
        var sp = new StackPanel();
        if (title != null) sp.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold });
        if (hint != null) sp.Children.Add(new TextBlock { Text = hint, FontSize = 12, Foreground = DimText, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        var body = new StackPanel { Margin = new Thickness(0, title != null || hint != null ? 8 : 0, 0, 0) };
        foreach (var c in content) body.Children.Add(c);
        sp.Children.Add(body);
        return new Border
        {
            Background = Ink.A(0x0E), BorderBrush = Ink.A(0x1C), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(0, 0, 0, 10), Child = sp,
        };
    }

    /// <summary>Petit intitulé au-dessus d'un groupe de choix, dans une carte.</summary>
    private static TextBlock SubLabel(string text) => new() { Text = text, FontSize = 13, Foreground = DimText, Margin = new Thickness(0, 10, 0, 5), TextWrapping = TextWrapping.Wrap };

    /// <summary>Un réglage sur une ligne : le nom (et une explication) à gauche, le contrôle à droite.</summary>
    private static Grid LabeledRow(string label, string? hint, FrameworkElement control)
    {
        var g = new Grid { Margin = new Thickness(0, 5, 0, 5) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        text.Children.Add(new TextBlock { Text = label, FontSize = 14, TextWrapping = TextWrapping.Wrap });
        if (hint != null) text.Children.Add(new TextBlock { Text = hint, FontSize = 12, Foreground = DimText, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        control.VerticalAlignment = VerticalAlignment.Center;
        System.Windows.Automation.AutomationProperties.SetName(control, T(label));
        Grid.SetColumn(control, 1);
        g.Children.Add(text);
        g.Children.Add(control);
        return g;
    }

    private static Grid SwitchRow(string label, string? hint, bool on, Action<bool> onChange)
    {
        var sw = new Switch(on);
        sw.Toggled += onChange;
        return LabeledRow(label, hint, sw);
    }

    /// <summary>Interrupteur allumé / éteint (allumé = couleur du thème). Un clic dessus ne déplace pas la fenêtre.</summary>
    private sealed class Switch : Border
    {
        private readonly Border _knob;
        public bool IsOn { get; private set; }
        public event Action<bool>? Toggled;

        public Switch(bool on)
        {
            Width = 44; Height = 24; CornerRadius = new CornerRadius(12); Cursor = Cursors.Hand; BorderThickness = new Thickness(1);
            _knob = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            Child = _knob;
            MouseLeftButtonDown += (_, e) => e.Handled = true;
            MouseLeftButtonUp += (_, e) => { e.Handled = true; Flip(); };
            Focusable = true; // au clavier : Tab puis Espace
            FocusVisualStyle = null;
            KeyDown += (_, e) => { if (e.Key == Key.Space) { e.Handled = true; Flip(); } };
            IsKeyboardFocusedChanged += (_, _) => Set(IsOn);
            Set(on);
        }

        private void Flip() { Set(!IsOn); Toggled?.Invoke(IsOn); }

        /// <summary>Change l'interrupteur sans prévenir (<see cref="Toggled"/> ne part que d'un geste).</summary>
        public void Set(bool on)
        {
            IsOn = on;
            if (on) { SetResourceReference(BackgroundProperty, "Accent"); BorderBrush = Brushes.Transparent; }
            else { Background = Ink.A(0x24); BorderBrush = Ink.A(0x40); }
            if (IsKeyboardFocused) BorderBrush = Ink.Full;
            _knob.Margin = new Thickness(on ? 23 : 3, 0, 0, 0);
            _knob.Opacity = on ? 1 : 0.75;
        }

        /// <summary>Un lecteur d'écran l'annonce comme un interrupteur, avec son nom et son état.</summary>
        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        private sealed class Peer : System.Windows.Automation.Peers.FrameworkElementAutomationPeer, System.Windows.Automation.Provider.IToggleProvider
        {
            public Peer(Switch s) : base(s) { }
            private Switch S => (Switch)Owner;
            protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() => System.Windows.Automation.Peers.AutomationControlType.CheckBox;
            protected override string GetClassNameCore() => nameof(Switch);
            protected override bool IsControlElementCore() => true;
            public override object? GetPattern(System.Windows.Automation.Peers.PatternInterface p) => p == System.Windows.Automation.Peers.PatternInterface.Toggle ? this : base.GetPattern(p);
            public System.Windows.Automation.ToggleState ToggleState => S.IsOn ? System.Windows.Automation.ToggleState.On : System.Windows.Automation.ToggleState.Off;
            public void Toggle() => S.Dispatcher.BeginInvoke(S.Flip);
        }
    }

    /// <summary>
    /// Emplacement d'un aperçu, redessiné à chaque changement de réglage (<paramref name="refresh"/>) ;
    /// un aperçu caché (autre onglet) ne se redessine qu'en redevenant visible.
    /// </summary>
    private static Border LiveHolder(Func<FrameworkElement> make, List<Action> refresh)
    {
        var holder = new Border { Margin = new Thickness(0, 0, 0, 12), HorizontalAlignment = HorizontalAlignment.Center, Child = make() };
        bool stale = false;
        void Draw()
        {
            if (!holder.IsVisible) { stale = true; return; }
            holder.Child = make();
            stale = false;
        }
        holder.IsVisibleChanged += (_, _) => { if (holder.IsVisible && stale) Draw(); };
        refresh.Add(Draw);
        return holder;
    }

    // =================================================================== aperçus

    private const double SceneW = 560, SceneH = 210;
    private static (string? path, ImageSource? img) _wpCache;

    private static ImageSource? _userWp;

    /// <summary>L'image de fond des aperçus : le fond de Nacre choisi, sinon l'image perso choisie, sinon le fond de Windows.</summary>
    private static ImageSource? PreviewWallpaper(string? custom, ThemeSettings t)
    {
        if (Backdrops.Thumb(t.Backdrop, Theme.AccentOf(t)) is { } drawn) return drawn;
        if (custom != null && File.Exists(custom))
        {
            if (_wpCache.path != custom) _wpCache = (custom, CoverService.LoadFile(custom, 900));
            return _wpCache.img;
        }
        if (Theme.Current.Backdrop.Length == 0) return (Glass.Backdrop as Image)?.Source;
        // Le bureau montre un fond d'ambiance en ce moment : on va chercher celui de l'utilisateur
        return _userWp ??= (LiveWallpaper.IsRunning ? LiveWallpaper.Snapshot() : null)
            ?? (Native.NativeMethods.GetWallpaperPath() is string p ? CoverService.LoadFile(p, 900) : null);
    }

    /// <summary>Le fond d'un aperçu : le fond d'écran, sinon un dégradé de la couleur du thème avec quelques taches de couleur.</summary>
    private static FrameworkElement Backdrop(ImageSource? wallpaper, Color accent)
    {
        var g = new Grid { Width = SceneW, Height = SceneH };
        if (wallpaper != null)
        {
            g.Children.Add(new Image { Source = wallpaper, Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            return g;
        }
        g.Background = new LinearGradientBrush(Color.FromRgb((byte)(accent.R * 0.5), (byte)(accent.G * 0.5), (byte)(accent.B * 0.5)), Color.FromRgb(0x12, 0x13, 0x1A), 35);
        var c = new Canvas();
        void Blob(double x, double y, double d, Color col) { var e = new System.Windows.Shapes.Ellipse { Width = d, Height = d, Fill = new SolidColorBrush(col) }; Canvas.SetLeft(e, x); Canvas.SetTop(e, y); c.Children.Add(e); }
        Blob(60, 40, 120, Color.FromArgb(0xB0, accent.R, accent.G, accent.B));
        Blob(330, 90, 170, Color.FromArgb(0x90, 0xF5, 0x9E, 0x3B));
        Blob(200, 140, 110, Color.FromArgb(0x90, 0x3F, 0xC2, 0x7A));
        g.Children.Add(c);
        return g;
    }

    /// <summary>Cadre arrondi commun aux aperçus.</summary>
    private static Border SceneFrame(Grid scene) => new()
    {
        CornerRadius = new CornerRadius(12), ClipToBounds = true, BorderBrush = Ink.A(0x33), BorderThickness = new Thickness(1),
        Child = scene, Width = SceneW + 2, Height = SceneH + 2,
    };

    /// <summary>
    /// Dessine une plaque de verre (ou de fond uni) à l'emplacement <paramref name="r"/> de l'aperçu, avec les mêmes
    /// réglages que les vrais docks : flou du fond, voile blanc ou coloré, teinte sombre, liseré, arrondi et ombre.
    /// Un widget (<paramref name="widget"/>) s'assombrit en plus sur un fond clair, comme sur le bureau.
    /// </summary>
    private static void GlassPlate(Grid scene, ThemeSettings t, Rect r, double radius, ImageSource? wallpaper, double sceneH = SceneH, bool widget = false)
    {
        var accent = Theme.AccentOf(t);
        radius = Math.Min(r.Height / 2, radius * Math.Clamp(t.Roundness, 0.1, 1.4));
        FrameworkElement At(FrameworkElement e) { e.Width = r.Width; e.Height = r.Height; e.HorizontalAlignment = HorizontalAlignment.Left; e.VerticalAlignment = VerticalAlignment.Top; e.Margin = new Thickness(r.X, r.Y, 0, 0); return e; }

        if (t.Shadow > 0)
            scene.Children.Add(At(new Border
            {
                CornerRadius = new CornerRadius(radius), Background = Ui.B("#01000000"),
                Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Direction = 270, Opacity = 0.55 * Math.Clamp(t.Shadow, 0, 1) },
            }));

        Color Blend(Color a, Color b, double k) => Color.FromRgb((byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));
        if (t.Surface is "glass" or "gloss")
        {
            // Le fond, flouté, seulement sous la plaque
            var blurred = Backdrop(wallpaper, accent);
            blurred.Height = sceneH;
            blurred.Effect = new BlurEffect { Radius = Math.Clamp(t.Blur, 0, 60) * 0.6 };
            scene.Children.Add(new Grid { Clip = new RectangleGeometry(r, radius, radius), Children = { blurred } });
            double strength = (1 - Math.Clamp(t.Clarity, 0, 1)) * 3, ct = Math.Clamp(t.ColorTint, 0, 1);
            double top = Math.Max(0x2A * strength, 0x78 * ct), bottom = Math.Max(0x12 * strength, 0x50 * ct);
            if (t.Surface == "gloss") (top, bottom) = (Math.Max(top, Glass.GlossTint * ct), Math.Max(bottom, Glass.GlossTint * ct));
            double hue = Math.Min(1, ct * 1.6);
            byte Mix(byte channel) => (byte)Math.Round(255 + (channel - 255) * hue);
            Color Veil(double alpha) => Color.FromArgb((byte)Math.Clamp(alpha, 0, 255), Mix(accent.R), Mix(accent.G), Mix(accent.B));
            if (t.Light) scene.Children.Add(At(new Border { CornerRadius = new CornerRadius(radius), Background = new SolidColorBrush(Glass.LightVeil(accent, t.Clarity, t.ColorTint, t.Darkness)) }));
            else
            {
                double dark = Math.Clamp(t.Darkness, 0, 0.6);
                if (widget) dark = Math.Max(dark, Glass.AutoDark(Glass.BrightnessIn(wallpaper, new Size(SceneW, sceneH), r), top, Veil(255), Math.Clamp(t.Rim, 0, 1), t.Surface == "gloss"));
                if (dark > 0) scene.Children.Add(At(new Border { CornerRadius = new CornerRadius(radius), Background = new SolidColorBrush(Color.FromArgb((byte)(dark * 255), 0, 0, 0)) }));
            }
            // Le voile par-dessus, comme sur le vrai verre
            scene.Children.Add(At(new Border { CornerRadius = new CornerRadius(radius), Background = new LinearGradientBrush(Veil(top), Veil(bottom), 90) }));
        }
        else
        {
            var base0 = Blend(Color.FromRgb(0x26, 0x27, 0x30), accent, Math.Clamp(t.ColorTint, 0, 1) * 0.55);
            base0 = t.Light ? Glass.LightBase(accent, t.ColorTint, t.Darkness) : Blend(base0, Colors.Black, Math.Clamp(t.Darkness, 0, 0.6));
            Brush fill = t.Surface == "shaded"
                ? new LinearGradientBrush(Blend(base0, Colors.White, 0.10), Blend(base0, Colors.Black, t.Light ? 0.1 : 0.28), 90)
                : new SolidColorBrush(base0);
            scene.Children.Add(At(new Border { CornerRadius = new CornerRadius(radius), Background = fill }));
        }
        if (t.Surface == "gloss") scene.Children.Add(At(new Border { CornerRadius = new CornerRadius(radius), Background = Glass.GlossShine(r.Height), Opacity = Math.Clamp(t.Rim, 0, 1) }));
        double rim = Math.Clamp(t.Rim, 0, 1) * (t.Surface is "glass" or "gloss" ? 1 : t.Surface == "shaded" ? 0.8 : 0.45);
        scene.Children.Add(At(new Border
        {
            CornerRadius = new CornerRadius(radius), BorderThickness = new Thickness(1.2),
            BorderBrush = t.RimAccent ? new SolidColorBrush(accent)
                : new LinearGradientBrush(Color.FromArgb((byte)(0xB0 * rim), 255, 255, 255), Color.FromArgb((byte)(0x30 * rim), 255, 255, 255), 90),
        }));
    }

    /// <summary>Icônes des applis du dock (ou des carrés de couleur si le dock est vide), pour les aperçus.</summary>
    private static List<ImageSource?> DockIcons(int count)
    {
        var list = new List<ImageSource?>();
        try { list.AddRange(App.Current.Library.Dock.Select(a => a.Icon).Where(i => i != null).Take(count)); } catch { }
        while (list.Count < count) list.Add(null);
        return list;
    }

    private static FrameworkElement IconTile(ImageSource? icon, double size, Color fallback) => icon != null
        ? new Image { Source = icon, Width = size, Height = size }
        : new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 4.5), Background = new SolidColorBrush(fallback) };

    /// <summary>
    /// Aperçu du verre et du dock : un morceau de bureau avec un widget et le dock (taille des icônes, grossissement,
    /// petits docks dans les coins), dessinés avec les réglages en cours.
    /// </summary>
    /// <summary>Rangement et habillage : les zones choisies, et deux fenêtres rangées (l'active a le contour et les coins de l'ambiance).</summary>
    private static FrameworkElement WindowsScene(ThemeSettings t, string? customWallpaper)
    {
        var wp = PreviewWallpaper(customWallpaper, t);
        var accent = Theme.AccentOf(t);
        var scene = new Grid { Width = SceneW, Height = SceneH, ClipToBounds = true };
        scene.Children.Add(Backdrop(wp, accent));
        var canvas = new Canvas();
        scene.Children.Add(canvas);

        // Les zones, à la forme de l'écran
        var screen = new Native.NativeMethods.RECT { Right = (int)SystemParameters.PrimaryScreenWidth, Bottom = (int)SystemParameters.PrimaryScreenHeight };
        var layout = SnapZones.Resolve(t.SnapLayout, screen.Right, screen.Bottom);
        var area = new Native.NativeMethods.RECT { Left = 10, Top = 10, Right = (int)SceneW - 10, Bottom = (int)SceneH - 10 };
        var zones = SnapZones.Place(layout, area);
        var radius = new CornerRadius(Math.Round(10 * Math.Clamp(t.Roundness, 0.1, 1)));
        foreach (var z in zones)
        {
            var b = new Border
            {
                Width = z.Right - z.Left - 6, Height = z.Bottom - z.Top - 6, CornerRadius = radius, BorderThickness = new Thickness(1.2),
                BorderBrush = Ui.B("#66FFFFFF"), Background = Ui.B("#30101218"), Opacity = t.Snap ? 1 : 0.35,
            };
            Canvas.SetLeft(b, z.Left + 3); Canvas.SetTop(b, z.Top + 3);
            canvas.Children.Add(b);
        }

        // Deux fenêtres rangées dans les deux premières zones ; la seconde est active
        double corner = WindowFrames.CornerOf(t.Roundness) switch { 1 => 0, 3 => 3, _ => 7 };
        if (!t.WindowCorners) corner = 7;
        var caption = Advanced.IsRunning("frames.caption") || WindowFrames.Caption;
        var panel = (Application.Current.Resources["PanelBack"] as SolidColorBrush)?.Color ?? Color.FromRgb(0x1B, 0x1D, 0x24);
        void Win(Native.NativeMethods.RECT z, bool active)
        {
            double w = z.Right - z.Left - 16, h = z.Bottom - z.Top - 16;
            var title = new Border
            {
                Height = 18, VerticalAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(corner, corner, 0, 0),
                Background = caption ? new SolidColorBrush(Color.FromRgb(panel.R, panel.G, panel.B)) : Ui.B(active ? "#FF2C2C2C" : "#FF262626"),
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 6, 0),
                    Children = { Dot(), Dot(), Dot() },
                },
            };
            var body = new Grid { Children = { new Border { Background = Ui.B("#FF1E1E1E"), CornerRadius = new CornerRadius(corner) }, title } };
            for (int i = 0; i < 4; i++)
                body.Children.Add(new Border { Height = 5, Width = (w - 30) * (1 - i * 0.18), CornerRadius = new CornerRadius(2), Background = Ui.B("#30FFFFFF"), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 32 + i * 13, 0, 0) });
            var frame = new Border
            {
                Width = w, Height = h, CornerRadius = new CornerRadius(corner), BorderThickness = new Thickness(1),
                BorderBrush = active && t.WindowBorder ? new SolidColorBrush(accent) : Ui.B("#40FFFFFF"),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Opacity = active ? 0.55 : 0.3 },
                Child = body, Opacity = active ? 1 : 0.85,
            };
            Canvas.SetLeft(frame, z.Left + 8); Canvas.SetTop(frame, z.Top + 8);
            canvas.Children.Add(frame);
        }
        static Border Dot() => new() { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = Ui.B("#50FFFFFF"), Margin = new Thickness(3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Win(zones[0], false);
        if (zones.Length > 1) Win(zones[1], true);
        return scene;
    }

    /// <summary>
    /// Aperçu des animations des fenêtres : une fenêtre s'ouvre, se réduit dans son icône, en ressort puis se ferme, avec les
    /// effets choisis (et ceux des options avancées). Joué une fois à l'affichage, puis avec le bouton.
    /// </summary>
    /// <param name="focus">« open » ou « min » : on vient de changer ce choix, l'aperçu ne rejoue que cette partie.</param>
    private static FrameworkElement MotionScene(ThemeSettings t, string? customWallpaper, string? focus = null)
    {
        var wp = PreviewWallpaper(customWallpaper, t);
        var accent = Theme.AccentOf(t);
        var scene = new Grid { Width = SceneW, Height = SceneH, ClipToBounds = true };
        scene.Children.Add(Backdrop(wp, accent));
        // Le petit dock et l'icône de l'appli (la fenêtre passe devant le dock)
        var dockRect = new Rect(SceneW / 2 - 70, SceneH - 40, 140, 32);
        GlassPlate(scene, t, dockRect, 14, wp);
        var canvas = new Canvas();
        scene.Children.Add(canvas);
        var icon = new Rect(SceneW / 2 - 12, SceneH - 36, 24, 24);
        var iconDot = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(7), Background = new SolidColorBrush(accent) };
        Canvas.SetLeft(iconDot, icon.X); Canvas.SetTop(iconDot, icon.Y);
        canvas.Children.Add(iconDot);

        // La fenêtre, dessinée une fois en image : l'animation n'en bouge que des morceaux, comme pour les vraies
        var win = new Rect(SceneW / 2 - 120, 22, 240, 130);
        double corner = WindowFrames.CornerOf(t.Roundness) switch { 1 => 0, 3 => 3, _ => 7 };
        if (!t.WindowCorners) corner = 7;
        var mock = new Border
        {
            Width = win.Width, Height = win.Height, CornerRadius = new CornerRadius(corner), Background = Ui.B("#FF1E1E1E"),
            BorderThickness = new Thickness(1), BorderBrush = t.WindowBorder ? new SolidColorBrush(accent) : Ui.B("#40FFFFFF"),
        };
        var inside = new Grid();
        inside.Children.Add(new Border { Height = 18, VerticalAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(corner, corner, 0, 0), Background = Ui.B("#FF2C2C2C") });
        for (int i = 0; i < 5; i++)
            inside.Children.Add(new Border { Height = 6, Width = (win.Width - 40) * (1 - i * 0.15), CornerRadius = new CornerRadius(3), Background = i == 0 ? new SolidColorBrush(accent) : Ui.B("#30FFFFFF"), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(14, 32 + i * 16, 0, 0) });
        mock.Child = inside;
        mock.Measure(new Size(win.Width, win.Height));
        mock.Arrange(new Rect(0, 0, win.Width, win.Height));
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)win.Width * 2, (int)win.Height * 2, 192, 192, PixelFormats.Pbgra32);
        bmp.Render(mock);
        bmp.Freeze();
        var size = new Size(bmp.Width, bmp.Height); // en unités de l'image (le cadrage de l'ImageBrush se compte ainsi, pas en pixels)

        var pieces = new FxPiece[48];
        var rects = new System.Windows.Shapes.Rectangle[48];
        for (int i = 0; i < rects.Length; i++)
        {
            rects[i] = new System.Windows.Shapes.Rectangle { Visibility = Visibility.Collapsed, Fill = new ImageBrush(bmp) { ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill } };
            canvas.Children.Add(rects[i]);
        }
        void Show(WindowFx fx, double v)
        {
            int n = WindowFxMath.PiecesOf(fx);
            WindowFxMath.Frame(fx, v, size, win, icon, pieces);
            var part = pieces;
            for (int i = 0; i < rects.Length; i++)
            {
                if (i >= n || part[i].Opacity <= 0 || part[i].Dest.IsEmpty) { rects[i].Visibility = Visibility.Collapsed; continue; }
                var r = rects[i];
                r.Visibility = Visibility.Visible;
                r.Opacity = part[i].Opacity;
                r.Width = part[i].Dest.Width; r.Height = Math.Max(0.5, part[i].Dest.Height + (n > 1 ? 0.6 : 0)); // bandes : sans fente
                Canvas.SetLeft(r, part[i].Dest.X); Canvas.SetTop(r, part[i].Dest.Y);
                ((ImageBrush)r.Fill).Viewbox = part[i].Source;
            }
        }

        // Les temps de l'animation, avec les réglages en cours de choix (pas encore enregistrés) et les options avancées
        // telles qu'elles sont au moment de jouer
        var character = Motion.CharacterOf(t.Motion);
        var open = WindowFxMath.OpenFx(t.WindowOpenStyle, t.Motion);
        (WindowFx, MotionStep, bool, int, double, string)[] Plan(string? focus)
        {
            character = Motion.CharacterOf(t.Motion);
            open = WindowFxMath.OpenFx(t.WindowOpenStyle, t.Motion);
            int steps = WindowFxMath.StepsOf(t.WindowOpenStyle, t.Motion);
            var min = WindowFxMath.MinimizeFx(t.WindowMinimizeStyle, Advanced.IsRunning("anim.genie"));
            bool fromIcon = Advanced.IsRunning("anim.fromicon"), tilt = Advanced.IsRunning("anim.tilt");
            string Name((string Name, string Id)[] list, string id) => L.T(list.FirstOrDefault(o => o.Id == id).Name ?? list[0].Name);
            string openName = Name(WindowFxMath.OpenStyles, t.WindowOpenStyle);
            string minName = min == WindowFx.Genie ? L.T("Effet génie") : Name(WindowFxMath.MinimizeStyles, t.WindowMinimizeStyle);
            string closeName = tilt ? L.T("Bascule en fermant") : openName;
            var openStep = (open, open == WindowFx.Pop ? Motion.Pop : Motion.WindowOpen, true, steps, 500.0, L.T("Ouverture : {0}", openName));
            var launch = fromIcon && focus != "open" ? (WindowFx.Fly, Motion.WindowRestore, true, 0, 500.0, L.T("Ouverture : {0}", L.T("Jaillir de l'icône"))) : openStep;
            var minimize = (min, min == WindowFx.Genie ? Motion.WindowGenie : Motion.WindowMinimize, false, 0, 450.0, L.T("Réduction : {0}", minName));
            var restore = (min, min == WindowFx.Genie ? Motion.WindowGenie : Motion.WindowRestore, true, 0, 600.0, L.T("Retour : {0}", minName));
            var close = tilt ? (WindowFx.Tilt, Motion.WindowTilt, false, 0, 450.0, L.T("Fermeture : {0}", closeName))
                : (open, Motion.WindowClose, false, steps, 450.0, L.T("Fermeture : {0}", closeName));
            var again = openStep with { Item5 = 0 }; // et elle revient, pour ne pas laisser l'aperçu vide
            return focus switch
            {
                "open" => new[] { close, openStep with { Item5 = 450 }, close, again },
                "min" => new[] { minimize, restore with { Item5 = 0 } },
                _ => new[] { launch, minimize, restore, close, again },
            };
        }
        var plan = Plan(focus);
        // Ce qui se joue, écrit en bas à gauche (à côté du dock) : les effets se ressemblent en petit
        var caption = new TextBlock { FontSize = 11.5, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap };
        var captionBox = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 0, 10), MaxWidth = SceneW / 2 - 90,
            CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 5, 12, 5), Background = Ui.B("#40000000"), Child = caption, Opacity = 0,
        };
        int stage = -1;
        double started = 0;
        var clock = new System.Diagnostics.Stopwatch();
        void Frame(object? s, EventArgs e)
        {
            double now = clock.Elapsed.TotalMilliseconds;
            if (stage < 0 || stage >= plan.Length) return;
            var (fx, step, appear, st, pause, label) = plan[stage];
            if (caption.Text != label) { caption.Text = label; captionBox.Opacity = 1; }
            var c = st > 0 ? character with { Steps = st } : character;
            double ms = t.WindowAnimations ? Motion.Milliseconds(step.Ms, c, Theme.Animations) : 1;
            double k = Math.Min(1, (now - started) / ms), p = Motion.Progress(step, k, c, t.WindowAnimations ? Theme.Animations : "none");
            Show(fx, appear ? p : 1 - p);
            if (now - started < ms + pause) return;
            started = now;
            if (++stage >= plan.Length) { CompositionTarget.Rendering -= Frame; clock.Stop(); captionBox.Opacity = 0; }
        }
        void Play(string? part)
        {
            CompositionTarget.Rendering -= Frame;
            plan = Plan(part);
            stage = 0;
            clock.Restart();
            started = 0;
            CompositionTarget.Rendering += Frame;
        }
        var replay = new Button
        {
            Style = (Style)Application.Current.Resources["Flat"], HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 10, 10, 0),
            Content = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 5, 12, 5), Background = Ui.B("#40000000"), Child = new TextBlock { Text = L.T("Revoir"), FontSize = 12, Foreground = Brushes.White } },
        };
        replay.Click += (_, _) => Play(null); // « Revoir » : tout
        scene.Children.Add(replay);
        scene.Children.Add(captionBox);
        scene.Loaded += (_, _) => { Play(focus); focus = null; };
        scene.Unloaded += (_, _) => CompositionTarget.Rendering -= Frame;
        Show(open, 1); // au repos, la fenêtre est à sa place
        return scene;
    }

    private static FrameworkElement DockScene(ThemeSettings t, string? customWallpaper)
    {
        var wp = PreviewWallpaper(customWallpaper, t);
        var accent = Theme.AccentOf(t);
        var scene = new Grid { Width = SceneW, Height = SceneH };
        System.Windows.Documents.TextElement.SetForeground(scene, Ink.For(t, 0xFF));
        scene.Children.Add(Backdrop(wp, accent));

        // Un widget (heure et date) en haut à gauche
        var widget = new Rect(22, 20, 158, 84);
        GlassPlate(scene, t, widget, 20, wp, widget: true);
        scene.Children.Add(new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(widget.X + 16, widget.Y + 12, 0, 0),
            Children =
            {
                new TextBlock { Text = DateTime.Now.ToString("HH:mm"), FontSize = 30, FontWeight = FontWeights.Light, FontFamily = new FontFamily(t.UiFont) },
                new TextBlock { Text = DateTime.Now.ToString("dddd d MMMM", L.Culture), FontSize = 11, Opacity = 0.8, FontFamily = new FontFamily(t.UiFont) },
            },
        });

        // Le dock : 6 icônes à l'échelle de l'aperçu ; la 3e est « survolée » (grossissement)
        double s = Math.Round(t.DockIcon * 0.5), gap = 7, big = Math.Round(s * Math.Max(1, t.Magnify));
        var icons = DockIcons(6);
        var fallbacks = new[] { accent, Color.FromRgb(0xF5, 0x9E, 0x3B), Color.FromRgb(0x3F, 0xC2, 0x7A), Color.FromRgb(0xF2, 0x5C, 0x9A), Color.FromRgb(0x2E, 0xC4, 0xC9), Color.FromRgb(0x9A, 0xA3, 0xB5) };
        double dockW = 6 * s + (big - s) + 7 * gap, dockH = s + 2 * gap;
        var dock = new Rect((SceneW - dockW) / 2, SceneH - dockH - 10, dockW, dockH);
        GlassPlate(scene, t, dock, 20, wp);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(dock.X + gap, dock.Bottom - gap - big, 0, 0) };
        for (int i = 0; i < 6; i++)
        {
            double size = i == 2 ? big : s;
            var tile = IconTile(icons[i], size, fallbacks[i]);
            var cell = new Grid { Width = size, Height = big, Margin = new Thickness(0, 0, gap, 0) };
            tile.VerticalAlignment = VerticalAlignment.Bottom;
            cell.Children.Add(tile);
            if (i == 0) cell.Children.Add(new Border { Width = 4, Height = 4, CornerRadius = new CornerRadius(2), Background = Ink.For(t, 0xFF), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, -6) });
            row.Children.Add(cell);
        }
        scene.Children.Add(row);

        // Les deux petits docks des coins
        foreach (var x in new[] { 14.0, SceneW - 14 - 70 })
        {
            var corner = new Rect(x, SceneH - 34, 70, 24);
            GlassPlate(scene, t, corner, 12, wp);
            var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(corner.X + 12, corner.Y + 8, 0, 0) };
            for (int k = 0; k < 3; k++) dots.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = Ink.For(t, 0xD0), Margin = new Thickness(0, 0, 8, 0) });
            scene.Children.Add(dots);
        }
        return SceneFrame(scene);
    }

    /// <summary>
    /// Aperçu d'une ambiance : le bureau en petit, avec son fond, son heure, un widget et le dock ou la barre en cours.
    /// </summary>
    internal static FrameworkElement AmbianceScene(ThemeSettings t, string? customWallpaper, double height = 300, bool widget = true)
    {
        var wp = PreviewWallpaper(customWallpaper, t);
        var accent = Theme.AccentOf(t);
        double k = Math.Clamp(t.Roundness, 0.1, 1.4);
        var scene = new Grid { Width = SceneW, Height = height };
        System.Windows.Documents.TextElement.SetForeground(scene, Ink.For(t, 0xFF));
        var back = Backdrop(wp, accent);
        back.Height = scene.Height;
        scene.Children.Add(back);

        // L'heure, dans la police et la couleur de l'ambiance
        Color clock = accent;
        if (t.ClockColor != "accent") try { clock = (Color)ColorConverter.ConvertFromString(t.ClockColor); } catch { clock = Colors.White; }
        FontWeight weight = FontWeights.Light;
        try { weight = (FontWeight)new FontWeightConverter().ConvertFromString(t.ClockWeight)!; } catch { }
        bool bar = t.BarMode == "bar", top = bar && t.BarPosition == "top";
        scene.Children.Add(new TextBlock
        {
            Text = DateTime.Now.ToString("HH:mm"), FontFamily = new FontFamily(t.ClockFont + ", Segoe UI"), FontWeight = weight, FontSize = Math.Clamp(t.ClockSize, 60, 260) * 0.6,
            Foreground = new SolidColorBrush(clock), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, top ? 54 : 34, 0, 0),
        });

        // Un widget : un titre, deux lignes et une jauge
        var card = new Rect(24, top ? 168 : 150, 150, 78);
        if (widget) GlassPlate(scene, t, card, 22, wp, scene.Height, widget: true);
        var ui = new FontFamily(t.UiFont);
        if (widget) scene.Children.Add(new StackPanel
        {
            Width = card.Width - 32, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(card.X + 16, card.Y + 12, 0, 0),
            Children =
            {
                new TextBlock { Text = DateTime.Now.ToString("dddd d", L.Culture), FontSize = 16, FontFamily = ui },
                new TextBlock { Text = DateTime.Now.ToString("MMMM", L.Culture), FontSize = 12, FontFamily = ui, Opacity = 0.75 },
                new Grid { Height = 6, Margin = new Thickness(0, 8, 0, 0), Children =
                {
                    new Border { CornerRadius = new CornerRadius(3 * Math.Min(1, k)), Background = Ink.For(t, 0x30) },
                    new Border { CornerRadius = new CornerRadius(3 * Math.Min(1, k)), Background = new SolidColorBrush(accent), HorizontalAlignment = HorizontalAlignment.Left, Width = 76 },
                } },
            },
        });

        // Le dock ou la barre, comme en ce moment
        double size = bar ? 22 : 34, gap = bar ? 10 : 9, pad = bar ? 7 : 9;
        double content = 6 * size + 5 * gap;
        double h = size + 2 * pad, m = bar && t.BarShape == "floating" ? 8 : 0;
        var plate = !bar ? new Rect((SceneW - content - 2 * pad) / 2, scene.Height - h - 12, content + 2 * pad, h)
            : t.BarWidth == "fit" ? new Rect((SceneW - content - 4 * pad) / 2, top ? m : scene.Height - h - m, content + 4 * pad, h)
            : new Rect(m, top ? m : scene.Height - h - m, SceneW - 2 * m, h);
        ScenePlate(scene, t, plate, bar ? (m > 0 ? 14 : 0) : 22, wp);
        var icons = DockIcons(6);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(plate.X + (plate.Width - content) / 2, plate.Y + pad, 0, 0) };
        for (int i = 0; i < 6; i++)
        {
            var tile = IconTile(icons[i], size, i == 0 ? accent : Color.FromRgb(0x9A, 0xA3, 0xB5));
            tile.Margin = new Thickness(0, 0, i < 5 ? gap : 0, 0);
            row.Children.Add(tile);
        }
        scene.Children.Add(row);
        return new Border { CornerRadius = new CornerRadius(16), Child = scene, Width = SceneW, Height = scene.Height, Clip = new RectangleGeometry(new Rect(0, 0, SceneW, scene.Height), 18, 18) };
    }

    private static void ScenePlate(Grid scene, ThemeSettings t, Rect r, double radius, ImageSource? wp) => GlassPlate(scene, t, r, radius, wp, scene.Height);

    /// <summary>Aperçu de la barre : l'image d'un style, en grand.</summary>
    private static FrameworkElement BarScene(ThemeSettings t, List<BarItem>? items, string? customWallpaper) => new Viewbox
    {
        Width = SceneW, Stretch = Stretch.Uniform,
        Child = StyleThumb(new NacreStyle { Theme = t, BarItems = items ?? BarLayout.Default() }, 270, 100, PreviewWallpaper(customWallpaper, t)),
    };

    /// <summary>Aperçu de l'horloge du bureau : police, épaisseur, couleur, format et date en cours, sur le fond choisi.</summary>
    private static FrameworkElement ClockScene(ThemeSettings t, string? customWallpaper)
    {
        var wp = PreviewWallpaper(customWallpaper, t);
        var accent = Theme.AccentOf(t);
        var scene = new Grid { Width = SceneW, Height = SceneH };
        System.Windows.Documents.TextElement.SetForeground(scene, Ink.For(t, 0xFF));
        scene.Children.Add(Backdrop(wp, accent));
        scene.Children.Add(new Border { Background = Ui.B(t.Light ? "#20FFFFFF" : "#30000000") });

        Color color = Colors.White;
        if (t.ClockColor == "accent") color = accent;
        else try { color = (Color)ColorConverter.ConvertFromString(t.ClockColor); } catch { }
        FontWeight weight = FontWeights.Light;
        try { weight = (FontWeight)new FontWeightConverter().ConvertFromString(t.ClockWeight)!; } catch { }
        var now = DateTime.Now;
        string time = t.ClockFormat switch
        {
            "24s" => now.ToString("HH:mm:ss"),
            "12" => now.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture),
            _ => now.ToString("HH:mm"),
        };
        var shadow = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 0, Opacity = 0.45 };
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(new TextBlock
        {
            Text = time, FontSize = Math.Clamp(t.ClockSize, 60, 260) * 0.5, FontWeight = weight, Foreground = new SolidColorBrush(color),
            HorizontalAlignment = HorizontalAlignment.Center, Effect = shadow,
            FontFamily = new FontFamily(string.IsNullOrWhiteSpace(t.ClockFont) ? "Segoe UI" : t.ClockFont),
        });
        if (t.ClockDate)
            stack.Children.Add(new TextBlock { Text = now.ToString("dddd d MMMM", L.Culture), FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.9, Effect = shadow });
        scene.Children.Add(stack);
        return SceneFrame(scene);
    }

    /// <summary>
    /// Aperçu de l'île et des notifications : la zone du haut qui fait sortir l'île (à l'échelle de l'écran), l'île avec ce
    /// qu'elle montre, les bulles en haut à droite et la cloche dans le petit dock.
    /// </summary>
    private static FrameworkElement IslandScene(ThemeSettings t, string? customWallpaper)
    {
        var wp = PreviewWallpaper(customWallpaper, t);
        var accent = Theme.AccentOf(t);
        var iconFont = (FontFamily)Application.Current.Resources["IconFont"];
        var scene = new Grid { Width = SceneW, Height = SceneH };
        System.Windows.Documents.TextElement.SetForeground(scene, Ink.For(t, 0xFF));
        scene.Children.Add(Backdrop(wp, accent));
        scene.Children.Add(new Border { Background = Ui.B(t.Light ? "#20FFFFFF" : "#40000000") });

        // La zone qui fait sortir l'île, à l'échelle de l'écran
        double zone = Math.Clamp(t.IslandZone, 120, 900) / Math.Max(800, SystemParameters.PrimaryScreenWidth) * SceneW;
        scene.Children.Add(new Border
        {
            Width = zone, Height = 5, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center,
            Background = new SolidColorBrush(Color.FromArgb(0xC0, accent.R, accent.G, accent.B)), CornerRadius = new CornerRadius(0, 0, 3, 3),
            Opacity = t.IslandEnabled ? 1 : 0.3,
        });

        // L'île et ce qu'elle montre
        var parts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 14, 0) };
        TextBlock Glyph(string g) => new() { Text = g, FontFamily = iconFont, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        if (t.IslandMusic)
        {
            parts.Children.Add(new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(accent), Margin = new Thickness(0, 0, 8, 0), Child = new TextBlock { Text = "", FontFamily = iconFont, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
            parts.Children.Add(new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
                Children =
                {
                    new Border { Width = 70, Height = 6, CornerRadius = new CornerRadius(3), Background = Ink.For(t, 0xD0), Margin = new Thickness(0, 0, 0, 5) },
                    new Border { Width = 46, Height = 5, CornerRadius = new CornerRadius(3), Background = Ink.For(t, 0x70), HorizontalAlignment = HorizontalAlignment.Left },
                },
            });
        }
        if (t.IslandShelf) parts.Children.Add(Glyph(""));
        if (t.IslandApps)
            foreach (var icon in DockIcons(3)) { var tile = IconTile(icon, 20, Color.FromRgb(0x9A, 0xA3, 0xB5)); tile.Margin = new Thickness(0, 0, 6, 0); parts.Children.Add(tile); }
        if (parts.Children.Count == 0) parts.Children.Add(new Border { Width = 60 });
        scene.Children.Add(new Border
        {
            Height = 42, CornerRadius = new CornerRadius(21), Background = t.Light ? Ui.B("#F4F1EE") : Brushes.Black, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 14, 0, 0), Child = parts, Opacity = t.IslandEnabled ? 1 : 0.25,
            BorderBrush = Ink.For(t, 0x30), BorderThickness = new Thickness(1),
        });
        if (!t.IslandEnabled)
            scene.Children.Add(new TextBlock { Text = T("Désactivée"), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 62, 0, 0), Opacity = 0.8 });

        // Les bulles de notification en haut à droite
        if (t.NotifToasts)
            for (int i = 0; i < 2; i++)
                scene.Children.Add(new Border
                {
                    Width = 132, Height = 40, CornerRadius = new CornerRadius(10), Background = Ui.B(t.Light ? "#E6F4F1EE" : "#E6202229"), BorderBrush = Ink.For(t, 0x30), BorderThickness = new Thickness(1),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 14 + i * 48, 14, 0),
                    Child = new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                        Children =
                        {
                            new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(5), Background = i == 0 ? new SolidColorBrush(accent) : Ui.B("#3FC27A"), Margin = new Thickness(0, 0, 8, 0) },
                            new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children =
                            {
                                new Border { Width = 70, Height = 5, CornerRadius = new CornerRadius(3), Background = Ink.For(t, 0xD0), Margin = new Thickness(0, 0, 0, 5) },
                                new Border { Width = 56, Height = 4, CornerRadius = new CornerRadius(2), Background = Ink.For(t, 0x70), HorizontalAlignment = HorizontalAlignment.Left },
                            } },
                        },
                    },
                });

        // Le petit dock de droite, avec la cloche
        var corner = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (var g in new[] { "", "" }) corner.Children.Add(Glyph(g));
        if (t.NotifBell) corner.Children.Add(Glyph(""));
        scene.Children.Add(new Border
        {
            Height = 30, CornerRadius = new CornerRadius(15), Background = Ui.B(t.Light ? "#C0F4F1EE" : "#A0202229"), BorderBrush = Ink.For(t, 0x30), BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 14, 12), Child = corner,
        });
        return SceneFrame(scene);
    }
}
