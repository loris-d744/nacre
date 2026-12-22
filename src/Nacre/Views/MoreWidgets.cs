using System.Globalization;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Nacre.Services;

namespace Nacre.Views;

// =================================================================== Consommation IA

/// <summary>Les tokens consommés aujourd'hui et sur 7 jours, pour Claude Code, Codex, les API Anthropic / OpenAI ou OpenRouter.</summary>
public sealed class AiUsageWidget : Widget
{
    private readonly DispatcherTimer _timer = new();
    private UsageReport? _report;
    private bool _asking, _loading;

    public AiUsageWidget(WidgetConfig c) : base(c)
    {
        // Journaux locaux : relus toutes les minutes (seule la fin ajoutée est lue). Services en ligne : toutes les 10 minutes.
        _timer.Interval = TimeSpan.FromMinutes(IsLocal ? 1 : 10);
        _timer.Tick += (_, _) => _ = LoadAsync();
        _timer.Start();
        _ = LoadAsync();
    }

    private string? Source => Config.Data.GetValueOrDefault("source");
    private bool IsLocal => Source is "claude-code" or "codex";

    private async Task LoadAsync()
    {
        if (Source == null || _loading) { Invalidate(); return; }
        _loading = true;
        try { _report = await AiUsage.LoadAsync(Source, Config.Data.GetValueOrDefault("key")); }
        catch (Exception ex) { App.Log(ex); }
        _loading = false;
        Invalidate();
    }

    public override IEnumerable<MenuItem> MenuItems()
    {
        var m = new MenuItem { Header = T("Changer de source…"), Icon = BarWindow.GlyphText("\uE8AB", 14) };
        m.Click += (_, _) => { _asking = true; Invalidate(); };
        yield return m;
        var r = new MenuItem { Header = T("Actualiser"), Icon = BarWindow.GlyphText("\uE72C", 14) };
        r.Click += (_, _) => _ = LoadAsync();
        yield return r;
    }

    public override FrameworkElement Build()
    {
        if (Source == null || _asking) return AskSource();
        var name = Text(AiUsage.NameOf(Source), 14, FontWeights.SemiBold, Dim);
        if (_report == null) return new StackPanel { Children = { name, (UIElement)Placeholder("", "Lecture…") } };
        if (_report.Error != null) return new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, new TextBlock { Text = _report.Error, FontSize = 13, Foreground = Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) } } };

        if (!_report.TokensKnown) return CostOnly(name);

        var today = _report.Day(DateTime.Today);
        var big = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        big.Children.Add(name);
        big.Children.Add(Text(AiUsage.Short(today.Total), Size == "s" ? 40 : 46, FontWeights.Light));
        big.Children.Add(Text("tokens aujourd'hui", 13, brush: Dim));
        if (Size == "s")
        {
            big.Children.Add(Text(T("7 j : {0}", AiUsage.Short(_report.Range(7).Total)), 13, brush: Dim));
            return big;
        }
        if (_report.CostToday is double ct) big.Children.Add(Text(T("{0:0.00} $ aujourd'hui", ct), 13, brush: Dim));

        // Plus le widget est large, plus on remonte dans le temps
        int span = Size == "m" ? Fit(Room.Width - 158, 27, 5, 30) : Fit(Room.Width - 8, 29, 5, 30);
        var chart = Bars(span, Size == "m" ? Math.Clamp(Room.Height * 0.62, 70, 400) : Math.Clamp(Room.Height * 0.34, 80, 400));
        if (Size == "m")
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(big);
            Grid.SetColumn(chart, 1);
            row.Children.Add(chart);
            return row;
        }
        // Grand : détail du jour, 30 jours, modèles les plus utilisés
        var month = _report.Range(30);
        var details = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        details.Children.Add(Line(T("Entrée / sortie aujourd'hui"), $"{AiUsage.Short(today.Input)} / {AiUsage.Short(today.Output)}"));
        details.Children.Add(Line(T("Cache aujourd'hui (lu / écrit)"), $"{AiUsage.Short(today.CacheRead)} / {AiUsage.Short(today.CacheWrite)}"));
        details.Children.Add(Line(T("30 derniers jours"), AiUsage.Short(month.Total) + (_report.CostMonth is double cm ? " · " + T("{0:0.00} $ ce mois", cm) : "")));
        foreach (var (model, n) in _report.Models.OrderByDescending(kv => kv.Value).Take(Fit(Room.Height - 300, 22, 0, 8)))
            details.Children.Add(Line(model, AiUsage.Short(n)));
        return new StackPanel { Children = { big, new Border { Height = 10 }, chart, details } };
    }

    private static FrameworkElement Line(string label, string value)
    {
        var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        g.Children.Add(Text(label, 13, brush: Dim));
        var v = Text(value, 13, FontWeights.SemiBold);
        v.HorizontalAlignment = HorizontalAlignment.Right;
        g.Children.Add(v);
        return g;
    }

    /// <summary>Une barre par jour, aujourd'hui à droite dans la couleur du thème.</summary>
    private FrameworkElement Bars(int days, double height)
    {
        var values = Enumerable.Range(0, days).Select(i => _report!.Day(DateTime.Today.AddDays(i - days + 1)).Total).ToList();
        double max = Math.Max(1, values.Max());
        var grid = new Grid { Height = height, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        var fr = L.Culture;
        for (int i = 0; i < days; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var day = DateTime.Today.AddDays(i - days + 1);
            double h = Math.Max(3, (height - 20) * values[i] / max);
            var col = new DockPanel { Margin = new Thickness(3, 0, 3, 0), ToolTip = day.ToString("dddd d MMMM", L.Culture) + " : " + T("{0} tokens", AiUsage.Short(values[i])) };
            var label = Text(day.ToString("ddd", fr)[..1].ToUpper(), 11, brush: Dim);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            DockPanel.SetDock(label, Dock.Bottom);
            col.Children.Add(label);
            col.Children.Add(new Border
            {
                Height = h, VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 0, 4),
                Background = i == days - 1 ? Accent : new SolidColorBrush(Color.FromArgb(0x55, 255, 255, 255)),
            });
            Grid.SetColumn(col, i);
            grid.Children.Add(col);
        }
        return grid;
    }

    private FrameworkElement CostOnly(TextBlock name)
    {
        var p = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name } };
        p.Children.Add(Text($"{_report!.CostToday ?? 0:0.00} $", Size == "s" ? 40 : 46, FontWeights.Light));
        p.Children.Add(Text("dépensés aujourd'hui", 13, brush: Dim));
        if (_report.CostMonth is double m) p.Children.Add(Text(T("Ce mois : {0:0.00} $", m) + (_report.Limit is double l ? $" / {l:0} $" : ""), 13, brush: Dim));
        return p;
    }

    public override bool WantsFullView => _asking;

    /// <summary>Les tokens du jour (ou la dépense du jour si le service ne donne que le coût).</summary>
    public override FrameworkElement? BuildBar(double height)
    {
        double f = BarFont(height);
        var row = new MiniRow { Center = true };
        row.Add(Glyph(KindGlyph("ai"), f, Dim), drop: 1);
        if (Source == null || _asking) { row.Add(Text(T("Source ?"), f, brush: Dim), shrink: true); return row; }
        if (_report == null) { row.Add(Text("…", f, brush: Dim), shrink: true); return row; }
        if (_report.Error != null) { row.Add(Text("!", f, brush: Dim), shrink: true); row.ToolTip = _report.Error; return row; }
        if (!_report.TokensKnown)
        {
            row.Add(Text($"{_report.CostToday ?? 0:0.00} $", f, FontWeights.SemiBold), shrink: true);
            row.ToolTip = AiUsage.NameOf(Source) + " · " + T("dépensés aujourd'hui");
            return row;
        }
        var today = _report.Day(DateTime.Today);
        row.Add(Text(AiUsage.Short(today.Total), f, FontWeights.SemiBold), shrink: true);
        row.ToolTip = AiUsage.NameOf(Source) + " · " + T("{0} tokens", AiUsage.Short(today.Total)) + " " + T("aujourd'hui");
        return row;
    }

    private FrameworkElement AskSource()
    {
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(Text("Suivre la consommation de :", 14, FontWeights.SemiBold));
        var chip = (Style)Application.Current.Resources["Chip"];
        var choices = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        var keyBox = new PasswordBox
        {
            FontSize = 14, Background = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)), Foreground = Brushes.White, CaretBrush = Brushes.White,
            BorderThickness = new Thickness(0), Padding = new Thickness(8, 5, 8, 5),
        };
        var hint = new TextBlock { FontSize = 11.5, Foreground = Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        var keyRow = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 0), Children = { new Border { CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Color.FromArgb(0x38, 0, 0, 0)), Child = keyBox }, hint } };
        string picked = Source ?? "claude-code";
        foreach (var (id, label, needsKey, keyHint) in AiUsage.Sources)
        {
            var rb = new RadioButton { Style = chip, GroupName = "ai" + Config.Id, Content = label, IsChecked = id == picked, FontSize = 12 };
            rb.Checked += (_, _) => { picked = id; keyRow.Visibility = needsKey ? Visibility.Visible : Visibility.Collapsed; hint.Text = keyHint + "\nLa clé reste sur ce PC (settings.json)."; };
            if (id == picked) { keyRow.Visibility = needsKey ? Visibility.Visible : Visibility.Collapsed; hint.Text = keyHint + "\nLa clé reste sur ce PC (settings.json)."; }
            choices.Children.Add(rb);
        }
        var ok = new Button { Style = (Style)Application.Current.Resources["GlassButton"], Content = T("OK"), Padding = new Thickness(16, 5, 16, 5), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        ok.Click += (_, _) =>
        {
            bool needsKey = AiUsage.Sources.First(s => s.id == picked).needsKey;
            if (needsKey && keyBox.Password.Trim().Length == 0 && !(Source == picked && Config.Data.ContainsKey("key"))) { keyBox.Focus(); return; }
            if (needsKey && keyBox.Password.Trim().Length > 0) Config.Data["key"] = keyBox.Password.Trim();
            if (!needsKey) Config.Data.Remove("key");
            Config.Data["source"] = picked;
            SaveSettings();
            _asking = false;
            _report = null;
            _timer.Interval = TimeSpan.FromMinutes(IsLocal ? 1 : 10);
            _ = LoadAsync();
        };
        panel.Children.Add(choices);
        panel.Children.Add(keyRow);
        panel.Children.Add(ok);
        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = panel };
    }

    public override void Dispose() => _timer.Stop();
}

// =================================================================== Minuteur

/// <summary>Minuteur (et Pomodoro) : un anneau qui se vide, une notification et un son à la fin.</summary>
public sealed class TimerWidget : Widget
{
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private TimeSpan _total = TimeSpan.FromMinutes(25), _left = TimeSpan.FromMinutes(25);
    private DateTime _endsAt;
    private bool _running;

    public TimerWidget(WidgetConfig c) : base(c)
    {
        if (int.TryParse(Config.Data.GetValueOrDefault("minutes"), out int m) && m > 0) _total = _left = TimeSpan.FromMinutes(m);
        _tick.Tick += (_, _) => Tick();
    }

    private void Tick()
    {
        _left = _endsAt - DateTime.Now;
        if (_left <= TimeSpan.Zero)
        {
            _left = TimeSpan.Zero;
            _running = false;
            _tick.Stop();
            SystemSounds.Asterisk.Play();
            Notifications.Post(T("Minuteur terminé"), _total.TotalMinutes >= 2 ? T("{0} minutes écoulées.", (int)_total.TotalMinutes) : T("{0} minute écoulée.", (int)_total.TotalMinutes), "", T("Minuteur"));
            _left = _total;
        }
        Invalidate();
    }

    private void Start() { _endsAt = DateTime.Now + _left; _running = true; _tick.Start(); Invalidate(); }
    private void Pause() { _left = _endsAt - DateTime.Now; _running = false; _tick.Stop(); Invalidate(); }
    private void Reset() { _running = false; _tick.Stop(); _left = _total; Invalidate(); }
    private void SetMinutes(int m) { _total = _left = TimeSpan.FromMinutes(m); Config.Data["minutes"] = m.ToString(); SaveSettings(); Reset(); }

    public override FrameworkElement Build()
    {
        // Le cadran prend la place disponible
        double size = Size switch
        {
            "s" => Math.Clamp(Math.Min(Room.Width, Room.Height) * 0.82, 90, 700),
            "t" => Math.Clamp(Math.Min(Room.Width, Room.Height - 150), 90, 700),
            _ => Math.Clamp(Math.Min(Room.Height * 0.95, Room.Width * 0.45), 90, 700),
        };
        var ring = Ring(size, _total.TotalSeconds > 0 ? _left.TotalSeconds / _total.TotalSeconds : 0);
        var time = Text(_left.TotalHours >= 1 ? _left.ToString(@"h\:mm\:ss") : _left.ToString(@"mm\:ss"), Math.Round(size * 0.21), FontWeights.Light);
        time.HorizontalAlignment = HorizontalAlignment.Center;
        time.VerticalAlignment = VerticalAlignment.Center;
        var face = new Grid { Width = size, Height = size, Children = { ring, time } };
        var main = RoundButton(_running ? "" : "", 40, () => { if (_running) Pause(); else Start(); }, _running ? "Pause" : "Démarrer");
        if (Size == "s")
        {
            face.Cursor = Cursors.Hand;
            face.MouseLeftButtonUp += (_, _) => { if (_running) Pause(); else Start(); };
            return new Grid { Children = { face } };
        }
        var presets = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var m in new[] { 5, 15, 25, 45 })
        {
            var b = new Button
            {
                Style = (Style)Application.Current.Resources["Flat"], Margin = new Thickness(0, 0, 6, 6),
                Content = new Border
                {
                    CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 4, 10, 4),
                    Background = Math.Abs(_total.TotalMinutes - m) < 0.1 ? (Brush)Application.Current.Resources["AccentSoft"] : new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)),
                    Child = Text(T("{0} min", m), 13),
                },
            };
            b.Click += (_, _) => SetMinutes(m);
            presets.Children.Add(b);
        }
        var side = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0) };
        side.Children.Add(Text(_running ? "En cours" : "Minuteur", 15, FontWeights.SemiBold));
        side.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), Children = { main, new Border { Width = 8 }, RoundButton("", 40, Reset, "Remettre à zéro") } });
        side.Children.Add(presets);
        if (Size == "t")
        {
            // En hauteur : le cadran en haut, les commandes dessous
            face.HorizontalAlignment = HorizontalAlignment.Center;
            side.Margin = new Thickness(0, 12, 0, 0);
            side.HorizontalAlignment = HorizontalAlignment.Center;
            return new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { face, side } };
        }
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(face);
        Grid.SetColumn(side, 1);
        row.Children.Add(side);
        return row;
    }

    /// <summary>Anneau de progression (fond discret, arc dans la couleur du thème).</summary>
    private static FrameworkElement Ring(double size, double fraction)
    {
        double th = 7, r = (size - th) / 2, c = size / 2;
        var bg = new Ellipse { Width = size, Height = size, Stroke = new SolidColorBrush(Color.FromArgb(0x2E, 255, 255, 255)), StrokeThickness = th };
        var g = new Grid { Width = size, Height = size, Children = { bg } };
        fraction = Math.Clamp(fraction, 0, 1);
        if (fraction <= 0.0001) return g;
        if (fraction >= 0.9999) { g.Children.Add(new Ellipse { Width = size, Height = size, Stroke = Accent, StrokeThickness = th }); return g; }
        double a = fraction * 2 * Math.PI;
        var end = new Point(c + r * Math.Sin(a), c - r * Math.Cos(a));
        var fig = new PathFigure { StartPoint = new Point(c, c - r) };
        fig.Segments.Add(new ArcSegment(end, new Size(r, r), 0, fraction > 0.5, SweepDirection.Clockwise, true));
        g.Children.Add(new System.Windows.Shapes.Path { Data = new PathGeometry { Figures = { fig } }, Stroke = Accent, StrokeThickness = th, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        return g;
    }

    /// <summary>Le temps restant ; un clic lance ou met en pause le minuteur.</summary>
    public override FrameworkElement? BuildBar(double height)
    {
        double f = BarFont(height);
        var row = new MiniRow { Center = true };
        row.Add(Glyph(_running ? "" : "", f, _running ? Accent : Dim), drop: 1);
        row.Add(Text(_left.TotalHours >= 1 ? _left.ToString(@"h\:mm\:ss") : _left.ToString(@"mm\:ss"), f + 1, FontWeights.SemiBold), shrink: true);
        var b = new Button
        {
            Style = (Style)Application.Current.Resources["Flat"], Focusable = false, Content = row,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
            ToolTip = _running ? T("Pause") : T("Démarrer"),
        };
        b.Click += (_, _) => { if (_running) Pause(); else Start(); };
        return b;
    }

    public override void Dispose() => _tick.Stop();
}

// =================================================================== Horloges du monde

public sealed class WorldClockWidget : Widget
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(20) };

    private static readonly (string city, string zone)[] Cities =
    {
        ("Paris", "Romance Standard Time"), ("Londres", "GMT Standard Time"), ("New York", "Eastern Standard Time"),
        ("Los Angeles", "Pacific Standard Time"), ("Montréal", "Eastern Standard Time"), ("Tokyo", "Tokyo Standard Time"),
        ("Séoul", "Korea Standard Time"), ("Shanghai", "China Standard Time"), ("Sydney", "AUS Eastern Standard Time"),
        ("Dubaï", "Arabian Standard Time"), ("Moscou", "Russian Standard Time"), ("São Paulo", "E. South America Standard Time"),
        ("Mumbai", "India Standard Time"), ("Berlin", "W. Europe Standard Time"), ("Bruxelles", "Romance Standard Time"),
        ("Genève", "W. Europe Standard Time"), ("Dakar", "Greenwich Standard Time"), ("Casablanca", "Morocco Standard Time"),
        ("Singapour", "Singapore Standard Time"), ("Mexico", "Central Standard Time (Mexico)"),
    };

    public WorldClockWidget(WidgetConfig c) : base(c)
    {
        _timer.Tick += (_, _) => Invalidate();
        _timer.Start();
    }

    private List<string> Chosen => (Config.Data.GetValueOrDefault("cities") ?? "New York|Tokyo|Londres").Split('|', StringSplitOptions.RemoveEmptyEntries).ToList();

    public override IEnumerable<MenuItem> MenuItems()
    {
        var menu = new MenuItem { Header = T("Villes"), Icon = BarWindow.GlyphText("\uE774", 14) };
        foreach (var (city, _) in Cities)
        {
            var item = new MenuItem { Header = city, IsCheckable = true, IsChecked = Chosen.Contains(city), StaysOpenOnClick = true };
            var name = city;
            item.Click += (_, _) =>
            {
                var list = Chosen;
                if (!list.Remove(name)) list.Add(name);
                Config.Data["cities"] = string.Join("|", list);
                SaveSettings();
                Invalidate();
            };
            menu.Items.Add(item);
        }
        yield return menu;
    }

    public override FrameworkElement Build()
    {
        int max = Size switch { "s" => Fit(Room.Height, 70, 1, 12), "m" => Fit(Room.Width, 110, 1, 12), _ => Fit(Room.Height, 58, 1, 20) };
        var list = Chosen.Take(max).ToList();
        if (list.Count == 0) return (FrameworkElement)Placeholder("", "Clic droit > Villes");
        var now = DateTime.UtcNow;
        var local = DateTime.Now;
        var panel = Size == "m" ? (Panel)new UniformGrid1(list.Count) : new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var city in list)
        {
            var zone = Cities.FirstOrDefault(x => x.city == city).zone;
            TimeZoneInfo tz;
            try { tz = TimeZoneInfo.FindSystemTimeZoneById(zone); } catch { continue; }
            var t = TimeZoneInfo.ConvertTimeFromUtc(now, tz);
            var diff = (t - local).TotalHours;
            string offset = Math.Abs(diff) < 0.1 ? "Ici" : (diff > 0 ? "+" : "−") + Math.Abs(Math.Round(diff, 1)).ToString(L.Culture) + " h";
            string day = t.Date == local.Date ? "" : t.Date > local.Date ? " · " + T("demain") : " · " + T("hier");
            bool night = t.Hour < 7 || t.Hour >= 20;
            if (Size == "m")
            {
                var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var g = Glyph(night ? "" : "", 18, Dim);
                col.Children.Add(g);
                var tt = Text(t.ToString("HH:mm"), 30, FontWeights.Light); tt.HorizontalAlignment = HorizontalAlignment.Center; col.Children.Add(tt);
                var cn = Text(city, 13, FontWeights.SemiBold); cn.HorizontalAlignment = HorizontalAlignment.Center; col.Children.Add(cn);
                var of = Text(offset + day, 11.5, brush: Dim); of.HorizontalAlignment = HorizontalAlignment.Center; col.Children.Add(of);
                panel.Children.Add(col);
            }
            else
            {
                var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
                row.Children.Add(new StackPanel { Children = { Text(city, 15, FontWeights.SemiBold), Text(offset + day, 12, brush: Dim) } });
                var tt = Text(t.ToString("HH:mm"), Size == "s" ? 24 : 28, FontWeights.Light);
                tt.HorizontalAlignment = HorizontalAlignment.Right;
                tt.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(tt);
                panel.Children.Add(row);
            }
        }
        return panel;
    }

    /// <summary>La première ville choisie et son heure.</summary>
    public override FrameworkElement? BuildBar(double height)
    {
        double f = BarFont(height);
        var row = new MiniRow();
        var city = Chosen.FirstOrDefault();
        var zone = city == null ? null : Cities.FirstOrDefault(x => x.city == city).zone;
        TimeZoneInfo? tz = null;
        try { if (zone != null) tz = TimeZoneInfo.FindSystemTimeZoneById(zone); } catch { }
        if (city == null || tz == null)
        {
            row.Add(Glyph(KindGlyph("worldclock"), f, Dim));
            row.Add(Text(T("Villes ?"), f, brush: Dim), shrink: true);
            return row;
        }
        var t = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz);
        row.Add(Text(city, f, brush: Dim), shrink: true, trimFirst: true);
        row.Add(Text(t.ToString("HH:mm"), f, FontWeights.SemiBold));
        row.ToolTip = city + " · " + t.ToString("dddd HH:mm", L.Culture);
        return row;
    }

    private sealed class UniformGrid1 : System.Windows.Controls.Primitives.UniformGrid
    {
        public UniformGrid1(int n) { Rows = 1; Columns = Math.Max(1, n); }
    }

    public override void Dispose() => _timer.Stop();
}

// =================================================================== Compte à rebours

public sealed class CountdownWidget : Widget
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(1) };

    public CountdownWidget(WidgetConfig c) : base(c)
    {
        _timer.Tick += (_, _) => Invalidate();
        _timer.Start();
    }

    private DateTime? Date => DateTime.TryParse(Config.Data.GetValueOrDefault("date"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    private string Title => Config.Data.GetValueOrDefault("title") ?? "Événement";

    public override IEnumerable<MenuItem> MenuItems()
    {
        var m = new MenuItem { Header = T("Changer l'événement…"), Icon = BarWindow.GlyphText("\uE787", 14) };
        m.Click += (_, _) => Ask();
        yield return m;
    }

    private void Ask()
    {
        var title = InputWindow.Ask(null, "Compte à rebours", "Nom de l'événement (par ex. Vacances) :", Title);
        if (title == null) return;
        var date = InputWindow.Ask(null, "Compte à rebours", "Date (jj/mm/aaaa) :", Date?.ToString("dd/MM/yyyy") ?? DateTime.Today.AddDays(30).ToString("dd/MM/yyyy"));
        if (date == null) return;
        if (!DateTime.TryParse(date, L.Culture, DateTimeStyles.None, out var d)) { MessageBox.Show(T("Cette date n'est pas reconnue. Exemple : 24/12/2026"), "Nacre"); return; }
        Config.Data["title"] = title.Trim().Length > 0 ? title.Trim() : "Événement";
        Config.Data["date"] = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        SaveSettings();
        Invalidate();
    }

    public override FrameworkElement Build()
    {
        if (Date is not DateTime d)
        {
            var b = new Button { Style = (Style)Application.Current.Resources["GlassButton"], Content = T("Choisir un événement…"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            b.Click += (_, _) => Ask();
            return new Grid { Children = { b } };
        }
        int days = (int)(d.Date - DateTime.Today).TotalDays;
        var p = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        p.Children.Add(Text(Title, 15, FontWeights.SemiBold, Accent));
        p.Children.Add(Text(days switch { 0 => T("Aujourd'hui !"), < 0 => T("il y a {0} j", -days), _ => T("J-{0}", days) }, Size == "s" ? 46 : 56, FontWeights.Light));
        p.Children.Add(Text(d.ToString("dddd d MMMM yyyy", L.Culture), 13, brush: Dim));
        if (Size != "s" && days > 0)
        {
            var hours = d.Date - DateTime.Now;
            p.Children.Add(Text(T("{0} heures", (int)hours.TotalHours) + " · " + (days >= 14 ? T("{0} semaines", (int)(days / 7)) : T("{0} semaine", (int)(days / 7))), 13, brush: Dim));
        }
        return p;
    }

    /// <summary>« J-12 » et le nom de l'événement.</summary>
    public override FrameworkElement? BuildBar(double height)
    {
        double f = BarFont(height);
        var row = new MiniRow { Center = true };
        if (Date is not DateTime d)
        {
            row.Add(Glyph(KindGlyph("countdown"), f, Dim));
            row.Add(Text(T("Événement ?"), f, brush: Dim), shrink: true);
            return row;
        }
        int days = (int)(d.Date - DateTime.Today).TotalDays;
        row.Add(Text(days switch { 0 => T("Aujourd'hui !"), < 0 => T("il y a {0} j", -days), _ => T("J-{0}", days) }, f, FontWeights.SemiBold));
        row.Add(Text(Title, f, brush: Dim), drop: 1, shrink: true, trimFirst: true);
        row.ToolTip = Title + " · " + d.ToString("dddd d MMMM yyyy", L.Culture);
        return row;
    }

    public override void Dispose() => _timer.Stop();
}

// =================================================================== Presse-papiers

/// <summary>
/// Les derniers textes copiés, à recopier d'un clic. Gardés en mémoire seulement (rien n'est enregistré sur le disque).
/// Windows prévient Nacre à chaque copie : aucune surveillance en boucle.
/// </summary>
public sealed class ClipboardWidget : Widget
{
    private static readonly List<string> History = new();
    private static HwndSource? _listener;
    private static event Action? Copied;
    private static bool _selfCopy;

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    private const int WM_CLIPBOARDUPDATE = 0x031D;

    public ClipboardWidget(WidgetConfig c) : base(c)
    {
        if (_listener == null)
        {
            _listener = new HwndSource(new HwndSourceParameters("NacreClipboard") { Width = 0, Height = 0, WindowStyle = 0, ParentWindow = new IntPtr(-3) /* HWND_MESSAGE */ });
            _listener.AddHook(Hook);
            AddClipboardFormatListener(_listener.Handle);
        }
        Copied += Invalidate;
    }

    private static IntPtr Hook(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg != WM_CLIPBOARDUPDATE) return IntPtr.Zero;
        if (_selfCopy) { _selfCopy = false; return IntPtr.Zero; }
        try
        {
            if (!Clipboard.ContainsText()) return IntPtr.Zero;
            var text = Clipboard.GetText();
            if (string.IsNullOrWhiteSpace(text) || text.Length > 20000) return IntPtr.Zero;
            History.Remove(text);
            History.Insert(0, text);
            if (History.Count > 20) History.RemoveAt(History.Count - 1);
            Copied?.Invoke();
        }
        catch { /* presse-papiers occupé par une autre appli */ }
        return IntPtr.Zero;
    }

    public override IEnumerable<MenuItem> MenuItems()
    {
        var m = new MenuItem { Header = T("Effacer l'historique"), Icon = BarWindow.GlyphText("\uE74D", 14) };
        m.Click += (_, _) => { History.Clear(); Copied?.Invoke(); };
        yield return m;
    }

    public override FrameworkElement Build()
    {
        int max = Fit(Room.Height - 22, 36, 1, 30); // autant de lignes que la hauteur le permet
        var p = new StackPanel();
        p.Children.Add(Text("Presse-papiers", 14, FontWeights.SemiBold, Dim));
        if (History.Count == 0)
        {
            p.Children.Add(new TextBlock { Text = T("Copie du texte (Ctrl + C) : il apparaît ici."), FontSize = 13, Foreground = Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });
            return p;
        }
        foreach (var t in History.Take(max))
        {
            var one = t.Replace("\r", "").Replace('\n', ' ').Trim();
            var b = new Button
            {
                Style = (Style)Application.Current.Resources["Flat"], HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 4, 0, 0), ToolTip = T("Cliquer pour recopier"),
                Content = new Border
                {
                    CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 6, 10, 6), Background = new SolidColorBrush(Color.FromArgb(0x1F, 255, 255, 255)),
                    Child = new TextBlock { Text = one, FontSize = 13, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis },
                },
            };
            var text = t;
            b.Click += (_, _) => { try { _selfCopy = true; Clipboard.SetText(text); } catch { _selfCopy = false; } };
            p.Children.Add(b);
        }
        return p;
    }

    public override void Dispose() => Copied -= Invalidate;
}
