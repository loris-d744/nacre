using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Nacre.Services;

namespace Nacre.Views;

/// <summary>
/// Widgets posés librement sur le bureau. Ils ne peuvent pas chevaucher l'heure, le dock,
/// les boutons du haut, ni un autre widget : une position refusée revient en place avec un ressort.
/// </summary>
public partial class DesktopWindow
{
    private const double Snap = 10, Gap = 14;
    private readonly List<WidgetHost> _hosts = new();
    private bool _editing;

    private void InitWidgets()
    {
        Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, LoadWidgets);
    }

    /// <summary>
    /// Premier lancement : le son, le réseau et les icônes cachées prennent la place du coin
    /// en bas à droite de Windows, empilés à droite de la zone centrale.
    /// </summary>
    private void SeedDefaultWidgets()
    {
        if (S.WidgetsSeeded) return;
        S.WidgetsSeeded = true;
        if (S.Widgets.Count > 0) return;
        double right = Bounds.Width - Math.Max(0, SafeArea.Side(40) - 24);
        double x = Math.Floor((right - 388) / 10) * 10, y = Bounds.Height;
        foreach (var type in new[] { "network" })
        {
            y -= 184;
            S.Widgets.Add(new WidgetConfig { Type = type, Size = "m", X = x, Y = Math.Floor(y / 10) * 10 });
            y -= 20;
        }
    }

    private void LoadWidgets()
    {
        // Le son et les icônes cachées sont maintenant dans le petit dock en bas à droite
        if (!S.CornerDocks)
        {
            S.CornerDocks = true;
            if (S.Widgets.RemoveAll(w => w.Type is "tray" or "sound") > 0) S.Save();
        }
        SeedDefaultWidgets();
        foreach (var cfg in S.Widgets.ToList())
        {
            if (Widget.KindOf(cfg.Type) is not WidgetKind kind) { S.Widgets.Remove(cfg); continue; }
            if (!kind.Sizes.Contains(cfg.Size)) cfg.Size = kind.DefaultSize;
            AddHost(kind.Create(cfg));
        }
        RecheckWidgets();
    }

    // ------------------------------------------------------------ une disposition par taille d'écran

    /// <summary>La taille de la zone des widgets, qui identifie l'écran (résolution et mise à l'échelle).</summary>
    private string ScreenKey => $"{Math.Round(Bounds.Width)}x{Math.Round(Bounds.Height)}";

    /// <summary>Retient la place actuelle du widget pour cet écran.</summary>
    private void Remember(WidgetConfig c)
    {
        if (WidgetLayer.ActualWidth <= 0) return;
        c.Screen = ScreenKey;
        c.Places[ScreenKey] = new[] { c.X, c.Y };
    }

    /// <summary>
    /// Met chaque widget à sa place pour l'écran actuel : celle qu'il avait déjà sur cet écran,
    /// sinon sa place sur l'écran précédent ramenée à celui-ci (même écart au centre en proportion,
    /// même hauteur relative). La disposition des autres écrans est gardée telle quelle.
    /// </summary>
    private void AdaptToScreen()
    {
        if (WidgetLayer.ActualWidth <= 0) return;
        string key = ScreenKey;
        foreach (var h in _hosts)
        {
            var c = h.Config;
            if (c.Places.TryGetValue(key, out var p) && p.Length == 2) { c.X = p[0]; c.Y = p[1]; }
            else if (BestSource(c, key) is (string from, double[] src) && TryParse(from, out double w0, out double h0))
            {
                c.X = src[0];
                c.Y = src[1];
                double w1 = Bounds.Width, h1 = Bounds.Height, sz = h.PixelSize.Width, sh = h.PixelSize.Height;
                double k = Math.Min(w1, h1 * 16 / 9) / Math.Max(1, Math.Min(w0, h0 * 16 / 9));
                double cx = w1 / 2 + (c.X + sz / 2 - w0 / 2) * k, cy = (c.Y + sh / 2) * h1 / Math.Max(1, h0);
                c.X = Math.Round(cx - sz / 2);
                c.Y = Math.Round(cy - sh / 2);
            }
            h.BeginAnimation(Canvas.LeftProperty, null);
            h.BeginAnimation(Canvas.TopProperty, null);
            Canvas.SetLeft(h, c.X);
            Canvas.SetTop(h, c.Y);
        }

        // On part de la disposition du plus grand écran déjà vu : la plus proche de ce que l'utilisateur a composé
        // (une disposition déjà tassée pour un petit écran se déplierait mal)
        static (string, double[])? BestSource(WidgetConfig c, string key)
        {
            (string, double[])? best = null;
            double area = -1;
            foreach (var (k, p) in c.Places)
                if (k != key && p.Length == 2 && TryParse(k, out double w, out double hh) && w * hh > area) { area = w * hh; best = (k, p); }
            if (best == null && c.Screen != null && c.Screen != key) best = (c.Screen, new[] { c.X, c.Y });
            return best;
        }

        static bool TryParse(string s, out double w, out double hh)
        {
            w = hh = 0;
            var parts = s.Split('x');
            return parts.Length == 2 && double.TryParse(parts[0], System.Globalization.CultureInfo.InvariantCulture, out w) && double.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out hh);
        }
    }

    /// <summary>Une position devenue invalide (écran différent, dock plus haut, heure plus grande…) : on cherche une place libre.</summary>
    private void RecheckWidgets()
    {
        if (WidgetLayer.ActualWidth <= 0) return;
        AdaptToScreen();
        bool moved = false;
        foreach (var h in _hosts)
        {
            var r = RectOf(h, h.Config.X, h.Config.Y);
            if (IsFree(r, h)) continue;
            // D'abord : rentrer simplement dans l'écran ; sinon la place libre la plus proche
            double x = Math.Clamp(r.X, 0, Math.Max(0, Bounds.Width - r.Width)), y = Math.Clamp(r.Y, 0, Math.Max(0, Bounds.Height - r.Height));
            if (IsFree(new Rect(new Point(x, y), r.Size), h)) Place(h, x, y, save: false);
            else if (FindFreeSpot(h.PixelSize, Center(r), h) is Point p) Place(h, p.X, p.Y, save: false);
            moved = true;
        }
        foreach (var h in _hosts) Remember(h.Config);
        if (moved || _hosts.Count > 0) S.Save();
    }

    private WidgetHost AddHost(Widget w)
    {
        var host = new WidgetHost(w);
        host.RemoveRequested += RemoveWidget;
        host.MouseLeftButtonDown += Widget_MouseDown;
        host.MouseMove += Widget_MouseMove;
        host.MouseLeftButtonUp += Widget_MouseUp;
        host.ContextMenuOpening += Widget_ContextMenuOpening;
        host.ContextMenu = new ContextMenu();
        host.Resizing += OnWidgetResizing;
        host.Resized += OnWidgetResized;
        Canvas.SetLeft(host, w.Config.X);
        Canvas.SetTop(host, w.Config.Y);
        WidgetLayer.Children.Add(host);
        _hosts.Add(host);
        host.SetEditing(_editing);
        return host;
    }

    // ------------------------------------------------------------ zones occupées

    private Rect Bounds => new(0, 0, WidgetLayer.ActualWidth, WidgetLayer.ActualHeight);

    private Rect BoundsOf(FrameworkElement e, double margin)
    {
        var r = e.TransformToVisual(WidgetLayer).TransformBounds(new Rect(e.RenderSize));
        r.Inflate(margin, margin);
        return r;
    }

    /// <summary>Les éléments du bureau que les widgets ne doivent jamais recouvrir.</summary>
    private List<(Rect rect, string label)> Zones()
    {
        var zones = new List<(Rect rect, string label)>
        {
            (BoundsOf(ClockPanel, 20), "Heure"),
            (BoundsOf(TopButtons, 14), ""),
        };
        // Le dock et les petits docks, au-dessus des widgets : on ne pose rien dessous
        if (App.Current.Bar is BarWindow bar && WidgetLayer.IsLoaded)
            foreach (var r in bar.ReservedScreenRects())
            {
                var z = new Rect(WidgetLayer.PointFromScreen(r.TopLeft), WidgetLayer.PointFromScreen(r.BottomRight));
                z.Inflate(10, 10);
                zones.Add((z, ""));
            }
        return zones;
    }

    private static Rect RectOf(WidgetHost h, double x, double y) => new(new Point(x, y), h.PixelSize);
    private static Point Center(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    private bool IsFree(Rect r, WidgetHost? self)
    {
        if (r.Left < 0 || r.Top < 0 || r.Right > Bounds.Width || r.Bottom > Bounds.Height) return false;
        if ((_zoneCache ?? Zones()).Any(z => z.rect.IntersectsWith(r))) return false;
        foreach (var h in _hosts)
        {
            if (h == self) continue;
            var o = RectOf(h, h.Config.X, h.Config.Y);
            o.Inflate(Gap, Gap);
            if (o.IntersectsWith(r)) return false;
        }
        return true;
    }

    /// <summary>La place libre la plus proche du point voulu.</summary>
    /// <summary>Zones réservées calculées une fois pour toute une recherche de place (sinon des milliers de fois).</summary>
    private List<(Rect rect, string label)>? _zoneCache;

    private Point? FindFreeSpot(Size size, Point near, WidgetHost? self)
    {
        _zoneCache = Zones();
        try { return Search(); }
        finally { _zoneCache = null; }

        Point? Search()
        {
            Point? best = null;
            double bestDist = double.MaxValue;
            for (double y = 0; y + size.Height <= Bounds.Height; y += 20)
                for (double x = 0; x + size.Width <= Bounds.Width; x += 20)
                {
                    var r = new Rect(new Point(x, y), size);
                    double d = (Center(r) - near).LengthSquared;
                    if (d >= bestDist || !IsFree(r, self)) continue;
                    best = new Point(x, y);
                    bestDist = d;
                }
            return best;
        }
    }

    /// <summary>Endroit préféré pour un nouveau widget : sous l'heure, au centre.</summary>
    private Point PreferredSpot(Size size)
    {
        var clock = BoundsOf(ClockPanel, 20);
        return new Point(clock.X + clock.Width / 2, clock.Bottom + Gap + size.Height / 2);
    }

    private void Place(WidgetHost h, double x, double y, bool save = true, bool animate = false)
    {
        h.Config.X = x;
        h.Config.Y = y;
        Remember(h.Config);
        if (animate)
        {
            AnimateTo(h, Canvas.LeftProperty, x);
            AnimateTo(h, Canvas.TopProperty, y);
        }
        else
        {
            h.BeginAnimation(Canvas.LeftProperty, null);
            h.BeginAnimation(Canvas.TopProperty, null);
            Canvas.SetLeft(h, x);
            Canvas.SetTop(h, y);
        }
        if (save) S.Save();
    }

    private static void AnimateTo(UIElement el, DependencyProperty p, double to)
    {
        var a = Motion.To(Motion.Settle, to);
        a.FillBehavior = FillBehavior.Stop;
        a.Completed += (_, _) => el.SetValue(p, to);
        el.SetValue(p, to);
        el.BeginAnimation(p, a);
    }

    // ------------------------------------------------------------ ajout, retrait, taille

    private void AddWidget_Click(object sender, RoutedEventArgs e) => ShowGallery();

    private void AddWidget(WidgetKind kind)
    {
        var cfg = new WidgetConfig { Type = kind.Type, Size = kind.DefaultSize };
        var size = Widget.SizeOf(cfg.Size);
        cfg.W = size.Width;
        cfg.H = size.Height;
        if (FindFreeSpot(size, PreferredSpot(size), null) is not Point p)
        {
            MessageBox.Show(this, T("Il n'y a plus de place libre pour ce widget.\nRetire ou réduis un widget, puis réessaie."), "Nacre");
            return;
        }
        cfg.X = p.X;
        cfg.Y = p.Y;
        S.Widgets.Add(cfg);
        S.Save();
        var host = AddHost(kind.Create(cfg));
        host.Opacity = 0;
        host.RenderTransformOrigin = new Point(0.5, 0.5);
        var scale = new ScaleTransform(0.85, 0.85);
        host.RenderTransform = scale;
        Motion.Scale(scale, Motion.Pop, 1);
        Motion.Run(host, OpacityProperty, Motion.Fade, 1);
        StartEditing();
    }

    private void RemoveWidget(WidgetHost h)
    {
        h.Widget.Dispose();
        _hosts.Remove(h);
        WidgetLayer.Children.Remove(h);
        S.Widgets.Remove(h.Config);
        S.Save();
    }

    /// <summary>Taille choisie dans le menu (petite, moyenne, grande, haute) : le widget y passe en douceur.</summary>
    private void Resize(WidgetHost h, string size)
    {
        var target = Widget.SizeOf(size);
        double x = h.Config.X, y = h.Config.Y;
        var r = new Rect(new Point(x, y), target);
        if (!IsFree(r, h))
        {
            if (FindFreeSpot(target, Center(r), h) is Point p) { x = p.X; y = p.Y; }
            else
            {
                MessageBox.Show(this, T("Pas assez de place pour agrandir ce widget ici."), "Nacre");
                return;
            }
        }
        h.Config.X = x;
        h.Config.Y = y;
        Place(h, x, y, animate: true);
        h.AnimateTo(target, () => S.Save());
    }

    // ------------------------------------------------------------ largeur et hauteur libres

    private Size? _sizeBefore;

    /// <summary>On tire un bord du widget : il change de taille en direct, en rouge s'il chevauche quelque chose.</summary>
    private void OnWidgetResizing(WidgetHost h, Size size)
    {
        _sizeBefore ??= h.PixelSize;
        h.Config.W = size.Width;
        h.Config.H = size.Height;
        h.ApplySize();
        h.SetInvalid(!IsFree(RectOf(h, h.Config.X, h.Config.Y), h));
    }

    /// <summary>
    /// Bord relâché : la taille s'aligne sur la grille si elle tient, sinon le widget revient
    /// à sa taille d'avant, en douceur dans les deux cas.
    /// </summary>
    private void OnWidgetResized(WidgetHost h)
    {
        var before = _sizeBefore ?? h.PixelSize;
        _sizeBefore = null;
        var snapped = new Size(Math.Max(WidgetHost.MinW, Math.Round(h.Config.W / Snap) * Snap), Math.Max(WidgetHost.MinH, Math.Round(h.Config.H / Snap) * Snap));
        Size target;
        if (IsFree(new Rect(new Point(h.Config.X, h.Config.Y), snapped), h)) target = snapped;
        else if (IsFree(RectOf(h, h.Config.X, h.Config.Y), h)) target = h.PixelSize;
        else target = before;
        h.AnimateTo(target, () => { h.SetInvalid(false); S.Save(); });
        if (target == before) h.SetInvalid(false);
    }

    private void Widget_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not WidgetHost h) return;
        var menu = h.ContextMenu!;
        menu.Items.Clear();
        var kind = Widget.KindOf(h.Config.Type)!;
        var sizes = menu.Sub("Taille", "\uE740");
        foreach (var (code, label) in new[] { ("s", "Petite"), ("m", "Moyenne (en largeur)"), ("t", "Haute (en hauteur)"), ("l", "Grande") })
        {
            if (!kind.Sizes.Contains(code)) continue;
            var preset = Widget.SizeOf(code);
            sizes.Add(label, null, () => Resize(h, code), check: Math.Abs(h.Config.W - preset.Width) < 1 && Math.Abs(h.Config.H - preset.Height) < 1);
        }
        sizes.Add("Ou tire les bords du widget (Disposer les widgets)", null, () => { }, enabled: false);
        foreach (var extra in h.Widget.MenuItems()) menu.Items.Add(extra);
        menu.Line();
        menu.Add(_editing ? "Terminer la disposition" : "Disposer les widgets", "\uE7C2", () => { if (_editing) StopEditing(); else StartEditing(); });
        menu.Add("Retirer le widget", "\uE74D", () => RemoveWidget(h));
    }

    // ------------------------------------------------------------ mode disposition

    private void DoneEditing_Click(object sender, RoutedEventArgs e) => StopEditing();

    private void StartEditing()
    {
        if (_expanded) Collapse();
        _editing = true;
        EditBar.Visibility = Visibility.Visible;
        foreach (var h in _hosts) h.SetEditing(true);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, DrawZones);
    }

    private void StopEditing()
    {
        _editing = false;
        EditBar.Visibility = Visibility.Hidden; // garde sa place : la zone de l'heure ne change pas de taille
        ZoneLayer.Visibility = Visibility.Collapsed;
        foreach (var h in _hosts) h.SetEditing(false);
        S.Save();
    }

    /// <summary>Montre les zones réservées en pointillés.</summary>
    private void DrawZones()
    {
        ZoneLayer.Children.Clear();
        foreach (var (rect, label) in Zones())
        {
            var shape = new Rectangle
            {
                Width = rect.Width, Height = rect.Height, RadiusX = 22, RadiusY = 22,
                Stroke = new SolidColorBrush(Color.FromArgb(0x70, 255, 255, 255)), StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 6, 5 },
                Fill = new SolidColorBrush(Color.FromArgb(0x12, 255, 255, 255)),
            };
            Canvas.SetLeft(shape, rect.X);
            Canvas.SetTop(shape, rect.Y);
            ZoneLayer.Children.Add(shape);
            if (label.Length == 0) continue;
            var text = new TextBlock { Text = label, FontSize = 13, Foreground = new SolidColorBrush(Color.FromArgb(0xA0, 255, 255, 255)) };
            Canvas.SetLeft(text, rect.X + 14);
            Canvas.SetTop(text, rect.Y + 8);
            ZoneLayer.Children.Add(text);
        }
        ZoneLayer.Visibility = Visibility.Visible;
    }

    // ------------------------------------------------------------ glisser-déposer

    private WidgetHost? _drag;
    private Point _grab, _origin;

    private void Widget_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_editing || sender is not WidgetHost h || e.OriginalSource is DependencyObject d && IsInButton(d)) return;
        _drag = h;
        _grab = e.GetPosition(h);
        _origin = new Point(h.Config.X, h.Config.Y);
        Panel.SetZIndex(h, 10);
        h.CaptureMouse();
        e.Handled = true;
    }

    private static bool IsInButton(DependencyObject d)
    {
        for (var p = d; p != null; p = VisualTreeHelper.GetParent(p))
            if (p is Button) return true;
        return false;
    }

    private void Widget_MouseMove(object sender, MouseEventArgs e)
    {
        if (_drag == null || sender != _drag) return;
        var p = e.GetPosition(WidgetLayer);
        double x = Math.Round((p.X - _grab.X) / Snap) * Snap;
        double y = Math.Round((p.Y - _grab.Y) / Snap) * Snap;
        x = Math.Clamp(x, 0, Math.Max(0, Bounds.Width - _drag.PixelSize.Width));
        y = Math.Clamp(y, 0, Math.Max(0, Bounds.Height - _drag.PixelSize.Height));
        _drag.BeginAnimation(Canvas.LeftProperty, null);
        _drag.BeginAnimation(Canvas.TopProperty, null);
        Canvas.SetLeft(_drag, x);
        Canvas.SetTop(_drag, y);
        _drag.SetInvalid(!IsFree(RectOf(_drag, x, y), _drag));
    }

    private void Widget_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_drag == null || sender != _drag) return;
        var h = _drag;
        _drag = null;
        h.ReleaseMouseCapture();
        Panel.SetZIndex(h, 0);
        double x = Canvas.GetLeft(h), y = Canvas.GetTop(h);
        h.SetInvalid(false);
        if (IsFree(RectOf(h, x, y), h)) Place(h, x, y);
        else Place(h, _origin.X, _origin.Y, save: false, animate: true); // retour en place avec un ressort
        e.Handled = true;
    }

    // ------------------------------------------------------------ clic droit sur le bureau

    private void Root_RightClick(object sender, MouseButtonEventArgs e)
    {
        // Seulement sur le fond (pas sur un widget, le dock ou un bouton)
        if (e.OriginalSource != Wallpaper && e.OriginalSource != Root && e.OriginalSource != WidgetLayer && e.OriginalSource is not Rectangle) return;
        if (_expanded) return;
        BuildMenu().Show(Root);
        e.Handled = true;
    }

    /// <summary>Le menu du bureau (court si l'interrupteur « Menus complets » est coupé).</summary>
    internal ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();
        bool full = Theme.Current.Menus;
        menu.Add("Ajouter un widget…", "\uE710", ShowGallery);
        if (_hosts.Count > 0) menu.Add(_editing ? "Terminer la disposition" : "Disposer les widgets", "\uE7C2", () => { if (_editing) StopEditing(); else StartEditing(); });
        menu.Line();
        if (full)
        {
            AddLooks(menu.Sub("Ambiance", "\uE790"));
            AddWallpapers(menu.Sub("Fond d'écran", "\uE91B"));
            menu.Line();
            menu.Add("Explorateur de fichiers", "\uE8B7", () => Files.Open(newWindow: true), "Windows+E");
            // Une fois le menu effacé : la capture photographie l'écran
            menu.Add("Capture d'écran", "\uE7A8", async () => { await Task.Delay(200); CaptureWindow.Start(); }, Theme.Current.CaptureTool ? "Windows+Maj+S" : null);
            menu.Add("Paramètres d'affichage", "\uE7F4", () => ShellUi.Open("ms-settings:display"));
            menu.Line();
        }
        menu.Add("Toutes les applis et les jeux", "\uE71D", () => Expand(focusSearch: false));
        menu.Add("Paramètres de Nacre", "\uE713", App.Current.OpenSettings);
        return menu.Done();
    }

    private void AddLooks(MenuItem menu)
    {
        foreach (var look in Styles.Ambiances)
            menu.Add(look.Name, null, () => { Styles.Apply(look, S); Theme.Apply(S.Theme); S.Save(); }, check: Styles.IsCurrent(look, S.Theme));
        menu.Line();
        menu.Add("Régler les ambiances…", "\uE713", () => SettingsWindow.Open(page: "Ambiances"));
    }

    private void AddWallpapers(MenuItem menu)
    {
        // Le fond choisi passe devant celui de l'ambiance ; le fond de Windows et Wallpaper Engine ne sont jamais modifiés
        void Use(string? image, bool mine)
        {
            S.WallpaperPath = image;
            if (S.Theme.Backdrop.Length > 0) S.Theme.KeepWallpaper = mine;
            Theme.Apply(S.Theme);
            S.Save();
            ReloadWallpaper();
        }
        bool drawn = S.Theme.BackdropNow.Length > 0;
        menu.Add("Fond d'écran Windows", null, () => Use(null, true), check: !drawn && S.WallpaperPath == null);
        if (S.Theme.Backdrop.Length > 0) menu.Add("Fond de l'ambiance", null, () => Use(S.WallpaperPath, false), check: drawn);
        menu.Add("Image perso…", null, () =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = T("Image perso…"), Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.webp" };
            if (dlg.ShowDialog(this) == true) Use(dlg.FileName, true);
        }, check: !drawn && S.WallpaperPath != null);
    }

    private void Root_LeftDown(object sender, MouseButtonEventArgs e)
    {
        // Un clic sur le fond rend le clavier au bureau (pour taper une recherche)
        if (e.OriginalSource == Root || e.OriginalSource is Rectangle) Keyboard.Focus(this);
    }

    // ------------------------------------------------------------ galerie des widgets

    private Grid? _gallery;

    private void ShowGallery()
    {
        if (_gallery != null) return;
        if (_expanded) Collapse();
        var scrim = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)) };
        var cards = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 3 * 268 };
        foreach (var kind in Widget.Kinds)
        {
            var card = new Button { Style = (Style)FindResource("Flat"), Width = 252, Height = 168, Margin = new Thickness(8), ToolTip = kind.Description };
            card.Content = new Border
            {
                Width = 252, Height = 168, CornerRadius = new CornerRadius(20), Padding = new Thickness(18),
                Background = new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), BorderThickness = new Thickness(1),
                Child = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = kind.Glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 30, Foreground = (Brush)FindResource("Accent") },
                        new TextBlock { Text = kind.Title, FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4), Foreground = Brushes.White },
                        new TextBlock { Text = kind.Description, FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("TextDim") },
                    },
                },
            };
            card.Click += (_, _) => { CloseGallery(); AddWidget(kind); };
            cards.Children.Add(card);
        }
        var close = new Button { Style = (Style)FindResource("GlassButton"), Padding = new Thickness(14, 10, 14, 10), HorizontalAlignment = HorizontalAlignment.Right, ToolTip = T("Fermer (Échap)") };
        close.Content = new TextBlock { Text = "", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 15 };
        close.Click += (_, _) => CloseGallery();
        var head = new Grid { Margin = new Thickness(8, 0, 8, 16) };
        head.Children.Add(new TextBlock { Text = T("Ajouter un widget"), FontSize = 26, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(close);
        var glass = new Glass { CornerRadius = 32, Tint = 1.6, Body = new StackPanel { Margin = new Thickness(28), Children = { head, cards } } };
        var panel = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 50, ShadowDepth = 12, Direction = 270, Opacity = 0.45 },
            Children = { glass },
        };
        Glass.Track(panel);
        _gallery = new Grid { Children = { scrim, panel } };
        scrim.MouseLeftButtonDown += (_, _) => CloseGallery();
        Root.Children.Add(_gallery);

        panel.RenderTransformOrigin = new Point(0.5, 0.5);
        var scale = new ScaleTransform(0.9, 0.9);
        panel.RenderTransform = scale;
        Motion.Scale(scale, Motion.Pop, 1);
        _gallery.Opacity = 0;
        Motion.Run(_gallery, OpacityProperty, Motion.Fade, 1);
        _gallery.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { CloseGallery(); e.Handled = true; } };
        _gallery.Focusable = true;
        _gallery.Focus();
    }

    private void CloseGallery()
    {
        if (_gallery == null) return;
        Root.Children.Remove(_gallery);
        _gallery = null;
        Keyboard.Focus(this);
    }
}

public partial class DesktopWindow
{
    // ------------------------------------------------------------ pour le mode test (--capture)

    internal void TestAddWidget(string type, string? size = null)
    {
        if (Widget.KindOf(type) is not WidgetKind kind) return;
        AddWidget(size == null ? kind : kind with { DefaultSize = size });
    }

    internal void TestStopEditing() => StopEditing();

    /// <summary>Ajoute un widget d'une taille libre, au plus près de l'endroit voulu (mode vitrine).</summary>
    internal void TestAddWidget(string type, double w, double h, Point near, Dictionary<string, string>? data = null)
    {
        if (Widget.KindOf(type) is not WidgetKind kind) return;
        var size = new Size(w, h);
        var cfg = new WidgetConfig { Type = type, W = w, H = h, Size = Widget.LayoutFor(kind, w, h) };
        if (data != null) foreach (var (k, v) in data) cfg.Data[k] = v;
        var spot = new Point(near.X * Bounds.Width, near.Y * Bounds.Height); // centre voulu, en fraction de l'écran
        if (FindFreeSpot(size, spot, null) is not Point p) return;
        cfg.X = p.X;
        cfg.Y = p.Y;
        S.Widgets.Add(cfg);
        AddHost(kind.Create(cfg));
    }

    internal void TestStartEditing() => StartEditing();

    internal string TestScale(double scale)
    {
        var h = _hosts.FirstOrDefault();
        if (h == null) return "aucun widget";
        var old = h.PixelSize;
        OnWidgetResizing(h, new Size(old.Width * scale, old.Height * scale));
        OnWidgetResized(h);
        return $"{h.Config.Type} {old.Width:0}×{old.Height:0} → {h.Config.W:0}×{h.Config.H:0} ({h.Config.Size})";
    }

    internal void TestRemoveWidgets(IEnumerable<string> ids)
    {
        foreach (var h in _hosts.Where(h => ids.Contains(h.Config.Id)).ToList()) RemoveWidget(h);
    }
}
