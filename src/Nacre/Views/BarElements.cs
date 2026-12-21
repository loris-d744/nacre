using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Nacre.Services;

namespace Nacre.Views;

/// <summary>
/// Les boutons partagés entre les petits docks et la barre : corbeille, alimentation, icônes cachées, langue, réseau, son,
/// cloche, applis et jeux, recherche, heure, afficher le bureau, séparateur.
/// Chaque appel à <see cref="Create"/> donne un nouvel exemplaire, suivi par cette classe jusqu'à ce qu'on le libère :
/// <see cref="Update"/> et <see cref="ApplySize"/> les parcourent tous. Quand la barre démonte ses éléments, elle appelle
/// <see cref="Release"/> (un élément) ou <see cref="ReleaseAll"/> (tous, ou ceux que filtre le paramètre) pour qu'ils ne soient plus rafraîchis.
/// La liste ne garde que des références faibles et l'état de chaque élément est attaché à lui : un exemplaire abandonné
/// sans libération est tout de même ramassé et retiré de la liste.
/// </summary>
internal sealed class BarElements : IDisposable
{
    /// <summary>Largeur d'un bouton non carré (langue, réseau, son…) : comme avant dans les petits docks.</summary>
    private const double Slot = 54;

    /// <summary>Fonctions d'un exemplaire. Rangées dans <see cref="_state"/> (clé faible) : rien ne retient l'élément.</summary>
    private sealed class Live
    {
        public string Type = "";
        public Action<FrameworkElement>? Refresh;
        public Action<FrameworkElement, double, double>? Size;
    }

    private readonly BarWindow _owner;
    private readonly List<WeakReference<FrameworkElement>> _refs = new();
    private readonly ConditionalWeakTable<FrameworkElement, Live> _state = new();
    private readonly Action _onTheme, _onNotifications, _onDesks;
    private SoundWidget? _sound;
    private NetworkWidget? _network;
    private long _binCount;
    private int _tick;
    private bool _disposed;

    public BarElements(BarWindow owner)
    {
        _owner = owner;
        _onTheme = RefreshAll;
        // Une notification arrive : seule la cloche change
        _onNotifications = () => _owner.Dispatcher.BeginInvoke(() => RefreshType(BarTypes.Bell));
        Notifications.Changed += _onNotifications;
        _onDesks = () => RefreshType(BarTypes.Desktops);
        Desks.Changed += _onDesks;
        Theme.Changed += _onTheme;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Notifications.Changed -= _onNotifications;
        Desks.Changed -= _onDesks;
        Theme.Changed -= _onTheme;
        ReleaseAll();
    }

    internal SoundWidget Sound => _sound ??= new SoundWidget(new WidgetConfig { Type = "sound", Size = "m" });
    internal NetworkWidget Network => _network ??= new NetworkWidget(new WidgetConfig { Type = "network", Size = "m" });
    internal long BinCount => _binCount;

    /// <summary>Le premier bouton vivant de ce type (pour le mode test).</summary>
    internal Button? Find(string type) =>
        Snapshot().Where(x => x.live.Type == type).Select(x => x.el as Button).FirstOrDefault(b => b != null);

    /// <summary>Taille de l'icône de la corbeille du premier exemplaire (pour le mode test).</summary>
    internal int BinImagePixels => Find(BarTypes.Bin)?.Tag is Image { Source: System.Windows.Media.Imaging.BitmapSource bs } ? bs.PixelWidth : 0;

    // ------------------------------------------------------------ fabrique

    /// <summary>Un nouveau bouton du type demandé. <paramref name="iconSize"/> = taille d'une icône (2 cases).</summary>
    public FrameworkElement Create(string type, double iconSize)
    {
        FrameworkElement el = type switch
        {
            BarTypes.Tray => MakeTray(),
            BarTypes.Lang => MakeLang(),
            BarTypes.Network => MakeNetwork(),
            BarTypes.Sound => MakeSound(),
            BarTypes.Bell => MakeBell(),
            BarTypes.Bin => MakeBin(),
            BarTypes.Power => MakePower(),
            BarTypes.Apps => MakeApps(),
            BarTypes.Search => MakeSearch(),
            BarTypes.Overview => MakeOverview(),
            BarTypes.Desktops => MakeDesktops(),
            BarTypes.Clock => MakeClock(),
            BarTypes.ShowDesktop => MakeShowDesktop(),
            BarTypes.Separator => MakeSeparator(),
            _ => throw new ArgumentException("Type d'élément inconnu : " + type, nameof(type)),
        };
        if (_state.TryGetValue(el, out var live))
        {
            live.Type = type;
            live.Size?.Invoke(el, iconSize, Glass.Roundness);
            live.Refresh?.Invoke(el);
        }
        return el;
    }

    /// <summary>Rafraîchit tous les exemplaires : son, réseau, langue, corbeille, cloche, heure.</summary>
    public void Update()
    {
        if (_tick++ % 4 == 0) QueryBin();   // la corbeille : pas besoin de la regarder deux fois par seconde
        RefreshAll();
    }

    /// <summary>Taille et arrondi des exemplaires (onglet « Personnaliser ») : tous, ou ceux que filtre <paramref name="where"/>
    /// (les petits docks et la barre n'ont pas la même taille d'icône).</summary>
    public void ApplySize(double iconSize, double roundness, Func<FrameworkElement, bool>? where = null)
    {
        foreach (var (el, live) in Snapshot())
            if (where == null || where(el)) live.Size?.Invoke(el, iconSize, roundness);
    }

    /// <summary>Arrête de suivre un élément (la barre l'appelle quand elle le retire de son contenu).</summary>
    public void Release(FrameworkElement element)
    {
        _refs.RemoveAll(r => !r.TryGetTarget(out var e) || ReferenceEquals(e, element));
        _state.Remove(element);
    }

    /// <summary>Arrête de suivre tous les éléments, ou seulement ceux pour lesquels <paramref name="where"/> renvoie vrai
    /// (par exemple « ceux qui sont dans la barre », pour laisser les petits docks tranquilles).</summary>
    public void ReleaseAll(Func<FrameworkElement, bool>? where = null)
    {
        foreach (var (el, _) in Snapshot())
            if (where == null || where(el)) Release(el);
    }

    private List<(FrameworkElement el, Live live)> Snapshot()
    {
        var list = new List<(FrameworkElement, Live)>();
        _refs.RemoveAll(r =>
        {
            if (!r.TryGetTarget(out var e) || !_state.TryGetValue(e, out var live)) return true;
            list.Add((e, live));
            return false;
        });
        return list;
    }

    private void RefreshAll()
    {
        foreach (var (el, live) in Snapshot()) live.Refresh?.Invoke(el);
    }

    private void RefreshType(string type)
    {
        foreach (var (el, live) in Snapshot())
            if (live.Type == type) live.Refresh?.Invoke(el);
    }

    private T Register<T>(T el, Action<T>? refresh, Action<T, double, double>? size) where T : FrameworkElement
    {
        _refs.Add(new WeakReference<FrameworkElement>(el));
        _state.Add(el, new Live
        {
            Refresh = refresh == null ? null : e => refresh((T)e),
            Size = size == null ? null : (e, i, r) => { if (e is T t) size(t, i, r); },
        });
        return el;
    }

    // ------------------------------------------------------------ boutons

    private static TextBlock Glyph(string glyph, double size) => BarWindow.GlyphText(glyph, size);

    /// <summary>Un bouton : s'éclaire au survol, comme les icônes du coin de Windows. <paramref name="square"/> = largeur d'une icône du dock.</summary>
    private Button MakeButton(UIElement content, string tip, bool square = false)
    {
        var hover = new Border { Background = Brushes.Transparent, Child = content };
        var b = new Button
        {
            Style = (Style)_owner.FindResource("Flat"), Content = hover, Tag = null, VerticalAlignment = VerticalAlignment.Center,
            ToolTip = L.T(tip), Focusable = false,
        };
        ToolTipService.SetPlacement(b, BarWindow.TipPlacement);
        ToolTipService.SetInitialShowDelay(b, 250);
        var lit = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255));
        b.MouseEnter += (_, _) => hover.Background = lit;
        b.MouseLeave += (_, _) => hover.Background = Brushes.Transparent;
        return b;
    }

    /// <summary>Taille d'un bouton à survol : la même qu'avant dans les petits docks.</summary>
    private static void SizeButton(Button b, double icon, double roundness, bool square)
    {
        b.Width = square ? icon + 18 : Slot;
        b.Height = icon + 26;
        if (b.Content is Border hover)
        {
            hover.Height = icon;
            hover.Width = square ? icon : Slot - 6;
            hover.CornerRadius = new CornerRadius(16 * roundness);
        }
    }

    private Button MakeTray()
    {
        var b = MakeButton(Glyph("\uE70E", 17), "Afficher les icônes cachées");
        b.Click += (_, _) => _owner.ToggleFlyout("tray", () =>
        {
            var tray = new TrayWidget(new WidgetConfig { Type = "tray", Size = "m" }) { Compact = true };
            return (BarWindow.WidgetBody(tray, double.NaN, double.NaN, 16), tray.Dispose);
        }, b);
        return Register(b, null, (e, i, r) => SizeButton(e, i, r, false));
    }

    private Button MakeLang()
    {
        var text = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var b = MakeButton(text, "Langue du clavier");
        b.Click += (_, _) => _owner.ToggleFlyout("lang", () => (_owner.LanguageBody(), null), b);
        return Register(b, e =>
        {
            var hkl = _owner.CurrentLayout();
            text.Text = BarWindow.LangCode(hkl);
            e.ToolTip = L.T("Clavier : ") + BarWindow.LangName(hkl) + "\n" + L.T("Windows + Espace pour changer");
        }, (e, i, r) => SizeButton(e, i, r, false));
    }

    private Button MakeNetwork()
    {
        var glyph = Glyph("", 20);
        var b = MakeButton(glyph, "Réseau et réglages rapides");
        // Comme les réglages rapides de Windows (Windows + A) : connexion, tuiles et volume
        b.Click += (_, _) => _owner.ToggleFlyout("net", () => (QuickSettings.Build(Network, Sound,
            _owner.CloseFlyout, w => BarWindow.WidgetBody(w, double.NaN, double.NaN, 0)), null), b);
        return Register(b, e =>
        {
            glyph.Text = Network.StateGlyph;
            glyph.Opacity = Network.Online ? 1 : 0.55;
            e.ToolTip = Network.Summary;
        }, (e, i, r) => SizeButton(e, i, r, false));
    }

    private Button MakeSound()
    {
        var glyph = Glyph("", 20);
        var b = MakeButton(glyph, "Son");
        // Volume, choix de la sortie et du micro, mélangeur par appli
        b.Click += (_, _) => _owner.ToggleFlyout("sound", () => (SoundPanel.Build(Sound,
            _owner.CloseFlyout, w => BarWindow.WidgetBody(w, double.NaN, double.NaN, 0)), null), b);
        // Comme sur Windows : la molette sur le haut-parleur règle le volume
        b.MouseWheel += (_, e) =>
        {
            if (CoreAudio.Read() is var (v, _, _))
            {
                CoreAudio.SetVolume(Math.Clamp(v + (e.Delta > 0 ? 0.02f : -0.02f), 0, 1));
                CoreAudio.SetMute(false);
            }
            e.Handled = true;
        };
        return Register(b, e =>
        {
            glyph.Text = Sound.VolumeGlyph;
            e.ToolTip = L.T("Son : ") + Sound.Level;
        }, (e, i, r) => SizeButton(e, i, r, false));
    }

    /// <summary>Cloche des notifications (comme le centre de notifications de Windows), avec sa pastille.</summary>
    private Button MakeBell()
    {
        var count = new TextBlock { FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var badge = new Border
        {
            MinWidth = 17, Height = 17, CornerRadius = new CornerRadius(8.5), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 6, 4, 0), Padding = new Thickness(4, 0, 4, 0), Visibility = Visibility.Collapsed, IsHitTestVisible = false, Child = count,
        };
        var b = MakeButton(new Grid { Children = { Glyph("\uEA8F", 19), badge } }, "Notifications");
        b.Click += (_, _) => App.Current.ToggleNotifications();
        return Register(b, e =>
        {
            e.Visibility = Theme.Current.NotifBell ? Visibility.Visible : Visibility.Collapsed;
            int n = Notifications.Unread;
            count.Text = n > 9 ? "9+" : n.ToString();
            badge.Background = (Brush)_owner.FindResource("Accent");
            badge.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
            e.ToolTip = n > 0 ? (n > 1 ? L.T("Notifications : {0} nouvelles", n) : L.T("Notifications : {0} nouvelle", n)) : L.T("Notifications");
        }, (e, i, r) => SizeButton(e, i, r, false));
    }

    private Button MakeBin()
    {
        var image = new Image { Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.Fant);
        var b = MakeButton(image, "Corbeille", square: true);
        b.Click += (_, _) => ShellUi.Open("shell:RecycleBinFolder");
        b.ContextMenu = new ContextMenu { Placement = PlacementMode.Top };
        b.ContextMenuOpening += (_, _) =>
        {
            var m = b.ContextMenu!;
            m.Placement = BarWindow.TipPlacement;
            m.Items.Clear();
            m.Items.Add(_owner.MenuEntry("Ouvrir la corbeille", "\uE8E5", () => ShellUi.Open("shell:RecycleBinFolder")));
            m.Items.Add(_owner.MenuEntry("Vider la corbeille", "\uE74D", EmptyBin, _binCount > 0));
        };
        b.Tag = image; // pour retrouver l'image (mode test)
        bool? shown = null;
        return Register(b, e =>
        {
            bool full = _binCount > 0;
            e.ToolTip = full ? (_binCount > 1 ? L.T("Corbeille : {0} éléments", _binCount) : L.T("Corbeille : {0} élément", _binCount)) : L.T("Corbeille (vide)");
            if (shown == full && image.Source != null) return;
            shown = full;
            image.Source = BarWindow.BinIcon(full);
        }, (e, i, r) => { SizeButton(e, i, r, true); image.Width = image.Height = i; });
    }

    private Button MakePower()
    {
        var b = MakeButton(Glyph("\uE7E8", 21), "Arrêter ou redémarrer", square: true);
        b.ContextMenu = new ContextMenu { Placement = PlacementMode.Top, PlacementTarget = b };
        foreach (var item in PowerItems()) b.ContextMenu.Items.Add(item);
        b.Click += (_, _) => { b.ContextMenu.Placement = BarWindow.TipPlacement; b.ContextMenu.IsOpen = true; };
        return Register(b, null, (e, i, r) => SizeButton(e, i, r, true));
    }

    /// <summary>Toutes les applis et les jeux (même menu clic droit que le dock : <see cref="BarWindow.BuildAppsMenu"/>).</summary>
    private Button MakeApps()
    {
        var face = new Border
        {
            CornerRadius = new CornerRadius(16), Background = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), BorderThickness = new Thickness(1),
            Child = Glyph("\uE70E", 22),
        };
        var b = MakeButton(face, "Toutes les applis et les jeux", square: true);
        b.Click += (_, _) => App.Current.ExpandPanel(focusSearch: false);
        b.ContextMenu = _owner.BuildAppsMenu();
        return Register(b, null, (e, i, r) =>
        {
            SizeButton(e, i, r, true);
            face.CornerRadius = new CornerRadius(16 * r);
        });
    }

    private Button MakeSearch()
    {
        var b = MakeButton(Glyph("\uE721", 19), "Rechercher", square: true);
        b.Click += (_, _) => App.Current.ToggleSearch();
        return Register(b, null, (e, i, r) => SizeButton(e, i, r, true));
    }

    /// <summary>Toutes les fenêtres ouvertes d'un coup. Caché quand la vue d'ensemble est coupée dans les Paramètres.</summary>
    private Button MakeOverview()
    {
        var b = MakeButton(Glyph("\uE7C4", 19), "Vue d'ensemble des fenêtres", square: true);
        b.Click += (_, _) => App.Current.ToggleOverview();
        return Register(b, e => e.Visibility = Theme.Current.Overview ? Visibility.Visible : Visibility.Collapsed, (e, i, r) => SizeButton(e, i, r, true));
    }

    /// <summary>
    /// Les bureaux virtuels : un point par bureau, une pastille de couleur pour celui affiché (au-delà de
    /// <see cref="DeskMath.MaxDots"/> : « 3 / 9 »). Clic sur un point : y aller ; molette : bureau voisin ; clic droit : menu.
    /// Caché quand les bureaux de Nacre sont coupés.
    /// </summary>
    private Button MakeDesktops()
    {
        var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var text = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var b = MakeButton(new Grid { Children = { dots, text } }, "Bureaux virtuels");
        int clicked = -1;
        // Le point visé (chaque point garde son numéro dans Tag) ; ailleurs : la vue d'ensemble
        b.PreviewMouseLeftButtonDown += (_, e) => clicked = e.OriginalSource is FrameworkElement { Tag: int i } ? i : -1;
        b.Click += (_, _) =>
        {
            if (clicked >= 0) Desks.GoTo(clicked);
            else App.Current.ToggleOverview();
        };
        b.MouseWheel += (_, e) => { Desks.Go(e.Delta > 0 ? -1 : 1); e.Handled = true; };
        b.ContextMenu = new ContextMenu { Placement = PlacementMode.Top };
        b.ContextMenuOpening += (_, _) =>
        {
            var m = b.ContextMenu!;
            m.Placement = BarWindow.TipPlacement;
            m.Items.Clear();
            m.Items.Add(_owner.MenuEntry(L.T("Nouveau bureau"), "\uE710", () => Desks.New(go: true)));
            m.Items.Add(_owner.MenuEntry(L.T("Fermer ce bureau"), "\uE711", () => Desks.Close(Desks.CurrentIndex), Desks.All.Count > 1));
            m.Items.Add(new Separator());
            m.Items.Add(_owner.MenuEntry(L.T("Vue d'ensemble des fenêtres"), "\uE7C4", () => App.Current.ToggleOverview(), Theme.Current.Overview));
        };
        string shownKey = "";
        return Register(b, e =>
        {
            e.Visibility = Desks.Enabled ? Visibility.Visible : Visibility.Collapsed;
            int n = Desks.All.Count, cur = Desks.CurrentIndex;
            if (n == 0) return;
            e.ToolTip = L.T("Bureau {0} sur {1}", cur + 1, n) + (string.IsNullOrWhiteSpace(Desks.All[Math.Max(0, cur)].Name) ? "" : " — " + Desks.NameOf(cur))
                + "\n" + L.T("Molette : bureau voisin. Clic droit : nouveau bureau.");
            var key = n + ":" + cur;
            if (key == shownKey) return;
            bool grow = shownKey.StartsWith(n + ":"); // même nombre : la pastille glisse d'un point à l'autre
            shownKey = key;
            bool asText = n > DeskMath.MaxDots;
            text.Visibility = asText ? Visibility.Visible : Visibility.Collapsed;
            dots.Visibility = asText ? Visibility.Collapsed : Visibility.Visible;
            text.Text = $"{cur + 1} / {n}";
            if (asText) return;
            if (dots.Children.Count != n)
            {
                dots.Children.Clear();
                for (int i = 0; i < n; i++)
                {
                    var dot = new Border { Height = 7, Width = 7, CornerRadius = new CornerRadius(3.5), IsHitTestVisible = false };
                    // Une zone de clic plus large que le point
                    dots.Children.Add(new Border { Tag = i, Background = Brushes.Transparent, Padding = new Thickness(3, 10, 3, 10), Child = dot });
                }
            }
            for (int i = 0; i < n; i++)
            {
                var dot = (Border)((Border)dots.Children[i]).Child;
                bool on = i == cur;
                if (on) dot.SetResourceReference(Border.BackgroundProperty, "Accent");
                else dot.Background = new SolidColorBrush(Color.FromArgb(0x90, 255, 255, 255));
                if (grow) Motion.Run(dot, FrameworkElement.WidthProperty, Motion.Settle, on ? 14 : 7);
                else { dot.BeginAnimation(FrameworkElement.WidthProperty, null); dot.Width = on ? 14 : 7; }
            }
        }, (e, i, r) =>
        {
            // Largeur libre : elle suit le nombre de bureaux (voir DesksWidth)
            (e.Width, e.MinWidth, e.Height) = (double.NaN, i + 18, i + 26);
            if (e.Content is Border hover) { (hover.Width, hover.MinWidth, hover.Height) = (double.NaN, i, i); hover.CornerRadius = new CornerRadius(16 * r); hover.Padding = new Thickness(8, 0, 8, 0); }
        });
    }

    /// <summary>Largeur de l'indicateur des bureaux dans le dock (pour la largeur du dock, avant même qu'il soit dessiné).</summary>
    internal static double DesksWidth(double icon) => Math.Max(icon + 18, DeskMath.DotsWidth(Desks.All.Count) + 16);

    private static string ClockPattern => Theme.Current.ClockFormat switch
    {
        "24s" => "HH:mm:ss",
        "12" => "h:mm tt",
        _ => "HH:mm",
    };

    /// <summary>L'heure et la date (format réglé dans « Horloge »). Un clic ouvre le calendrier.</summary>
    private Button MakeClock()
    {
        var time = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };
        var date = new TextBlock { FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(0xB3, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center };
        var b = MakeButton(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { time, date } }, "Calendrier");
        b.Click += (_, _) => _owner.ToggleFlyout("calendar", () =>
        {
            var cal = new CalendarWidget(new WidgetConfig { Type = "calendar", Size = "m" });
            return (BarWindow.WidgetBody(cal, double.NaN, double.NaN, 16), cal.Dispose);
        }, b);
        return Register(b, e =>
        {
            var now = DateTime.Now;
            time.Text = now.ToString(ClockPattern, CultureInfo.InvariantCulture);
            date.Visibility = Theme.Current.ClockDate ? Visibility.Visible : Visibility.Collapsed;
            date.Text = now.ToString("ddd d MMM", L.Culture);
        }, (e, i, r) =>
        {
            e.Height = i + 26;
            if (e.Content is Border hover) { hover.Height = i; hover.CornerRadius = new CornerRadius(16 * r); hover.Padding = new Thickness(8, 0, 8, 0); }
        });
    }

    /// <summary>Une bande fine de 1 case, tout au bout : un clic réduit toutes les fenêtres.</summary>
    private Button MakeShowDesktop()
    {
        var line = new Border { Width = 2, Background = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center };
        var b = MakeButton(line, "Afficher le bureau");
        b.Click += (_, _) => WindowTracker.MinimizeAll();
        return Register(b, null, (e, i, r) =>
        {
            e.Width = i / 2;
            e.Height = i + 26;
            if (e.Content is Border hover) { hover.Height = i; hover.Width = double.NaN; hover.CornerRadius = new CornerRadius(0); }
        });
    }

    /// <summary>Un trait vertical, large d'1 case.</summary>
    private Border MakeSeparator()
    {
        var line = new Border { Width = 1, Background = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center };
        var cell = new Border { VerticalAlignment = VerticalAlignment.Center, Child = line, IsHitTestVisible = false };
        return Register(cell, null, (e, i, r) =>
        {
            e.Width = i / 2;
            e.Height = i;
            line.Height = i * 0.7;
        });
    }

    // ------------------------------------------------------------ corbeille

    [StructLayout(LayoutKind.Sequential)]
    private struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHQueryRecycleBin(string? root, ref SHQUERYRBINFO info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? root, uint flags);

    private void QueryBin()
    {
        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        if (SHQueryRecycleBin(null, ref info) == 0) _binCount = info.i64NumItems;
    }

    /// <summary>Windows demande lui-même confirmation avant de vider.</summary>
    private void EmptyBin()
    {
        SHEmptyRecycleBin(_owner.Hwnd, null, 0);
        QueryBin();
        RefreshAll();
    }

    // ------------------------------------------------------------ alimentation

    [DllImport("powrprof.dll")] private static extern bool SetSuspendState(bool hibernate, bool force, bool wakeupEventsDisabled);
    [DllImport("user32.dll")] private static extern bool LockWorkStation();

    internal IEnumerable<object> PowerItems()
    {
        yield return _owner.MenuEntry("Verrouiller", "\uE72E", () => LockWorkStation());
        yield return _owner.MenuEntry("Mettre en veille", "\uE708", () => SetSuspendState(false, false, false));
        yield return _owner.MenuEntry("Se déconnecter", "\uF3B1", () => Run("shutdown", "/l"));
        yield return new Separator();
        yield return _owner.MenuEntry("Redémarrer", "\uE777", () => Run("shutdown", "/r /t 0"));
        yield return _owner.MenuEntry("Arrêter", "\uE7E8", () => Run("shutdown", "/s /t 0"));
        yield return new Separator();
        yield return _owner.MenuEntry("Quitter Nacre", "", () => App.Current.Quit());
    }

    private static void Run(string exe, string args) =>
        Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true });
}
