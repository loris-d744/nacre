using System.Collections.Specialized;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Nacre.Models;
using Nacre.Services;
using MsNotifyIcon = ManagedShell.WindowsTray.NotifyIcon;

namespace Nacre.Views;

/// <summary>Petits outils partagés par les widgets qui remplacent le coin en bas à droite de Windows.</summary>
internal static class ShellUi
{
    public static void Open(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
        catch (Exception ex) { App.Log(ex); }
    }

    /// <summary>Petit bouton « pilule » : icône et texte.</summary>
    public static Button Pill(string glyph, string text, Action onClick, string? tip = null)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 12, 0) };
        content.Children.Add(new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0), Foreground = Brushes.White });
        content.Children.Add(new TextBlock { Text = text, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White });
        var b = new Button
        {
            Style = (Style)Application.Current.Resources["Flat"], Height = 32, ToolTip = tip, Margin = new Thickness(0, 0, 8, 0),
            Content = new Border { Height = 32, CornerRadius = new CornerRadius(16), Background = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)), Child = content },
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    public static UIElement Docked(UIElement e, Dock dock)
    {
        DockPanel.SetDock(e, dock);
        return e;
    }
}

// =================================================================== Son

/// <summary>Volume et sourdine de la sortie audio, comme le volet du son de Windows.</summary>
public sealed class SoundWidget : Widget
{
    /// <summary>Une seule ligne (sourdine, curseur, pourcentage) : dans les réglages rapides.</summary>
    public bool Compact { get; set; }

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private float _volume;
    private bool _muted, _available;
    private string _device = "";
    private bool _dragging;

    // Éléments mis à jour sur place (pas de reconstruction pendant qu'on glisse le curseur)
    private TextBlock? _pct, _glyph, _name;
    private Border? _fill, _knob;
    private Grid? _track;

    public SoundWidget(WidgetConfig c) : base(c)
    {
        Sample();
        _timer.Tick += (_, _) => { if (!_dragging) { bool was = _available; Sample(); if (was != _available) Invalidate(); else Show(); } };
        _timer.Start();
    }

    private void Sample()
    {
        var r = CoreAudio.Read();
        _available = r != null;
        if (r is var (v, m, n)) { _volume = v; _muted = m; _device = n; }
    }

    public string VolumeGlyph => _muted || _volume <= 0.001 ? "" : _volume < 0.34 ? "" : _volume < 0.67 ? "" : "";
    public string Level => !_available ? "Aucune sortie audio" : _muted ? "Muet" : $"{Math.Round(_volume * 100)} %";

    private void Show()
    {
        if (_pct != null) _pct.Text = _muted ? "Muet" : $"{Math.Round(_volume * 100)} %";
        if (_glyph != null) _glyph.Text = VolumeGlyph;
        if (_name != null) _name.Text = _device;
        if (_track != null && _fill != null && _knob != null && _track.ActualWidth > 0)
        {
            double w = _track.ActualWidth, x = (_muted ? 0 : _volume) * (w - 18);
            _fill.Width = x + 9;
            _knob.Margin = new Thickness(x, 0, 0, 0);
            _fill.Opacity = _muted ? 0.35 : 1;
        }
    }

    public override FrameworkElement Build()
    {
        if (!_available) return (FrameworkElement)Placeholder("", "Aucune sortie audio");

        // Bouton sourdine
        _glyph = Glyph(VolumeGlyph, 18);
        var mute = new Button
        {
            Style = (Style)Application.Current.Resources["Flat"], Width = 42, Height = 42, ToolTip = T("Couper / remettre le son"),
            Content = new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(21), Background = new SolidColorBrush(Color.FromArgb(0x2E, 255, 255, 255)), Child = _glyph },
        };
        mute.Click += (_, _) => { _muted = !_muted; CoreAudio.SetMute(_muted); Show(); };

        _pct = Text("", Size == "s" ? 30 : 28, FontWeights.Light);
        _pct.VerticalAlignment = VerticalAlignment.Center;
        _name = Text(_device, 13, brush: Dim);

        // Curseur de volume maison : glisser, cliquer ou molette
        _track = new Grid { Height = 30, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        _track.Children.Add(new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromArgb(0x2E, 255, 255, 255)) });
        _fill = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = Accent, HorizontalAlignment = HorizontalAlignment.Left };
        _knob = new Border
        {
            Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 6, ShadowDepth = 1, Opacity = 0.4 },
        };
        _track.Children.Add(_fill);
        _track.Children.Add(_knob);
        _track.SizeChanged += (_, _) => Show();
        _track.MouseLeftButtonDown += (s, e) => { _dragging = true; _track.CaptureMouse(); SetFrom(e); e.Handled = true; };
        _track.MouseMove += (s, e) => { if (_dragging) SetFrom(e); };
        _track.MouseLeftButtonUp += (s, e) => { _dragging = false; _track.ReleaseMouseCapture(); e.Handled = true; };
        _track.MouseWheel += (s, e) => { _volume = Math.Clamp(_volume + (e.Delta > 0 ? 0.02f : -0.02f), 0, 1); _muted = false; CoreAudio.SetVolume(_volume); Show(); e.Handled = true; };

        if (Compact)
        {
            _pct.FontSize = 14;
            _pct.FontWeight = FontWeights.SemiBold;
            _pct.Width = 52;
            _pct.TextAlignment = TextAlignment.Right;
            var line = new DockPanel();
            line.Children.Add(ShellUi.Docked(mute, Dock.Left));
            line.Children.Add(ShellUi.Docked(_pct, Dock.Right));
            _track.Margin = new Thickness(12, 0, 4, 0);
            _track.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(_track);
            line.ToolTip = _device;
            Show();
            return line;
        }

        FrameworkElement root;
        if (Size == "s")
        {
            var head = new DockPanel { LastChildFill = false };
            head.Children.Add(ShellUi.Docked(mute, Dock.Left));
            _pct.HorizontalAlignment = HorizontalAlignment.Right;
            head.Children.Add(ShellUi.Docked(_pct, Dock.Right));
            root = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children = { head, new Border { Height = 12 }, Text("Son", 15, FontWeights.SemiBold), _name, new Border { Height = 8 }, _track },
            };
        }
        else
        {
            var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Children = { Text("Son", 15, FontWeights.SemiBold), _name } };
            var head = new DockPanel();
            head.Children.Add(ShellUi.Docked(mute, Dock.Left));
            head.Children.Add(ShellUi.Docked(_pct, Dock.Right));
            head.Children.Add(titles);
            var buttons = new WrapPanel
            {
                Children =
                {
                    ShellUi.Pill("", "Sortie", () => ShellUi.Open("ms-settings:sound"), "Choisir la sortie audio"),
                    ShellUi.Pill("", "Mixeur", () => ShellUi.Open("ms-settings:apps-volume"), "Volume de chaque appli"),
                },
            };
            root = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { head, new Border { Height = 10 }, _track, new Border { Height = 10 }, buttons } };
        }
        Show();
        return root;
    }

    private void SetFrom(MouseEventArgs e)
    {
        if (_track == null) return;
        double w = Math.Max(1, _track.ActualWidth - 18);
        _volume = (float)Math.Clamp((e.GetPosition(_track).X - 9) / w, 0, 1);
        _muted = false;
        CoreAudio.SetVolume(_volume);
        Show();
    }

    public override void Dispose() => _timer.Stop();
}

// =================================================================== Réseau

/// <summary>La connexion en cours (Wi-Fi ou câble), l'accès à Internet et le débit en direct.</summary>
public sealed class NetworkWidget : Widget
{
    /// <summary>false : sans les boutons du bas (dans les réglages rapides, qui ont les leurs).</summary>
    public bool ShowButtons { get; set; } = true;

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private string _name = "…", _status = "", _glyph = "";
    private bool _online;

    /// <summary>Icône de l'état de la connexion (Wi-Fi selon le signal, câble, hors ligne).</summary>
    public string StateGlyph => _glyph;
    public bool Online => _online;
    public string Summary => $"{_name} — {_status}";
    private double _down, _up;
    private int _tick;
    private TextBlock? _downText, _upText;

    public NetworkWidget(WidgetConfig c) : base(c)
    {
        _ = ReadProfileAsync();
        _timer.Tick += (_, _) =>
        {
            // Économie : le débit n'est mesuré que quand il est affiché (volet ouvert, widget visible)
            if (_downText?.IsVisible == true || _upText?.IsVisible == true)
            {
                SampleSpeed();
                if (_downText != null) _downText.Text = Speed(_down);
                if (_upText != null) _upText.Text = Speed(_up);
            }
            // L'état de la connexion : relu quand Windows signale un changement, sinon de temps en temps
            if (++_tick % 30 == 0) _ = ReadProfileAsync();
        };
        _timer.Start();
        _onStatus = _ => Application.Current?.Dispatcher.BeginInvoke(() => { _cards = null; _ = ReadProfileAsync(); });
        try { Windows.Networking.Connectivity.NetworkInformation.NetworkStatusChanged += _onStatus; } catch { }
    }

    private readonly Windows.Networking.Connectivity.NetworkStatusChangedEventHandler _onStatus;

    public override void Dispose()
    {
        _timer.Stop();
        try { Windows.Networking.Connectivity.NetworkInformation.NetworkStatusChanged -= _onStatus; } catch { }
    }

    private async Task ReadProfileAsync()
    {
        var (name, status, glyph, online) = await Task.Run(() =>
        {
            try
            {
                var p = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
                if (p == null) return ("Pas de réseau", "Hors ligne", "", false);
                var level = p.GetNetworkConnectivityLevel();
                bool internet = level == Windows.Networking.Connectivity.NetworkConnectivityLevel.InternetAccess;
                string st = internet ? T("Connecté à Internet") : T("Connecté, sans Internet");
                if (p.IsWlanConnectionProfile)
                {
                    byte bars = p.GetSignalBars() ?? 4;
                    string g = bars <= 1 ? "" : bars == 2 ? "" : bars == 3 ? "" : "";
                    return (p.WlanConnectionProfileDetails?.GetConnectedSsid() ?? p.ProfileName, st, g, internet);
                }
                return (p.ProfileName is { Length: > 0 } n ? n : "Ethernet", st + " · " + T("câble"), "", internet);
            }
            catch { return ("Réseau", "État inconnu", "", false); }
        });
        bool changed = (name, status, glyph, online) != (_name, _status, _glyph, _online);
        (_name, _status, _glyph, _online) = (name, status, glyph, online);
        if (changed) Invalidate();
    }

    // Mesure partagée entre le widget du bureau et le petit dock : les cartes réseau ne sont lues qu'une fois par seconde
    private static long _sharedRx, _sharedTx, _sharedAt;
    private static double _sharedDown, _sharedUp;
    private static NetworkInterface[]? _cards;
    private static long _cardsAt;

    private void SampleSpeed()
    {
        long now = Environment.TickCount64;
        if (_sharedAt != 0 && now - _sharedAt < 800) { (_down, _up) = (_sharedDown, _sharedUp); return; }
        long rx = 0, tx = 0;
        try
        {
            // La liste des cartes est longue à demander à Windows : relue de temps en temps, seuls les compteurs le sont chaque seconde
            if (_cards == null || now - _cardsAt > 20_000)
                (_cards, _cardsAt) = (NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up
                    && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)).ToArray(), now);
            foreach (var n in _cards)
            {
                var s = n.GetIPStatistics();
                rx += s.BytesReceived;
                tx += s.BytesSent;
            }
        }
        catch { _cards = null; return; }
        // Après une pause (volet fermé) : nouveau point de départ, pas une moyenne sur toute la pause
        if (_sharedAt == 0 || now - _sharedAt > 3000) (_sharedDown, _sharedUp) = (0, 0);
        else
        {
            double seconds = Math.Max(0.5, (now - _sharedAt) / 1000.0);
            _sharedDown = Math.Max(0, rx - _sharedRx) / seconds;
            _sharedUp = Math.Max(0, tx - _sharedTx) / seconds;
        }
        (_sharedRx, _sharedTx, _sharedAt) = (rx, tx, now);
        (_down, _up) = (_sharedDown, _sharedUp);
    }

    private static string Speed(double bytesPerSec) => bytesPerSec switch
    {
        >= 1_000_000 => T("{0:0.0} Mo/s", bytesPerSec / 1_000_000),
        >= 1_000 => T("{0:0} ko/s", bytesPerSec / 1_000),
        _ => T("{0:0} o/s", bytesPerSec),
    };

    public override FrameworkElement Build()
    {
        var icon = new Border
        {
            Width = 42, Height = 42, CornerRadius = new CornerRadius(21),
            Background = _online ? Accent : new SolidColorBrush(Color.FromArgb(0x2E, 255, 255, 255)),
            Child = Glyph(_glyph, 18),
        };
        _downText = Text(Speed(_down), 15, FontWeights.SemiBold);
        _upText = Text(Speed(_up), 15, FontWeights.SemiBold);
        FrameworkElement Rate(string glyph, TextBlock value) => new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 18, 0),
            Children = { new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 13, Foreground = Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) }, value },
        };

        if (Size == "s")
        {
            return new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new Grid { HorizontalAlignment = HorizontalAlignment.Left, Children = { icon } },
                    new Border { Height = 10 },
                    Text(_name, 15, FontWeights.SemiBold), Text(_status, 12, brush: Dim),
                    new Border { Height = 8 },
                    Rate("", _downText),
                },
            };
        }
        var head = new DockPanel();
        head.Children.Add(ShellUi.Docked(icon, Dock.Left));
        head.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Children = { Text(_name, 15, FontWeights.SemiBold), Text(_status, 13, brush: Dim) } });
        var rates = new StackPanel { Orientation = Orientation.Horizontal, Children = { Rate("", _downText), Rate("", _upText) } };
        if (!ShowButtons) return new StackPanel { Children = { head, new Border { Height = 10 }, rates } };
        var buttons = new WrapPanel
        {
            Children =
            {
                ShellUi.Pill("", "Wi-Fi", () => ShellUi.Open("ms-availablenetworks:"), "Choisir un réseau Wi-Fi"),
                ShellUi.Pill("", "Réglages", () => ShellUi.Open("ms-settings:network"), "Paramètres réseau"),
                ShellUi.Pill("", "Rapides", () => Native.NativeMethods.SendWinKey('A'), "Réglages rapides (Wi-Fi, Bluetooth, mode avion…)"),
            },
        };
        return new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { head, new Border { Height = 12 }, rates, new Border { Height = 12 }, buttons } };
    }

}

// =================================================================== Icônes cachées

/// <summary>Les icônes de la zone de notification (Steam, Discord, iCUE…), avec leurs vrais menus.</summary>
public sealed class TrayWidget : Widget
{
    /// <summary>Dans le volet du petit dock : la grille prend juste la place des icônes (pas de vide).</summary>
    public bool Compact { get; init; }

    public TrayWidget(WidgetConfig c) : base(c) => App.Current.Tray.Icons.CollectionChanged += OnIcons;

    private void OnIcons(object? s, NotifyCollectionChangedEventArgs e) => Invalidate();

    public override FrameworkElement Build()
    {
        var tray = App.Current.Tray;
        if (tray.Icons.Count == 0)
            return (FrameworkElement)Placeholder("", tray.Started ? "Aucune icône cachée" : "Zone de notification indisponible");

        var icons = tray.Icons.ToList();
        var wrap = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left };
        if (Compact)
        {
            // Au plus 6 par ligne, et des lignes aussi pleines que possible (8 icônes : 2 lignes de 4)
            int rows = (icons.Count + 5) / 6, cols = (icons.Count + rows - 1) / rows;
            wrap.Width = cols * 44;
        }
        foreach (var icon in icons)
        {
            var cell = new Border
            {
                Width = 44, Height = 44, CornerRadius = new CornerRadius(12), Background = Brushes.Transparent,
                ToolTip = icon.Title, DataContext = icon,
                Child = new Image { Source = icon.Icon, Width = 22, Height = 22, Stretch = Stretch.Uniform },
            };
            RenderOptions.SetBitmapScalingMode(cell.Child, BitmapScalingMode.HighQuality);
            cell.MouseEnter += (s, e) =>
            {
                cell.Background = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255));
                // L'appli place sa bulle ou son menu par rapport à l'icône
                TrayHost.SetPlacement(icon, new Rect(cell.PointToScreen(new Point(0, 0)), cell.PointToScreen(new Point(cell.ActualWidth, cell.ActualHeight))));
                TrayHost.MouseEnter(icon);
            };
            cell.MouseLeave += (s, e) => { cell.Background = Brushes.Transparent; TrayHost.MouseLeave(icon); };
            cell.MouseMove += (s, e) => TrayHost.MouseMove(icon);
            cell.MouseDown += (s, e) =>
            {
                // Clic droit : le volet reste ouvert pendant que l'appli affiche son menu
                // (sinon il se ferme en même temps, et certaines applis referment aussitôt leur menu)
                if (e.ChangedButton == MouseButton.Right) HoldFlyout(cell);
                TrayHost.MouseDown(icon, e.ChangedButton);
                e.Handled = true;
            };
            cell.MouseUp += (s, e) => { TrayHost.MouseUp(icon, e.ChangedButton); e.Handled = true; };
            wrap.Children.Add(cell);
        }
        var title = Text("Icônes cachées", 14, FontWeights.SemiBold, Dim);
        title.Margin = new Thickness(4, 0, 0, 6);
        var panel = new DockPanel();
        panel.Children.Add(ShellUi.Docked(title, Dock.Top));
        panel.Children.Add(Compact ? wrap : new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = wrap });
        return panel;
    }

    public override void Dispose() => App.Current.Tray.Icons.CollectionChanged -= OnIcons;

    private System.Windows.Threading.DispatcherTimer? _hold;

    /// <summary>
    /// Garde le volet ouvert tant que le menu de l'appli est là. Quand il se ferme : le volet reste
    /// si la souris est dessus, sinon il se ferme aussi (comme sur Windows).
    /// </summary>
    private void HoldFlyout(FrameworkElement cell)
    {
        DependencyObject? d = cell;
        while (d != null && d is not System.Windows.Controls.Primitives.Popup) d = LogicalTreeHelper.GetParent(d) ?? VisualTreeHelper.GetParent(d);
        if (d is not System.Windows.Controls.Primitives.Popup popup) return;
        popup.StaysOpen = true;
        _hold?.Stop();
        var start = DateTime.Now;
        bool seen = false;
        Native.NativeMethods.GetCursorPos(out var anchor);
        _hold = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _hold.Tick += (_, _) =>
        {
            if (!popup.IsOpen) { _hold!.Stop(); return; }
            BringMenuOnScreen(anchor.X, anchor.Y);
            bool open = AppMenuOpen();
            if (open) { seen = true; return; }
            // Laisser à l'appli le temps d'ouvrir son menu. Pas de menu classique (Steam dessine le sien) :
            // le volet se ferme, ces applis n'affichent leur menu qu'une fois le volet parti.
            if (!seen && (DateTime.Now - start).TotalMilliseconds < 500) return;
            _hold!.Stop();
            if (seen && popup.Child is FrameworkElement root && root.IsVisible && MouseOver(root)) popup.StaysOpen = false;
            else popup.IsOpen = false;
        };
        _hold.Start();
    }

    /// <summary>
    /// Un menu d'appli est ouvert : menu classique de Windows, ou petite fenêtre « toujours devant » près de
    /// la souris (Discord dessine son propre menu). Steam pose d'abord une fenêtre loin de l'icône et
    /// n'affiche son menu qu'une fois le volet fermé : elle ne compte pas.
    /// </summary>
    private static bool AppMenuOpen()
    {
        var fg = Native.NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        uint thread = Native.NativeMethods.GetWindowThreadProcessId(fg, out uint pid);
        if (pid == Environment.ProcessId) return false;
        var info = new GuiThreadInfo { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<GuiThreadInfo>() };
        if (GetGUIThreadInfo(thread, ref info) && (info.flags & 0x4 /* GUI_INMENUMODE */) != 0) return true;
        if ((GetWindowLong(fg, -20 /* GWL_EXSTYLE */) & 0x8 /* WS_EX_TOPMOST */) == 0 || !GetWindowRect(fg, out var r)) return false;
        Native.NativeMethods.GetCursorPos(out var p);
        const int near = 400;
        return r.Right - r.Left < 1200 && p.X > r.Left - near && p.X < r.Right + near && p.Y > r.Top - near && p.Y < r.Bottom + near;
    }

    /// <summary>
    /// Certaines applis (Xbox) calculent mal la place de leur menu sans la barre Windows et l'ouvrent hors
    /// de l'écran : on le ramène juste au-dessus de l'icône, son coin bas-droit sous la souris.
    /// </summary>
    private static void BringMenuOnScreen(int x, int y)
    {
        var fg = Native.NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero) return;
        Native.NativeMethods.GetWindowThreadProcessId(fg, out uint pid);
        if (pid == Environment.ProcessId || !GetWindowRect(fg, out var r)) return;
        // L'ensemble des écrans : il commence avant 0 si un écran est à gauche ou au-dessus du principal
        int vx = GetSystemMetrics(76 /* SM_XVIRTUALSCREEN */), vy = GetSystemMetrics(77 /* SM_YVIRTUALSCREEN */);
        int vw = GetSystemMetrics(78 /* SM_CXVIRTUALSCREEN */), vh = GetSystemMetrics(79 /* SM_CYVIRTUALSCREEN */);
        int sw = GetSystemMetrics(0), sh = GetSystemMetrics(1);
        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        if (w <= 0 || h <= 0 || w > sw / 2 || h > sh) return;
        if (r.Right <= vx + vw && r.Bottom <= vy + vh && r.Left >= vx && r.Top >= vy) return; // déjà à l'écran
        int nx = Math.Clamp(x - w, 0, sw - w), ny = Math.Clamp(y - h - 8, 0, sh - h);
        SetWindowPos(fg, IntPtr.Zero, nx, ny, 0, 0, 0x0001 | 0x0004 | 0x0010 /* NOSIZE | NOZORDER | NOACTIVATE */);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private static bool MouseOver(FrameworkElement el)
    {
        Native.NativeMethods.GetCursorPos(out var p);
        var tl = el.PointToScreen(new Point(0, 0));
        var br = el.PointToScreen(new Point(el.ActualWidth, el.ActualHeight));
        return p.X >= tl.X && p.X <= br.X && p.Y >= tl.Y && p.Y <= br.Y;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int cbSize; public uint flags;
        public IntPtr active, focus, capture, menuOwner, moveSize, caret;
        public int left, top, right, bottom;
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int index);
    private struct Rect32 { public int Left, Top, Right, Bottom; }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect32 rect);
}
