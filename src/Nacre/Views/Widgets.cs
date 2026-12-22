using System.Globalization;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Nacre.Models;
using Nacre.Services;
using Windows.Media.Control;

namespace Nacre.Views;

/// <summary>Un type de widget proposé dans la galerie.</summary>
public sealed record WidgetKind(string Type, string Title, string Glyph, string Description, string DefaultSize, string[] Sizes, Func<WidgetConfig, Widget> Create);

/// <summary>Base des widgets du bureau. Le contenu est reconstruit quand la taille change.</summary>
public abstract class Widget
{
    public static readonly WidgetKind[] Kinds =
    {
        new("music", "Musique", "", "Le morceau en cours (Apple Music, Spotify…) et les commandes.", "m", new[] { "s", "m", "t", "l" }, c => new MusicWidget(c)),
        new("weather", "Météo", "", "Le temps qu'il fait et les prochains jours dans ta ville.", "m", new[] { "s", "m", "t", "l" }, c => new WeatherWidget(c)),
        new("calendar", "Calendrier", "", "La date du jour et le mois en cours.", "s", new[] { "s", "m", "t", "l" }, c => new CalendarWidget(c)),
        new("system", "Système", "", "Processeur, mémoire et disque, en direct.", "m", new[] { "s", "m", "t", "l" }, c => new SystemWidget(c)),
        new("games", "Jeux récents", "", "Tes derniers jeux, à lancer d'un clic.", "m", new[] { "s", "m", "t", "l" }, c => new GamesWidget(c)),
        new("sound", "Son", "\uE995", "Le volume et la sourdine, comme le volet du son de Windows.", "m", new[] { "s", "m" }, c => new SoundWidget(c)),
        new("network", "Réseau", "", "Ta connexion Wi-Fi ou câble et le débit en direct.", "m", new[] { "s", "m" }, c => new NetworkWidget(c)),
        new("tray", "Icônes cachées", "", "Les icônes de Steam, Discord, iCUE… avec leurs menus.", "m", new[] { "s", "m", "l" }, c => new TrayWidget(c)),
        new("note", "Note", "", "Un pense-bête qui reste sur le bureau.", "s", new[] { "s", "m", "t", "l" }, c => new NoteWidget(c)),
        new("ai", "Consommation IA", "", "Tes tokens du jour et de la semaine : Claude Code, Codex, API Anthropic, OpenAI, OpenRouter.", "m", new[] { "s", "m", "t", "l" }, c => new AiUsageWidget(c)),
        new("timer", "Minuteur", "", "Minuteur et Pomodoro, avec une notification à la fin.", "m", new[] { "s", "m", "t" }, c => new TimerWidget(c)),
        new("worldclock", "Horloges du monde", "", "L'heure qu'il est à New York, Tokyo, Londres… (clic droit pour choisir).", "m", new[] { "s", "m", "t", "l" }, c => new WorldClockWidget(c)),
        new("countdown", "Compte à rebours", "", "Les jours qui restent avant un événement.", "s", new[] { "s", "m" }, c => new CountdownWidget(c)),
        new("clipboard", "Presse-papiers", "", "Tes derniers textes copiés, à recopier d'un clic (gardés en mémoire seulement).", "m", new[] { "s", "m", "t", "l" }, c => new ClipboardWidget(c)),
    };

    public static WidgetKind? KindOf(string type) => Kinds.FirstOrDefault(k => k.Type == type);

    /// <summary>Taille de référence (pixels indépendants de l'échelle) de chaque mise en page.</summary>
    public static Size SizeOf(string size) => size switch
    {
        "s" => new Size(184, 184),
        "l" => new Size(388, 388),
        "t" => new Size(184, 388),
        _ => new Size(388, 184),
    };

    /// <summary>
    /// La mise en page qui va le mieux à une taille libre : la plus proche en proportions et en surface,
    /// sans jamais devoir rétrécir le texte (le contenu est ensuite agrandi ou réduit pour remplir le widget).
    /// </summary>
    public static string LayoutFor(WidgetKind kind, double w, double h)
    {
        string best = kind.DefaultSize;
        double bestScore = double.MaxValue;
        foreach (var c in kind.Sizes)
        {
            var r = SizeOf(c);
            double k = Math.Min(w / r.Width, h / r.Height);
            double score = Math.Abs(Math.Log(w / h / (r.Width / r.Height)))
                         + 0.55 * Math.Abs(Math.Log(Math.Sqrt(w * h / (r.Width * r.Height))))
                         + (k < 0.85 ? (0.85 - k) * 3 : 0);
            if (score < bestScore) { bestScore = score; best = c; }
        }
        return best;
    }

    /// <summary>Place réelle pour le contenu (sans les marges), en unités de mise en page.</summary>
    public Size Room { get; internal set; } = new(148, 148);

    /// <summary>Combien d'éléments de taille « item » tiennent dans « space ».</summary>
    protected static int Fit(double space, double item, int min, int max) => Math.Clamp((int)Math.Floor(space / Math.Max(1, item)), min, max);
    public WidgetConfig Config { get; }
    protected Widget(WidgetConfig config) => Config = config;

    protected string Size => Config.Size;

    /// <summary>Construit le contenu pour la taille actuelle.</summary>
    public abstract FrameworkElement Build();

    /// <summary>Entrées propres à ce widget dans son menu clic droit.</summary>
    public virtual IEnumerable<MenuItem> MenuItems() => Enumerable.Empty<MenuItem>();

    // ------------------------------------------------------------ mini-widget de la barre

    /// <summary>
    /// Les types de widgets qui ont un mini-widget pour la barre (ceux dont <see cref="BuildBar"/> ne renvoie pas null) :
    /// la palette du mode disposition ne propose qu'eux. À tenir à jour avec les BuildBar (vérifié par <c>--tests</c>).
    /// </summary>
    public static readonly IReadOnlySet<string> BarKinds = new HashSet<string>
    {
        "music", "weather", "system", "timer", "note", "countdown", "worldclock", "ai",
    };

    /// <summary>
    /// Le mini-widget posé sur la barre : une seule ligne de la hauteur donnée, qui tient dans la largeur qu'on lui laisse
    /// (texte coupé avec « … », éléments secondaires cachés). null : ce widget n'a pas de version pour la barre.
    /// Reconstruit à chaque <see cref="ContentChanged"/> à partir des données déjà chargées par le widget.
    /// </summary>
    public virtual FrameworkElement? BuildBar(double height) => null;

    /// <summary>Le widget attend une réponse (ville, source…) : la barre ouvre son volet pour la montrer.</summary>
    public virtual bool WantsFullView => false;

    /// <summary>Taille du texte d'un mini-widget, selon la hauteur de la barre.</summary>
    protected static double BarFont(double height) => Math.Clamp(Math.Round(height * 0.38), 11, 18);

    /// <summary>L'icône du type de widget (celle de la galerie).</summary>
    protected static string KindGlyph(string type) => KindOf(type)?.Glyph ?? "";

    /// <summary>Un petit bouton rond de mini-widget (lecture, suivant…).</summary>
    protected static Button MiniButton(string glyph, double height, Action onClick, string tip)
    {
        double s = Math.Round(Math.Clamp(height * 0.8, 22, 40));
        var face = new Border { Width = s, Height = s, CornerRadius = new CornerRadius(s / 2), Background = Brushes.Transparent, Child = Glyph(glyph, Math.Round(s * 0.45)) };
        var b = new Button { Style = (Style)Application.Current.Resources["Flat"], Width = s, Height = s, ToolTip = tip, Focusable = false, Content = face };
        var lit = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255));
        b.MouseEnter += (_, _) => face.Background = lit;
        b.MouseLeave += (_, _) => face.Background = Brushes.Transparent;
        b.Click += (_, _) => onClick();
        return b;
    }

    /// <summary>Demande à l'hôte de reconstruire le contenu.</summary>
    public event Action? ContentChanged;
    protected void Invalidate() => Application.Current.Dispatcher.BeginInvoke(() => ContentChanged?.Invoke());

    public virtual void Dispose() { }

    protected static void SaveSettings() => App.Current.Settings.Save();

    // ------------------------------------------------------------ petits outils de mise en page

    protected static readonly Brush Dim = new SolidColorBrush(Color.FromArgb(0xB3, 255, 255, 255));
    /// <summary>Couleur du thème actuelle (onglet « Personnaliser »).</summary>
    protected static Brush Accent => (Brush)Application.Current.Resources["Accent"];
    protected static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    protected static TextBlock Text(string text, double size, FontWeight? weight = null, Brush? brush = null, double opacity = 1) => new()
    {
        Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, Foreground = brush ?? Brushes.White,
        Opacity = opacity, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    protected static TextBlock Glyph(string glyph, double size, Brush? brush = null) => new()
    {
        Text = glyph, FontFamily = Icons, FontSize = size, Foreground = brush ?? Brushes.White,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    protected static Button RoundButton(string glyph, double size, Action onClick, string tip)
    {
        var b = new Button
        {
            Style = (Style)Application.Current.Resources["Flat"], Width = size, Height = size, ToolTip = tip,
            Content = new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)),
                Child = Glyph(glyph, size * 0.4),
            },
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    protected static UIElement Placeholder(string glyph, string text) => new StackPanel
    {
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center,
        Children =
        {
            Glyph(glyph, 30, Dim),
            new TextBlock { Text = text, FontSize = 14, Foreground = Dim, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) },
        },
    };
}

// =================================================================== Musique

/// <summary>Morceau en cours, via les commandes multimédias de Windows (comme le volet du son).</summary>
public sealed class MusicWidget : Widget
{
    private string? _title => NowPlaying.Title;
    private string? _artist => NowPlaying.Artist;
    private ImageSource? _art => NowPlaying.Art;
    private bool _playing => NowPlaying.Playing;

    public MusicWidget(WidgetConfig c) : base(c) => NowPlaying.Changed += Invalidate;

    private static void Toggle() => NowPlaying.Toggle();
    private static void Next() => NowPlaying.Next();
    private static void Prev() => NowPlaying.Previous();

    public override FrameworkElement Build()
    {
        if (string.IsNullOrEmpty(_title))
            return (FrameworkElement)Placeholder("", Size == "s" ? "Rien en lecture" : "Rien en lecture.\nLance ta musique (Apple Music, Spotify…).");

        // La pochette prend toute la place que lui laisse la mise en page
        double artSize = Size switch
        {
            "s" => Math.Min(Room.Width, Room.Height),
            "m" => Math.Min(Room.Height, Room.Width * 0.5),
            _ => Math.Clamp(Math.Min(Room.Width, Room.Height - 118), 80, 900),
        };
        var art = new Border
        {
            Width = artSize, Height = artSize, CornerRadius = new CornerRadius(16),
            Background = _art != null ? new ImageBrush(_art) { Stretch = Stretch.UniformToFill } : new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)),
            Child = _art == null ? Glyph("", 40, Dim) : null,
        };
        var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        controls.Children.Add(RoundButton("", 40, Prev, "Précédent"));
        controls.Children.Add(new Border { Width = 10 });
        controls.Children.Add(RoundButton(_playing ? "" : "", 48, Toggle, _playing ? "Pause" : "Lecture"));
        controls.Children.Add(new Border { Width = 10 });
        controls.Children.Add(RoundButton("", 40, Next, "Suivant"));

        if (Size == "s")
        {
            var g = new Grid();
            g.Children.Add(art);
            var play = RoundButton(_playing ? "" : "", 44, Toggle, _playing ? "Pause" : "Lecture");
            play.HorizontalAlignment = HorizontalAlignment.Right;
            play.VerticalAlignment = VerticalAlignment.Bottom;
            play.Margin = new Thickness(6);
            g.Children.Add(play);
            return g;
        }

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(Text(_title!, Size == "t" ? 17 : Size == "l" ? 20 : 18, FontWeights.SemiBold));
        info.Children.Add(Text(_artist ?? "", 15, brush: Dim));
        info.Children.Add(new Border { Height = 14 });
        controls.HorizontalAlignment = Size is "l" or "t" ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        info.Children.Add(controls);

        if (Size is "l" or "t")
        {
            art.HorizontalAlignment = HorizontalAlignment.Center;
            ((TextBlock)info.Children[0]).HorizontalAlignment = HorizontalAlignment.Center;
            ((TextBlock)info.Children[1]).HorizontalAlignment = HorizontalAlignment.Center;
            return new StackPanel { Children = { art, new Border { Height = 14 }, info } };
        }
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(art);
        info.Margin = new Thickness(18, 0, 0, 0);
        Grid.SetColumn(info, 1);
        row.Children.Add(info);
        return row;
    }

    /// <summary>Pochette, titre qui défile s'il est trop long, lecture / pause et suivant.</summary>
    public override FrameworkElement? BuildBar(double height)
    {
        double f = BarFont(height);
        var row = new MiniRow();
        if (string.IsNullOrEmpty(_title))
        {
            row.Add(Glyph(KindGlyph("music"), f + 1, Dim));
            row.Add(Text(T("Rien en lecture"), f, brush: Dim), shrink: true, trimFirst: true);
            return row;
        }
        double a = Math.Round(Math.Max(16, height - 8));
        row.Add(new Border
        {
            Width = a, Height = a, CornerRadius = new CornerRadius(5 * Glass.Roundness),
            Background = _art != null ? new ImageBrush(_art) { Stretch = Stretch.UniformToFill } : new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)),
            Child = _art == null ? Glyph("", Math.Round(a * 0.5), Dim) : null,
        }, drop: 2);
        row.Add(new Marquee(string.IsNullOrEmpty(_artist) ? _title! : _title + " — " + _artist, f), shrink: true, trimFirst: true);
        row.Add(MiniButton(_playing ? "" : "", height, Toggle, _playing ? T("Pause") : T("Lecture")));
        row.Add(MiniButton("", height, Next, T("Suivant")), drop: 1);
        return row;
    }

    public override void Dispose() => NowPlaying.Changed -= Invalidate;
}

// =================================================================== Météo

/// <summary>Météo (open-meteo.com, sans compte). Seul le nom de la ville choisie est envoyé.</summary>
public sealed class WeatherWidget : Widget
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(20) };
    private (double temp, int code, bool day)? _now;
    private List<(DateTime date, double max, double min, int code)> _days = new();
    private string? _error;
    private bool _asking;

    public WeatherWidget(WidgetConfig c) : base(c)
    {
        _timer.Tick += (_, _) => _ = LoadAsync();
        _timer.Start();
        _ = LoadAsync();
    }

    private string? City => Config.Data.GetValueOrDefault("city");

    private async Task LoadAsync()
    {
        if (City == null) { Invalidate(); return; }
        try
        {
            if (!Config.Data.ContainsKey("lat"))
            {
                var geo = await Http.GetStringAsync($"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(City)}&count=1&language=fr&format=json");
                using var gd = JsonDocument.Parse(geo);
                if (!gd.RootElement.TryGetProperty("results", out var res) || res.GetArrayLength() == 0)
                {
                    _error = T("Ville « {0} » introuvable.", City);
                    Invalidate();
                    return;
                }
                var r = res[0];
                Config.Data["lat"] = r.GetProperty("latitude").GetDouble().ToString(CultureInfo.InvariantCulture);
                Config.Data["lon"] = r.GetProperty("longitude").GetDouble().ToString(CultureInfo.InvariantCulture);
                Config.Data["city"] = r.GetProperty("name").GetString() ?? City;
                SaveSettings();
            }
            var url = "https://api.open-meteo.com/v1/forecast?latitude=" + Config.Data["lat"] + "&longitude=" + Config.Data["lon"] +
                      "&current=temperature_2m,weather_code,is_day&daily=temperature_2m_max,temperature_2m_min,weather_code&timezone=auto&forecast_days=7";
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
            var cur = doc.RootElement.GetProperty("current");
            _now = (cur.GetProperty("temperature_2m").GetDouble(), cur.GetProperty("weather_code").GetInt32(), cur.GetProperty("is_day").GetInt32() == 1);
            var daily = doc.RootElement.GetProperty("daily");
            var dates = daily.GetProperty("time").EnumerateArray().Select(t => DateTime.Parse(t.GetString()!, CultureInfo.InvariantCulture)).ToList();
            var max = daily.GetProperty("temperature_2m_max").EnumerateArray().Select(v => v.GetDouble()).ToList();
            var min = daily.GetProperty("temperature_2m_min").EnumerateArray().Select(v => v.GetDouble()).ToList();
            var codes = daily.GetProperty("weather_code").EnumerateArray().Select(v => v.GetInt32()).ToList();
            _days = dates.Select((d, i) => (d, max[i], min[i], codes[i])).ToList();
            _error = null;
        }
        catch { _error = "Météo indisponible (pas de connexion ?)"; }
        Invalidate();
    }

    /// <summary>Symbole et description d'un code météo WMO.</summary>
    private static (string symbol, string label) Describe(int code, bool day = true) => code switch
    {
        0 => (day ? "☀" : "☾", "Ciel dégagé"),
        1 or 2 => (day ? "⛅" : "☾", code == 1 ? "Peu nuageux" : "Éclaircies"),
        3 => ("☁", "Couvert"),
        45 or 48 => ("≋", "Brouillard"),
        >= 51 and <= 57 => ("☂", "Bruine"),
        >= 61 and <= 67 or >= 80 and <= 82 => ("☂", "Pluie"),
        >= 71 and <= 77 or 85 or 86 => ("❄", "Neige"),
        >= 95 => ("⚡", "Orage"),
        _ => ("☁", "Nuageux"),
    };

    private static TextBlock Symbol(string s, double size) => new()
    {
        Text = s, FontFamily = new FontFamily("Segoe UI Symbol"), FontSize = size, Foreground = Brushes.White,
        HorizontalAlignment = HorizontalAlignment.Center,
    };

    public override IEnumerable<MenuItem> MenuItems()
    {
        var m = new MenuItem { Header = T("Changer de ville…"), Icon = BarWindow.GlyphText("\uE707", 14) };
        m.Click += (_, _) => { _asking = true; Invalidate(); };
        yield return m;
    }

    public override FrameworkElement Build()
    {
        if (City == null || _asking) return AskCity();
        if (_now == null) return (FrameworkElement)Placeholder("", _error ?? "Chargement…");
        var (temp, code, day) = _now.Value;
        var (sym, label) = Describe(code, day);

        var current = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        current.Children.Add(Text(Config.Data["city"], 15, FontWeights.SemiBold, Dim));
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(Text($"{Math.Round(temp)}°", Size == "s" ? 52 : 58, FontWeights.Light));
        var s = Symbol(sym, 34);
        s.VerticalAlignment = VerticalAlignment.Center;
        s.Margin = new Thickness(12, 0, 0, 0);
        line.Children.Add(s);
        current.Children.Add(line);
        current.Children.Add(Text(label, 14, brush: Dim));
        if (_days.Count > 0) current.Children.Add(Text($"↑ {Math.Round(_days[0].max)}°   ↓ {Math.Round(_days[0].min)}°", 13, brush: Dim));
        if (Size == "s") return current;

        // Autant de jours que la place le permet
        int count = Size == "m" ? Fit(Room.Width - 160, 62, 1, 6) : Fit(Room.Height - 150, 27, 1, 6);
        bool narrow = Room.Width < 260;
        var days = _days.Skip(1).Take(count).ToList();
        var fr = L.Culture;
        if (Size == "m")
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            foreach (var _ in days) row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
            row.Children.Add(current);
            for (int i = 0; i < days.Count; i++)
            {
                var d = days[i];
                var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var name = Text(Cap(d.date.ToString("ddd", fr).TrimEnd('.')), 13, brush: Dim);
                name.HorizontalAlignment = HorizontalAlignment.Center;
                col.Children.Add(name);
                col.Children.Add(Symbol(Describe(d.code).symbol, 22));
                var t = Text($"{Math.Round(d.max)}° {Math.Round(d.min)}°", 12.5);
                t.HorizontalAlignment = HorizontalAlignment.Center;
                col.Children.Add(t);
                Grid.SetColumn(col, i + 1);
                row.Children.Add(col);
            }
            return row;
        }
        var list = new StackPanel();
        list.Children.Add(current);
        list.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), Margin = new Thickness(0, 12, 0, 8) });
        foreach (var d in days)
        {
            var r = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            r.ColumnDefinitions.Add(new ColumnDefinition());
            r.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(narrow ? 30 : 50) });
            r.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(narrow ? 62 : 90) });
            r.Children.Add(Text(Cap(d.date.ToString(narrow ? "ddd" : "dddd", fr).TrimEnd('.')), narrow ? 14 : 15));
            var sy = Symbol(Describe(d.code).symbol, 18);
            Grid.SetColumn(sy, 1);
            r.Children.Add(sy);
            var t = Text(narrow ? $"{Math.Round(d.max)}° {Math.Round(d.min)}°" : $"{Math.Round(d.max)}°  /  {Math.Round(d.min)}°", narrow ? 14 : 15, brush: Dim);
            t.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(t, 2);
            r.Children.Add(t);
            list.Children.Add(r);
        }
        return list;
    }

    private static string Cap(string s) => s.Length > 0 ? char.ToUpper(s[0]) + s[1..] : s;

    public override bool WantsFullView => _asking;

    /// <summary>Le temps qu'il fait (symbole) et la température ; la ville et le temps en bulle d'aide.</summary>
    public override FrameworkElement? BuildBar(double height)
    {
        double f = BarFont(height);
        var row = new MiniRow { Center = true };
        if (City == null || _asking)
        {
            row.Add(Glyph(KindGlyph("weather"), f + 1, Dim));
            row.Add(Text(T("Ta ville ?"), f, brush: Dim), shrink: true);
            return row;
        }
        if (_now == null)
        {
            row.Add(Glyph(KindGlyph("weather"), f + 1, Dim));
            row.Add(Text(_error != null ? "!" : "…", f, brush: Dim), shrink: true);
            row.ToolTip = _error ?? T("Chargement…");
            return row;
        }
        var (temp, code, day) = _now.Value;
        var (sym, label) = Describe(code, day);
        var s = Symbol(sym, Math.Round(f * 1.25));
        s.VerticalAlignment = VerticalAlignment.Center;
        row.Add(s, drop: 1);
        row.Add(Text($"{Math.Round(temp)}°", f + 1, FontWeights.SemiBold), shrink: true);
        row.ToolTip = Config.Data.GetValueOrDefault("city") + " · " + T(label);
        return row;
    }

    private FrameworkElement AskCity()
    {
        var box = new TextBox
        {
            Style = (Style)Application.Current.Resources["SearchBox"], FontSize = 16, Text = City ?? "",
            Background = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)), Padding = new Thickness(10, 6, 10, 6),
        };
        void Ok()
        {
            var v = box.Text.Trim();
            if (v.Length == 0) return;
            Config.Data.Clear();
            Config.Data["city"] = v;
            SaveSettings();
            _asking = false;
            _now = null;
            _ = LoadAsync();
        }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Ok(); e.Handled = true; } };
        var ok = new Button { Style = (Style)Application.Current.Resources["GlassButton"], Content = T("OK"), Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        ok.Click += (_, _) => Ok();
        box.Loaded += (_, _) => box.Focus();
        return new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                Text("Ta ville :", 15, FontWeights.SemiBold), new Border { Height = 8 },
                new Border { CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Color.FromArgb(0x38, 0, 0, 0)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)), BorderThickness = new Thickness(1), Padding = new Thickness(4, 2, 4, 2), Child = box },
                ok,
            },
        };
    }

    public override void Dispose() => _timer.Stop();
}

// =================================================================== Calendrier

public sealed class CalendarWidget : Widget
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(1) };
    private DateTime _day = DateTime.Today;

    public CalendarWidget(WidgetConfig c) : base(c)
    {
        _timer.Tick += (_, _) => { if (DateTime.Today != _day) { _day = DateTime.Today; Invalidate(); } };
        _timer.Start();
    }

    private static CultureInfo Fr => L.Culture;
    private static string Cap(string s) => char.ToUpper(s[0]) + s[1..];

    public override FrameworkElement Build()
    {
        var today = DateTime.Today;
        var big = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        big.Children.Add(Text(Cap(today.ToString("dddd", Fr)), 16, FontWeights.SemiBold, Accent));
        big.Children.Add(Text(today.Day.ToString(), 76, FontWeights.Light));
        big.Children.Add(Text(Cap(today.ToString("MMMM yyyy", Fr)), 14, brush: Dim));
        if (Size == "s") return big;

        // Les cases du mois grandissent avec le widget
        if (Size == "t")
        {
            double tc = Math.Clamp(Math.Min(Room.Width / 7, (Room.Height - 150) / 6.1), 16, 90);
            return new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { big, new Border { Height = 10 }, Month(today, tc * 0.42, tc) } };
        }
        double cell = Size == "l"
            ? Math.Clamp(40 * Math.Min(Room.Width / 352, Room.Height / 352), 24, 110)
            : Math.Clamp(28 * Math.Min((Room.Width - 130) / 222, Room.Height / 148), 18, 80);
        var month = Month(today, cell * (Size == "l" ? 0.375 : 0.43), cell);
        if (Size == "l")
        {
            var title = Text(Cap(today.ToString("MMMM yyyy", Fr)), 20, FontWeights.SemiBold);
            return new StackPanel { Children = { title, new Border { Height = 12 }, month } };
        }
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(big);
        Grid.SetColumn(month, 1);
        row.Children.Add(month);
        return row;
    }

    /// <summary>Initiale du jour dans la langue choisie (L, M, M… ; Mo, Tu… ; 一, 二… ; Пн, Вт…).</summary>
    private static string DayLetter(int dayOfWeek)
    {
        string s = Fr.DateTimeFormat.ShortestDayNames[dayOfWeek];
        if (L.Code == "fr") s = s[..1];
        if (L.Code == "zh" && s.Length > 1) s = s[^1..];
        return Fr.TextInfo.ToTitleCase(s);
    }

    /// <summary>Grille du mois (semaines du lundi au dimanche), aujourd'hui entouré.</summary>
    private static FrameworkElement Month(DateTime today, double font, double cell)
    {
        var g = new UniformGrid7(cell);
        foreach (var d in Enumerable.Range(1, 7).Select(i => DayLetter(i % 7)))
        {
            var t = Text(d, font - 1, FontWeights.SemiBold, Dim);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            g.Add(t);
        }
        var first = new DateTime(today.Year, today.Month, 1);
        int offset = ((int)first.DayOfWeek + 6) % 7;
        for (int i = 0; i < offset; i++) g.Add(new Border());
        for (int day = 1; day <= DateTime.DaysInMonth(today.Year, today.Month); day++)
        {
            bool isToday = day == today.Day;
            var t = Text(day.ToString(), font, isToday ? FontWeights.Bold : FontWeights.Normal);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            g.Add(isToday
                ? new Border { Width = cell - 4, Height = cell * 0.82, CornerRadius = new CornerRadius(cell), Background = Accent, Child = t }
                : t);
        }
        return g.Panel;
    }

    /// <summary>Grille de 7 colonnes de taille fixe.</summary>
    private sealed class UniformGrid7
    {
        public readonly System.Windows.Controls.Primitives.UniformGrid Panel = new() { Columns = 7, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        private readonly double _cell;
        public UniformGrid7(double cell) { _cell = cell; Panel.Width = cell * 7; }
        public void Add(UIElement e) { Panel.Children.Add(new Border { Height = _cell * 0.86, Child = e }); }
    }

    public override void Dispose() => _timer.Stop();
}

// =================================================================== Système

public sealed class SystemWidget : Widget
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private long _idle, _kernel, _user;
    private double _cpu, _ram, _disk;
    private string _ramText = "", _diskText = "";

    public SystemWidget(WidgetConfig c) : base(c)
    {
        Sample();
        _timer.Tick += (_, _) => { Sample(); Invalidate(); };
        _timer.Start();
    }

    private void Sample()
    {
        if (GetSystemTimes(out long idle, out long kernel, out long user))
        {
            long di = idle - _idle, dk = kernel - _kernel, du = user - _user;
            if (_kernel != 0 && dk + du > 0) _cpu = Math.Clamp(1.0 - (double)di / (dk + du), 0, 1);
            (_idle, _kernel, _user) = (idle, kernel, user);
        }
        var m = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (GlobalMemoryStatusEx(ref m))
        {
            _ram = m.dwMemoryLoad / 100.0;
            _ramText = T("{0:0.0} / {1:0} Go", (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0, m.ullTotalPhys / 1073741824.0);
        }
        try
        {
            var d = new DriveInfo("C");
            _disk = 1 - (double)d.AvailableFreeSpace / d.TotalSize;
            _diskText = T("{0:0} Go libres", d.AvailableFreeSpace / 1073741824.0);
        }
        catch { }
    }

    private static FrameworkElement Bar(string label, double value, string detail, double height)
    {
        var p = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        var head = new Grid();
        head.Children.Add(Text(label, 14, FontWeights.SemiBold));
        var pct = Text($"{value * 100:0} %   {detail}", 13, brush: Dim);
        pct.HorizontalAlignment = HorizontalAlignment.Right;
        head.Children.Add(pct);
        p.Children.Add(head);
        var track = new Grid { Height = height, Margin = new Thickness(0, 6, 0, 0) };
        track.Children.Add(new Border { CornerRadius = new CornerRadius(height / 2), Background = new SolidColorBrush(Color.FromArgb(0x2E, 255, 255, 255)) });
        var fill = new Border
        {
            CornerRadius = new CornerRadius(height / 2), HorizontalAlignment = HorizontalAlignment.Left,
            Background = value > 0.85 ? new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B)) : Accent,
        };
        fill.SetBinding(FrameworkElement.WidthProperty, new Binding("ActualWidth") { Source = track, Converter = new Scale(value) });
        track.Children.Add(fill);
        p.Children.Add(track);
        return p;
    }

    private sealed class Scale(double f) : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c) => Math.Max(0, (double)v * f);
        public object ConvertBack(object v, Type t, object p, CultureInfo c) => throw new NotSupportedException();
    }

    public override FrameworkElement Build()
    {
        if (Size == "s")
        {
            return new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    Text("Processeur", 13, brush: Dim), Text($"{_cpu * 100:0} %", 34, FontWeights.Light),
                    new Border { Height = 6 },
                    Text("Mémoire", 13, brush: Dim), Text($"{_ram * 100:0} %", 34, FontWeights.Light),
                },
            };
        }
        double bar = Room.Height >= 240 ? 10 : 8;
        var panel = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { Bar("Processeur", _cpu, "", bar), Bar("Mémoire", _ram, Room.Width >= 260 ? _ramText : "", bar), Bar("Disque C:", _disk, Room.Width >= 260 ? _diskText : "", bar) },
        };
        if (Room.Height >= 240)
        {
            var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
            panel.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), Margin = new Thickness(0, 4, 0, 10) });
            panel.Children.Add(Text(up.Days > 0 ? T("Allumé depuis {0} j {1} h {2:00}", up.Days, up.Hours, up.Minutes) : T("Allumé depuis {0} h {1:00}", up.Hours, up.Minutes), 13, brush: Dim));
            panel.Children.Add(Text(T("Processeur à {0} cœurs logiques", Environment.ProcessorCount), 13, brush: Dim));
        }
        return panel;
    }

    /// <summary>Processeur et mémoire sur deux lignes, avec une petite jauge chacun.</summary>
    public override FrameworkElement? BuildBar(double height)
    {
        double f = Math.Clamp(Math.Round(height * 0.3), 9, 14);
        FrameworkElement Line(string label, double value)
        {
            var row = new MiniRow { Spacing = 5 };
            row.Add(Text(label, f, FontWeights.SemiBold, Dim), drop: 1);
            var track = new Grid { Height = Math.Max(3, Math.Round(f * 0.35)), VerticalAlignment = VerticalAlignment.Center };
            track.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(0x2E, 255, 255, 255)) });
            var fill = new Border
            {
                CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left,
                Background = value > 0.85 ? new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B)) : Accent,
            };
            fill.SetBinding(FrameworkElement.WidthProperty, new Binding("ActualWidth") { Source = track, Converter = new Scale(value) });
            track.Children.Add(fill);
            row.Add(track, stretch: true);
            var pct = Text($"{value * 100:0} %", f);
            pct.MinWidth = Math.Round(f * 2.4);
            pct.TextAlignment = TextAlignment.Right;
            row.Add(pct, shrink: true);
            return row;
        }
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 2, 0) };
        panel.Children.Add(Line("CPU", _cpu));
        panel.Children.Add(Line("RAM", _ram));
        panel.ToolTip = T("Processeur") + $" : {_cpu * 100:0} %\n" + T("Mémoire") + $" : {_ram * 100:0} %   {_ramText}";
        return panel;
    }

    public override void Dispose() => _timer.Stop();

    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx m);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }
}

// =================================================================== Jeux récents

public sealed class GamesWidget : Widget
{
    public GamesWidget(WidgetConfig c) : base(c) => App.Current.Library.Changed += OnLibrary;

    private void OnLibrary() => Invalidate();

    public override FrameworkElement Build()
    {
        int cols = Size == "s" ? 1 : Fit(Room.Width, 112, 1, 8), rows = Size == "s" ? 1 : Fit(Room.Height - 24, 150, 1, 5);
        int count = cols * rows;
        var games = Library.SortGames(App.Current.Library.Games.Where(g => g.Installed), "recent").Take(count).ToList();
        if (games.Count == 0) return (FrameworkElement)Placeholder("", "Aucun jeu installé trouvé.");

        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = cols, Rows = rows };
        foreach (var g in games)
        {
            var cover = new Border { CornerRadius = new CornerRadius(12), Margin = new Thickness(5), Cursor = Cursors.Hand, ToolTip = g.Name };
            var brush = new ImageBrush { Stretch = Stretch.UniformToFill };
            BindingOperations.SetBinding(brush, ImageBrush.ImageSourceProperty, new Binding(nameof(GameItem.Cover)) { Source = g });
            cover.Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255));
            var art = new Border { CornerRadius = new CornerRadius(12), Background = brush };
            var name = new TextBlock
            {
                Text = g.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8), Foreground = Brushes.White,
            };
            cover.Child = new Grid { Children = { name, art } };
            cover.MouseLeftButtonUp += (_, e) => { App.Current.Library.Launch(g); e.Handled = true; };
            grid.Children.Add(cover);
        }
        if (Size == "s") return grid;
        return new DockPanel
        {
            Children = { OnTop(Text("Jeux récents", 14, FontWeights.SemiBold, Dim)), grid },
        };

        static UIElement OnTop(FrameworkElement e) { DockPanel.SetDock(e, System.Windows.Controls.Dock.Top); e.Margin = new Thickness(5, 0, 0, 4); return e; }
    }

    public override void Dispose() => App.Current.Library.Changed -= OnLibrary;
}

// =================================================================== Note

public sealed class NoteWidget : Widget
{
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(800) };
    private TextBox? _box;

    public NoteWidget(WidgetConfig c) : base(c)
    {
        _save.Tick += (_, _) => { _save.Stop(); SaveSettings(); };
    }

    public override FrameworkElement Build()
    {
        var hint = Text("Écris une note…", 17, brush: Dim);
        hint.VerticalAlignment = VerticalAlignment.Top;
        hint.Margin = new Thickness(2, 1, 0, 0);
        hint.IsHitTestVisible = false;
        _box = new TextBox
        {
            Text = Config.Data.GetValueOrDefault("text", ""),
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontSize = 17,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brushes.White,
            CaretBrush = Brushes.White, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        _box.SetResourceReference(Control.FontFamilyProperty, "UiFont");
        hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _box.TextChanged += (_, _) =>
        {
            Config.Data["text"] = _box.Text;
            hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _save.Stop();
            _save.Start();
        };
        _box.LostFocus += (_, _) => SaveSettings();
        return new Grid { Children = { hint, _box } };
    }

    /// <summary>La première ligne de la note.</summary>
    public override FrameworkElement? BuildBar(double height)
    {
        double f = BarFont(height);
        var text = Config.Data.GetValueOrDefault("text") ?? "";
        var first = text.Replace("\r", "").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
        var row = new MiniRow();
        row.Add(Glyph(KindGlyph("note"), f, Dim), drop: 1);
        row.Add(first == null ? Text(T("Note"), f, brush: Dim) : Text(first, f), shrink: true, trimFirst: true);
        if (first != null) row.ToolTip = text.Length > 400 ? text[..400] + "…" : text;
        return row;
    }

    public override void Dispose() { _save.Stop(); SaveSettings(); }
}

// =================================================================== Mise en page des mini-widgets

/// <summary>
/// Une ligne d'éléments pour un mini-widget de la barre, qui ne dépasse jamais la largeur qu'on lui donne :
/// si la place manque, les éléments marqués « drop » disparaissent (le plus grand numéro d'abord), puis l'élément
/// « shrink » est réduit (son texte se coupe avec « … »). Un élément « stretch » prend toute la place qui reste.
/// Chaque élément est centré verticalement ; la ligne est centrée si <see cref="Center"/>.
/// </summary>
public sealed class MiniRow : Panel
{
    private readonly Dictionary<UIElement, (int drop, bool shrink, bool stretch)> _roles = new();
    private readonly HashSet<UIElement> _trimFirst = new();
    private readonly HashSet<UIElement> _hidden = new();

    /// <summary>Espace entre deux éléments.</summary>
    public double Spacing { get; set; } = 7;
    /// <summary>Centrer la ligne quand elle est plus courte que la place.</summary>
    public bool Center { get; set; }

    public MiniRow()
    {
        Margin = new Thickness(6, 0, 6, 0);
        VerticalAlignment = VerticalAlignment.Stretch;
    }

    /// <param name="drop">0 : toujours affiché ; 1, 2… : caché si la place manque (le plus grand numéro d'abord).</param>
    /// <param name="shrink">L'élément qui rétrécit quand la place manque (un seul).</param>
    /// <param name="stretch">L'élément qui prend toute la place qui reste (caché s'il en reste trop peu).</param>
    /// <param name="trimFirst">Pour un élément « shrink » : il se coupe avant que les éléments facultatifs disparaissent
    /// (un titre) ; sinon (une valeur : température, temps restant) ce sont eux qui partent d'abord.</param>
    public void Add(UIElement e, int drop = 0, bool shrink = false, bool stretch = false, bool trimFirst = false)
    {
        _roles[e] = (drop, shrink, stretch);
        if (trimFirst) _trimFirst.Add(e);
        Children.Add(e);
    }

    private (int drop, bool shrink, bool stretch) Role(UIElement e) => _roles.TryGetValue(e, out var r) ? r : (0, false, false);

    private const double MinStretch = 10;

    protected override Size MeasureOverride(Size available)
    {
        _hidden.Clear();
        double maxW = double.IsInfinity(available.Width) ? 10000 : available.Width;
        var inf = new Size(double.PositiveInfinity, available.Height);
        var kids = Children.Cast<UIElement>().ToList();
        foreach (var c in kids) c.Measure(inf);

        double Fixed() => kids.Where(c => !_hidden.Contains(c) && !Role(c).shrink && !Role(c).stretch).Sum(c => c.DesiredSize.Width);
        double Gaps() => Math.Max(0, kids.Count(c => !_hidden.Contains(c)) - 1) * Spacing;
        // Un titre (« trimFirst ») garde au moins la place de « … » ; une valeur garde toute sa largeur tant qu'on peut cacher autre chose
        double ShrinkMin() => kids.Where(c => !_hidden.Contains(c) && Role(c).shrink)
            .Sum(c => Math.Max(c is FrameworkElement fe ? fe.MinWidth : 0, _trimFirst.Contains(c) ? Math.Min(c.DesiredSize.Width, 18) : c.DesiredSize.Width));
        double StretchMin() => kids.Count(c => !_hidden.Contains(c) && Role(c).stretch) * MinStretch;

        // On cache d'abord les éléments facultatifs, du plus grand numéro au plus petit
        foreach (var c in kids.Where(c => Role(c).drop > 0).OrderByDescending(c => Role(c).drop).ThenByDescending(kids.IndexOf))
        {
            if (Fixed() + Gaps() + ShrinkMin() + StretchMin() <= maxW) break;
            _hidden.Add(c);
        }
        // Puis les jauges qui n'auraient plus de place
        foreach (var c in kids.Where(c => Role(c).stretch))
            if (Fixed() + Gaps() + ShrinkMin() + StretchMin() > maxW) _hidden.Add(c);

        double rest = Math.Max(0, maxW - Fixed() - Gaps());
        double used = Fixed() + Gaps();
        double height = 0;
        foreach (var c in kids)
        {
            if (_hidden.Contains(c)) { c.Measure(new Size(0, 0)); continue; }
            var r = Role(c);
            if (r.shrink)
            {
                double w = Math.Max(0, rest - StretchMin());
                c.Measure(new Size(w, available.Height));
                used += Math.Min(c.DesiredSize.Width, w);
                rest -= Math.Min(c.DesiredSize.Width, w);
            }
            height = Math.Max(height, c.DesiredSize.Height);
        }
        bool anyStretch = kids.Any(c => !_hidden.Contains(c) && Role(c).stretch);
        double width = anyStretch ? maxW : Math.Min(maxW, used);
        return new Size(width, double.IsInfinity(available.Height) ? height : Math.Min(height, available.Height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var kids = Children.Cast<UIElement>().ToList();
        var shown = kids.Where(c => !_hidden.Contains(c)).ToList();
        double gaps = Math.Max(0, shown.Count - 1) * Spacing;
        double fixedW = shown.Where(c => !Role(c).stretch).Sum(c => Math.Min(c.DesiredSize.Width, final.Width));
        int stretches = shown.Count(c => Role(c).stretch);
        double stretchW = stretches > 0 ? Math.Max(0, (final.Width - fixedW - gaps) / stretches) : 0;
        double total = fixedW + gaps + stretchW * stretches;
        double x = Center && stretches == 0 ? Math.Max(0, (final.Width - total) / 2) : 0;
        foreach (var c in kids)
        {
            if (_hidden.Contains(c)) { c.Arrange(new Rect(0, 0, 0, 0)); continue; }
            double w = Role(c).stretch ? stretchW : Math.Min(c.DesiredSize.Width, Math.Max(0, final.Width - x));
            double h = Math.Min(c.DesiredSize.Height, final.Height);
            c.Arrange(new Rect(x, (final.Height - h) / 2, w, h));
            x += w + Spacing;
        }
        return final;
    }

    protected override Geometry GetLayoutClip(Size layoutSlotSize) => new RectangleGeometry(new Rect(RenderSize));
}

/// <summary>Un texte sur une ligne qui défile doucement d'un bout à l'autre quand il est plus long que sa place.</summary>
public sealed class Marquee : FrameworkElement
{
    private readonly TextBlock _text;
    private readonly TranslateTransform _shift = new();
    private double _overflow = -1;

    public Marquee(string text, double fontSize)
    {
        _text = new TextBlock { Text = text, FontSize = fontSize, Foreground = Brushes.White, RenderTransform = _shift };
        AddVisualChild(_text);
        AddLogicalChild(_text);
        ToolTip = text;
        ClipToBounds = true;
        Unloaded += (_, _) => { _shift.BeginAnimation(TranslateTransform.XProperty, null); Services.Theme.Changed -= OnTheme; };
        Loaded += (_, _) => { _overflow = -1; InvalidateArrange(); Services.Theme.Changed += OnTheme; };
    }

    // Sans animations (ou réduites) le texte ne défile pas : l'info-bulle donne le texte entier
    private void OnTheme() { _overflow = -1; InvalidateArrange(); }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _text;

    protected override Size MeasureOverride(Size available)
    {
        _text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var d = _text.DesiredSize;
        return new Size(double.IsInfinity(available.Width) ? d.Width : Math.Min(d.Width, available.Width), d.Height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        _text.Arrange(new Rect(0, 0, _text.DesiredSize.Width, final.Height));
        double overflow = Math.Max(0, Math.Round(_text.DesiredSize.Width - final.Width));
        if (Math.Abs(overflow - _overflow) > 0.5)
        {
            _overflow = overflow;
            if (overflow < 2 || Services.Theme.NoSpring) _shift.BeginAnimation(TranslateTransform.XProperty, null);
            else
            {
                // Pause au début, défilement à 30 px par seconde, pause à la fin, puis retour au début
                double run = overflow / 30;
                var a = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
                a.KeyFrames.Add(new System.Windows.Media.Animation.DiscreteDoubleKeyFrame(0, TimeSpan.Zero));
                a.KeyFrames.Add(new System.Windows.Media.Animation.LinearDoubleKeyFrame(0, TimeSpan.FromSeconds(2)));
                a.KeyFrames.Add(new System.Windows.Media.Animation.LinearDoubleKeyFrame(-overflow, TimeSpan.FromSeconds(2 + run)));
                a.KeyFrames.Add(new System.Windows.Media.Animation.LinearDoubleKeyFrame(-overflow, TimeSpan.FromSeconds(3.5 + run)));
                a.KeyFrames.Add(new System.Windows.Media.Animation.DiscreteDoubleKeyFrame(0, TimeSpan.FromSeconds(3.6 + run)));
                _shift.BeginAnimation(TranslateTransform.XProperty, a);
            }
        }
        return final;
    }
}
