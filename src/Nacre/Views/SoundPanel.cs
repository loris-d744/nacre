using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Nacre.Native;
using Nacre.Services;

namespace Nacre.Views;

/// <summary>
/// Le volet du bouton son du petit dock : le volume, le choix de la sortie (haut-parleurs, casque…),
/// le micro et son choix, puis le mélangeur (le volume de chaque appli).
/// </summary>
internal sealed class SoundPanel
{
    private const double PanelWidth = 340;
    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly Brush Faint = Ink.A(0x26);
    private static readonly Brush Hover = Ink.A(0x1A);
    private static readonly Brush Dim = Ink.A(0xB0);
    private static readonly Dictionary<string, ImageSource?> IconCache = new();

    private readonly Action _close;
    private readonly StackPanel _outputs = new(), _inputs = new(), _mixer = new();
    private readonly StackPanel _micSection = new();
    private VolumeSlider? _mic;
    private TextBlock? _micPct, _micGlyph;
    private string _outKey = "", _inKey = "", _appsKey = "";
    private bool _outOpen, _inOpen;
    private readonly List<(AudioApp app, VolumeSlider slider, TextBlock pct, UIElement icon)> _rows = new();

    private SoundPanel(Action close) => _close = close;

    public static FrameworkElement Build(SoundWidget sound, Action close, Func<Widget, FrameworkElement> live)
    {
        var p = new SoundPanel(close);
        sound.Compact = true;

        var root = new StackPanel { Margin = new Thickness(20, 18, 20, 14), Width = PanelWidth };
        root.Children.Add(Title("Son"));
        root.Children.Add(live(sound));
        root.Children.Add(new Border { Height = 6 });
        root.Children.Add(p._outputs);

        // Micro : volume, sourdine et choix de l'appareil
        p._micSection.Children.Add(Separator());
        p._micSection.Children.Add(Title("Micro"));
        p._micSection.Children.Add(p.MicRow());
        p._micSection.Children.Add(new Border { Height = 6 });
        p._micSection.Children.Add(p._inputs);
        root.Children.Add(p._micSection);

        root.Children.Add(Separator());
        root.Children.Add(Title("Mélangeur"));
        root.Children.Add(new ScrollViewer
        {
            Content = p._mixer, MaxHeight = 330, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0, 0, -8, 0), Padding = new Thickness(0, 0, 8, 0),
        });

        root.Children.Add(Separator());
        var bottom = new DockPanel { LastChildFill = false };
        bottom.Children.Add(ShellUi.Docked(ShellUi.Pill("", "Paramètres son", () => p.Open("ms-settings:sound"), "Tous les réglages du son"), Dock.Left));
        bottom.Children.Add(ShellUi.Docked(ShellUi.Pill("", "Mélangeur Windows", () => p.Open("ms-settings:apps-volume"), "Le mélangeur des paramètres de Windows"), Dock.Right));
        root.Children.Add(bottom);

        p.Refresh();
        // Les applis commencent ou arrêtent de jouer, un casque se branche… : on relit régulièrement
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        timer.Tick += (_, _) => p.Refresh();
        root.Loaded += (_, _) => timer.Start();
        root.Unloaded += (_, _) => { timer.Stop(); sound.Compact = false; };
        return root;
    }

    private void Open(string uri) { _close(); ShellUi.Open(uri); }

    private void Refresh()
    {
        RefreshDevices(CoreAudio.Output, _outputs, ref _outKey, _outOpen, v => _outOpen = v);
        RefreshDevices(CoreAudio.Input, _inputs, ref _inKey, _inOpen, v => _inOpen = v);
        RefreshMic();
        RefreshApps();
    }

    // ------------------------------------------------------------ appareils

    private void RefreshDevices(int flow, StackPanel host, ref string lastKey, bool open, Action<bool> setOpen)
    {
        var devices = CoreAudio.Devices(flow);
        if (flow == CoreAudio.Input) _micSection.Visibility = devices.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        string key = open + "|" + string.Join("|", devices.Select(d => d.Id + d.IsDefault));
        if (key == lastKey) return;
        lastKey = key;
        host.Children.Clear();
        if (devices.Count == 0) return;

        var current = devices.FirstOrDefault(d => d.IsDefault) ?? devices[0];
        string glyph = flow == CoreAudio.Input ? "" : current.Name.Contains("casque", StringComparison.OrdinalIgnoreCase)
            || current.Name.Contains("headphone", StringComparison.OrdinalIgnoreCase) || current.Name.Contains("headset", StringComparison.OrdinalIgnoreCase) ? "" : "";

        // L'appareil en cours ; un clic déroule la liste des autres (comme sur Windows)
        var head = new DockPanel();
        head.Children.Add(ShellUi.Docked(new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 15, Foreground = Ink.Full, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 10, 0) }, Dock.Left));
        if (devices.Count > 1)
            head.Children.Add(ShellUi.Docked(new TextBlock { Text = open ? "" : "", FontFamily = Icons, FontSize = 11, Foreground = Dim, VerticalAlignment = VerticalAlignment.Center }, Dock.Right));
        head.Children.Add(new TextBlock { Text = current.Name, FontSize = 13, Foreground = Ink.Full, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        var headButton = Row(head, () => { if (devices.Count > 1) { setOpen(!open); Refresh(); } },
            devices.Count > 1 ? (flow == CoreAudio.Input ? "Choisir le micro" : "Choisir la sortie audio") : current.Name);
        host.Children.Add(headButton);
        if (!open || devices.Count < 2) return;

        var list = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        foreach (var d in devices)
        {
            var line = new DockPanel();
            line.Children.Add(ShellUi.Docked(new TextBlock { Text = d.IsDefault ? "" : "", FontFamily = Icons, FontSize = 12, Width = 26, Foreground = Ink.Full, VerticalAlignment = VerticalAlignment.Center }, Dock.Left));
            line.Children.Add(new TextBlock { Text = d.Name, FontSize = 13, Foreground = d.IsDefault ? Ink.Full : Dim, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            var id = d.Id;
            var b = Row(line, () => { if (CoreAudio.SetDefault(id)) { setOpen(false); Refresh(); } }, d.Name, selected: d.IsDefault);
            list.Children.Add(b);
        }
        host.Children.Add(list);
    }

    // ------------------------------------------------------------ micro

    private FrameworkElement MicRow()
    {
        _micGlyph = new TextBlock { FontFamily = Icons, FontSize = 17, Foreground = Ink.Full, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var mute = RoundButton(_micGlyph, "Couper / remettre le micro", () =>
        {
            if (CoreAudio.Read(CoreAudio.Input) is var (_, m, _)) CoreAudio.SetMute(CoreAudio.Input, !m);
            RefreshMic();
        });
        _micPct = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Ink.Full, Width = 52, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        _mic = new VolumeSlider { Margin = new Thickness(12, 0, 4, 0) };
        _mic.Changed += v => { CoreAudio.SetVolume(CoreAudio.Input, v); RefreshMic(); };
        var line = new DockPanel();
        line.Children.Add(ShellUi.Docked(mute, Dock.Left));
        line.Children.Add(ShellUi.Docked(_micPct, Dock.Right));
        line.Children.Add(_mic);
        return line;
    }

    private void RefreshMic()
    {
        if (_mic == null || CoreAudio.Read(CoreAudio.Input) is not var (v, m, _)) return;
        if (!_mic.Dragging) _mic.Show(v, m);
        _micPct!.Text = m ? "Muet" : $"{Math.Round(v * 100)} %";
        _micGlyph!.Text = m ? "" : "";
    }

    // ------------------------------------------------------------ mélangeur

    private void RefreshApps()
    {
        var apps = CoreAudio.Apps();
        string key = string.Join("|", apps.Select(a => a.Key));
        if (key != _appsKey)
        {
            _appsKey = key;
            _rows.Clear();
            _mixer.Children.Clear();
            if (apps.Count == 0)
                _mixer.Children.Add(new TextBlock { Text = T("Aucune appli ne joue de son pour l'instant."), FontSize = 13, Foreground = Dim, Margin = new Thickness(2, 2, 0, 6) });
            foreach (var a in apps) _mixer.Children.Add(AppRow(a));
        }
        else
        {
            // Mêmes applis : on garde les lignes et on met juste à jour les volumes (et les sessions audio)
            for (int i = 0; i < _rows.Count && i < apps.Count; i++)
            {
                var (_, slider, pct, icon) = _rows[i];
                _rows[i] = (apps[i], slider, pct, icon);
                if (!slider.Dragging) ShowApp(apps[i], slider, pct, icon);
            }
        }
    }

    private FrameworkElement AppRow(AudioApp app)
    {
        UIElement icon;
        var img = IconOf(app);
        if (img != null) icon = new Image { Source = img, Width = 26, Height = 26 };
        else icon = new TextBlock { Text = app.IsSystem ? "" : "", FontFamily = Icons, FontSize = 18, Foreground = Ink.Full, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var iconBox = new Grid { Width = 26, Height = 26, Children = { icon } };
        var mute = RoundButton(iconBox, T("Couper / remettre le son de {0}", app.Name), () => { });

        var name = new TextBlock { Text = app.Name, FontSize = 12, Foreground = Dim, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(12, 0, 0, 0) };
        var slider = new VolumeSlider { Margin = new Thickness(12, 0, 4, 0), Height = 22 };
        var pct = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Ink.Full, Width = 46, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        int index = _rows.Count;
        _rows.Add((app, slider, pct, iconBox));

        mute.Click += (_, _) => { var a = _rows[index].app; CoreAudio.SetAppMute(a, !a.Muted); ShowApp(a, slider, pct, iconBox); };
        slider.Changed += v => { var a = _rows[index].app; CoreAudio.SetAppVolume(a, v); ShowApp(a, slider, pct, iconBox, fromDrag: true); };

        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, slider } };
        var line = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        line.Children.Add(ShellUi.Docked(mute, Dock.Left));
        line.Children.Add(ShellUi.Docked(pct, Dock.Right));
        line.Children.Add(right);
        ShowApp(app, slider, pct, iconBox);
        return line;
    }

    private static void ShowApp(AudioApp a, VolumeSlider slider, TextBlock pct, UIElement icon, bool fromDrag = false)
    {
        if (!fromDrag) slider.Show(a.Volume, a.Muted);
        else slider.Show(a.Volume, false);
        pct.Text = a.Muted ? "Muet" : $"{Math.Round(a.Volume * 100)} %";
        icon.Opacity = a.Muted ? 0.4 : 1;
    }

    private static ImageSource? IconOf(AudioApp app)
    {
        if (app.ExePath == null) return null;
        if (IconCache.TryGetValue(app.ExePath, out var known)) return known;
        ImageSource? img = null;
        try { img = ShellIcons.FromFile(app.ExePath); } catch { }
        return IconCache[app.ExePath] = img;
    }

    // ------------------------------------------------------------ petits éléments

    private static TextBlock Title(string text) => new()
    {
        Text = text, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Dim, Margin = new Thickness(2, 0, 0, 8),
    };

    private static Border Separator() => new() { Height = 1, Background = Faint, Margin = new Thickness(-20, 12, -20, 12) };

    /// <summary>Une ligne cliquable sur toute la largeur, éclairée au survol.</summary>
    private static Button Row(UIElement content, Action onClick, string tip, bool selected = false)
    {
        var box = new Border { Width = PanelWidth, Height = 38, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 0, 12, 0), Child = content };
        if (selected) box.Background = Faint;
        var b = new Button { Style = (Style)Application.Current.Resources["Flat"], ToolTip = tip, Content = box, HorizontalContentAlignment = HorizontalAlignment.Stretch, Cursor = Cursors.Hand };
        b.MouseEnter += (_, _) => { if (!selected) box.Background = Hover; };
        b.MouseLeave += (_, _) => { if (!selected) box.Background = null; };
        b.Click += (_, _) => onClick();
        return b;
    }

    private static Button RoundButton(UIElement content, string tip, Action onClick)
    {
        var b = new Button
        {
            Style = (Style)Application.Current.Resources["Flat"], Width = 42, Height = 42, ToolTip = tip,
            Content = new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(21), Background = Faint, Child = content },
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    /// <summary>Curseur de volume : glisser, cliquer ou molette (même allure que celui du son).</summary>
    private sealed class VolumeSlider : Grid
    {
        private readonly Border _fill, _knob;
        private float _value;
        private bool _muted;
        public bool Dragging { get; private set; }
        public event Action<float>? Changed;

        public VolumeSlider()
        {
            Height = 30;
            Background = Brushes.Transparent;
            Cursor = Cursors.Hand;
            VerticalAlignment = VerticalAlignment.Center;
            Children.Add(new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Faint });
            _fill = new Border { Height = 6, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left };
            _fill.SetResourceReference(Border.BackgroundProperty, "Accent");
            _knob = new Border
            {
                Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 5, ShadowDepth = 1, Opacity = 0.4 },
            };
            Children.Add(_fill);
            Children.Add(_knob);
            SizeChanged += (_, _) => Draw();
            MouseLeftButtonDown += (_, e) => { Dragging = true; CaptureMouse(); From(e); e.Handled = true; };
            MouseMove += (_, e) => { if (Dragging) From(e); };
            MouseLeftButtonUp += (_, e) => { Dragging = false; ReleaseMouseCapture(); e.Handled = true; };
            MouseWheel += (_, e) => { Changed?.Invoke(Math.Clamp(_value + (e.Delta > 0 ? 0.02f : -0.02f), 0, 1)); e.Handled = true; };
        }

        public void Show(float value, bool muted) { (_value, _muted) = (value, muted); Draw(); }

        private void From(MouseEventArgs e)
        {
            double w = Math.Max(1, ActualWidth - 16);
            Changed?.Invoke((float)Math.Clamp((e.GetPosition(this).X - 8) / w, 0, 1));
        }

        private void Draw()
        {
            if (ActualWidth <= 0) return;
            double x = (_muted ? 0 : _value) * (ActualWidth - 16);
            _fill.Width = x + 8;
            _knob.Margin = new Thickness(x, 0, 0, 0);
            _fill.Opacity = _muted ? 0.35 : 1;
        }
    }
}
