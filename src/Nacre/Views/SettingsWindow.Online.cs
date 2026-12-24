using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Nacre.Services;

namespace Nacre.Views;

/// <summary>« Chercher en ligne » dans l'onglet « Fond d'écran », et la rangée « Mes téléchargements ».</summary>
public static partial class SettingsWindow
{
    /// <summary>Idées pour commencer : le nom affiché et ce qui est cherché (vide = les plus aimées du mois).</summary>
    private static readonly (string Name, string Words)[] Ideas =
    {
        ("Les plus aimées", ""), ("Nature", "nature"), ("Le cosmos", "space"), ("Villes", "cityscape"), ("Océan", "ocean"), ("Néon", "neon"), ("Voitures", "car"),
        ("Jeux vidéo", "video games"), ("Fantastique", "fantasy art"), ("Animaux", "animals"), ("Japon", "Japan"), ("Abstrait", "abstract"), ("Minimaliste", "minimalism"),
    };

    /// <summary>La recherche en cours, gardée tant que les paramètres sont ouverts (les onglets sont parfois reconstruits).</summary>
    private sealed class OnlineState
    {
        public bool Shown;
        public string Typed = "", Words = "", Label = "";
        public bool Searched, ByMyMemory;
        public List<OnlinePicture> Items = new();
        public int Total, Page, LastPage;
        public readonly Dictionary<string, ImageSource> Thumbs = new();
        public CancellationTokenSource Search = new(), Pictures = new(), Load = new();
    }
    private static OnlineState _online = new();

    /// <summary>Paramètres fermés : plus rien ne se télécharge, et les images essayées sans être gardées sont effacées.</summary>
    private static void EndOnline()
    {
        _online.Search.Cancel();
        _online.Pictures.Cancel();
        _online.Load.Cancel();
        _online = new();
        SearchWords.Forget();
        OnlineWallpapers.ClearTries();
    }

    private static string Megabytes(long bytes) => T("{0} Mo", (bytes / 1048576.0).ToString(bytes < 10 << 20 ? "0.0" : "0", Culture));

    /// <summary>Une image à choisir : cadre à la forme de l'écran, entouré quand c'est le fond en cours, avec une ligne de texte.</summary>
    private static (Button button, Border picture, Grid over) OnlineTile(string name, double width, double shape, Func<bool> on, List<Action> marks, Action click)
    {
        var picture = new Border { Width = width, Height = Math.Round(width / shape), CornerRadius = new CornerRadius(8), Background = Ink.A(0x14) };
        var over = new Grid { Width = picture.Width, Height = picture.Height };
        var ring = new Border { CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(2.5), Padding = new Thickness(1.5), Child = new Grid { Children = { picture, over } } };
        void Ring() { if (on()) ring.SetResourceReference(Border.BorderBrushProperty, "Accent"); else ring.BorderBrush = Brushes.Transparent; }
        Ring();
        marks.Add(Ring);
        var b = new Button { Style = (Style)Application.Current.Resources["Flat"], Padding = new Thickness(2), Content = ring };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return (b, picture, over);
    }

    private static Button SmallIcon(string glyph, string tip, Action click)
    {
        var b = new Button
        {
            Style = (Style)Application.Current.Resources["Flat"], Width = 24, Height = 22, ToolTip = T(tip),
            Content = new TextBlock { Text = glyph, FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = 12, Opacity = 0.7, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        AutomationProperties.SetName(b, T(tip));
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>La tuile, puis dessous le texte à gauche et les petits boutons à droite.</summary>
    private static FrameworkElement WithCaption(Button tile, string text, double width, params Button[] tools)
    {
        var line = new DockPanel { Width = width, Margin = new Thickness(6, 1, 0, 0) };
        foreach (var t in tools) { DockPanel.SetDock(t, Dock.Right); line.Children.Add(t); }
        line.Children.Add(new TextBlock { Text = text, FontSize = 12, Foreground = DimText, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        return new StackPanel { Margin = new Thickness(0, 0, 2, 6), Children = { tile, line } };
    }

    private static Button PageLink(string id) => SmallIcon("\uE8A7", "Voir la page de l'image sur Wallhaven", () =>
    {
        try { Process.Start(new ProcessStartInfo(OnlineWallpapers.PageOf(id)) { UseShellExecute = true }); } catch (Exception ex) { App.Log(ex); }
    });

    /// <summary>Les images gardées, au-dessus de celles de Nacre. Rien n'est montré s'il n'y en a pas.</summary>
    private static void FillDownloads(StackPanel into, Window w, double width, double shape, Func<string?> current, Action<string> use, List<Action> marks)
    {
        marks.Clear();
        into.Children.Clear();
        var files = OnlineWallpapers.Kept();
        if (files.Count == 0) return;
        into.Children.Add(new TextBlock { Text = T("Mes téléchargements"), FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0) });
        into.Children.Add(new TextBlock { Text = T("Place prise : {0}", Megabytes(files.Sum(f => f.Length))), FontSize = 12, Foreground = DimText, Margin = new Thickness(0, 2, 0, 6) });
        var row = new WrapPanel { Margin = new Thickness(-4, 0, -12, 0) };
        int pixels = (int)Math.Ceiling(width * VisualTreeHelper.GetDpi(w).DpiScaleX);
        foreach (var f in files)
        {
            var id = OnlineWallpapers.IdOf(f.FullName)!;
            bool On() => OnlineWallpapers.IdOf(current()) == id;
            var (tile, picture, _) = OnlineTile(T("Image téléchargée {0}", id), width, shape, On, marks, () => use(f.FullName));
            // Grande image à réduire : lue à côté, l'onglet s'ouvre sans attendre
            _ = Task.Run(() => CoverService.LoadFile(f.FullName, pixels)).ContinueWith(t => { if (t.Result != null) picture.Background = new ImageBrush(t.Result) { Stretch = Stretch.UniformToFill }; },
                TaskScheduler.FromCurrentSynchronizationContext());
            var remove = SmallIcon("\uE74D", "Supprimer cette image", () =>
            {
                if (MessageBox.Show(w, T("Supprimer cette image de ton PC ?"), "Nacre", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                if (OnlineWallpapers.Delete(f)) FillDownloads(into, w, width, shape, current, use, marks);
            });
            // Le fond affiché ou enregistré ne se supprime pas : le bureau perdrait son image
            void CanRemove() => remove.Visibility = On() || OnlineWallpapers.IdOf(App.Current.Settings.WallpaperPath) == id ? Visibility.Hidden : Visibility.Visible;
            CanRemove();
            marks.Add(CanRemove);
            row.Children.Add(WithCaption(tile, Megabytes(f.Length), width, remove, PageLink(id)));
        }
        into.Children.Add(row);
    }

    /// <param name="current">Le chemin de l'image perso affichée, ou null si c'est un autre fond.</param>
    private static UIElement OnlinePanel(Window w, double width, double shape, Func<string?> current, Action<string> use, List<Action> marks)
    {
        var st = _online;
        var s = App.Current.Settings;
        var panel = new StackPanel();

        var fit = new Switch(s.WallpaperFit);

        // --- La recherche ---
        var box = Ui.TextBox(st.Typed);
        box.MaxLength = 60;
        AutomationProperties.SetName(box, T("Mots à chercher"));
        var hint = new TextBlock { Text = T("Montagne, voiture, chat, ville la nuit…"), FontSize = 14, Opacity = 0.45, Margin = new Thickness(12, 0, 0, 0), IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
        void Hint() => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Hint();
        box.TextChanged += (_, _) => { st.Typed = box.Text; Hint(); };
        var go = Ui.Button(T("Chercher"), primary: true);
        var line = new DockPanel();
        DockPanel.SetDock(go, Dock.Right);
        line.Children.Add(go);
        line.Children.Add(new Grid { Children = { box, hint } });

        var ideas = new WrapPanel { Margin = new Thickness(0, 10, 0, 4) };
        var status = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var help = Ui.Button("");
        help.Visibility = Visibility.Collapsed;
        Action helpDoes = () => { };
        help.Click += (_, _) => helpDoes();
        var state = new DockPanel { Margin = new Thickness(0, 6, 0, 8) };
        DockPanel.SetDock(help, Dock.Right);
        state.Children.Add(help);
        state.Children.Add(status);
        var results = new WrapPanel { Margin = new Thickness(-4, 0, -12, 0) };
        var more = Ui.Button(T("Voir plus"));
        more.HorizontalAlignment = HorizontalAlignment.Center;
        more.Margin = new Thickness(0, 4, 0, 8);
        more.Visibility = Visibility.Collapsed;

        void Say(string text, string? button = null, Action? does = null)
        {
            status.Text = text;
            help.Visibility = button == null ? Visibility.Collapsed : Visibility.Visible;
            if (button != null) ((TextBlock)help.Content).Text = button;
            helpDoes = does ?? (() => { });
        }
        string Why(OnlineError e) => e switch
        {
            OnlineError.Offline => T("Pas de réponse : vérifie ta connexion internet."),
            OnlineError.TooMany => T("Trop de recherches d'affilée pour le site. Réessaie dans une minute."),
            OnlineError.BadPicture => T("Cette image ne peut pas servir de fond. Essaies-en une autre."),
            _ => T("Wallhaven ne répond pas comme prévu. Réessaie plus tard."),
        };

        void ShowState()
        {
            more.Visibility = st.Page < st.LastPage ? Visibility.Visible : Visibility.Collapsed;
            if (!st.Searched) { Say(T("Écris un mot ou clique sur une idée. Rien n'est envoyé avant.")); return; }
            var text = st.Total == 0 ? T("Aucune image pour « {0} ».", st.Label) : T("« {0} » : {1} images", st.Label, st.Total.ToString("N0", Culture));
            if (st.ByMyMemory) text += " " + T("(traduit par MyMemory)");
            if (s.WallpaperFit && st.Total < 24) Say(text, T("Voir tous les formats"), () => { fit.Set(false); Refit(false); });
            else Say(text);
        }

        async void Run(string words, string label, bool byMyMemory, int page)
        {
            st.Search.Cancel();
            var stop = (st.Search = new()).Token;
            go.IsEnabled = more.IsEnabled = false;
            Say(T("Recherche…"));
            try
            {
                var r = await OnlineWallpapers.SearchAsync(words, page, s.WallpaperFit, s.WallpaperManga, stop);
                if (stop.IsCancellationRequested) return;
                if (page == 1) { st.Pictures.Cancel(); st.Pictures = new(); st.Items.Clear(); st.Thumbs.Clear(); results.Children.Clear(); marks.Clear(); }
                (st.Searched, st.Words, st.Label, st.ByMyMemory, st.Total, st.Page, st.LastPage) = (true, words, label, byMyMemory, r.Total, r.Page, r.LastPage);
                foreach (var p in r.Items.Where(p => st.Items.All(x => x.Id != p.Id)).ToList()) { st.Items.Add(p); results.Children.Add(Result(p)); }
                ShowState();
            }
            catch (OperationCanceledException) { return; } // une autre recherche a pris la place
            catch (OnlineException ex) { Say(Why(ex.Why), T("Réessayer"), () => Run(words, label, byMyMemory, page)); }
            catch (Exception ex) { App.Log(ex); Say(Why(OnlineError.Site), T("Réessayer"), () => Run(words, label, byMyMemory, page)); }
            finally { if (!stop.IsCancellationRequested) go.IsEnabled = more.IsEnabled = true; }
        }

        async void Search()
        {
            var typed = box.Text.Trim();
            if (SearchWords.Clean(typed).Length == 0) { box.Focus(); return; }
            st.Search.Cancel();
            var stop = (st.Search = new()).Token;
            go.IsEnabled = false;
            Say(T("Recherche…"));
            try
            {
                var english = await SearchWords.ToEnglishAsync(typed, Code, s.WallpaperTranslate, stop);
                if (!stop.IsCancellationRequested) Run(english.Text, english.Text, english.Online, 1);
            }
            catch (OperationCanceledException) { }
        }

        go.Click += (_, _) => Search();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Search(); } };
        more.Click += (_, _) => Run(st.Words, st.Label, st.ByMyMemory, st.Page + 1);
        foreach (var (name, words) in Ideas)
        {
            var b = Ui.Button(T(name));
            b.Margin = new Thickness(0, 0, 6, 6);
            b.Padding = new Thickness(11, 5, 11, 5);
            ((TextBlock)b.Content).FontSize = 13;
            b.Click += (_, _) => { box.Text = ""; Run(words, T(name), false, 1); };
            ideas.Children.Add(b);
        }

        // --- Un résultat ---
        FrameworkElement Result(OnlinePicture p)
        {
            Border? picture = null;
            Grid? over = null;
            var size = $"{p.Width} × {p.Height}";
            (var tile, picture, over) = OnlineTile(T("Image {0}", size), width, shape, () => OnlineWallpapers.IdOf(current()) == p.Id, marks, () => Take(p, over!));
            void Show(ImageSource img) => picture.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
            if (st.Thumbs.TryGetValue(p.Id, out var known)) Show(known);
            else Load();
            async void Load()
            {
                // Une petite image plus haute que la case est lue plus large qu'elle : jamais floue
                var img = await OnlineWallpapers.ThumbAsync(p, (int)Math.Ceiling(width * Math.Max(1, (double)p.Width / p.Height / shape) * VisualTreeHelper.GetDpi(w).DpiScaleX), st.Pictures.Token);
                if (img != null) { st.Thumbs[p.Id] = img; Show(img); }
            }
            return WithCaption(tile, size + " · " + Megabytes(p.Size), width, PageLink(p.Id));
        }

        // Une seule image à la fois : en choisir une autre arrête la première
        async void Take(OnlinePicture p, Grid over)
        {
            st.Load.Cancel();
            var stop = (st.Load = new()).Token;
            var bar = new ProgressBar { Height = 4, Minimum = 0, Maximum = 1, Margin = new Thickness(10, 0, 10, 8), VerticalAlignment = VerticalAlignment.Bottom, BorderThickness = new Thickness(0), Background = new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)), Foreground = Brushes.White };
            var veil = new Border { CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)), Child = bar };
            over.Children.Add(veil);
            try
            {
                var path = await OnlineWallpapers.DownloadAsync(p, new Progress<double>(v => bar.Value = v), stop);
                if (stop.IsCancellationRequested) return;
                ShowState();
                use(path);
            }
            catch (OperationCanceledException) { }
            catch (OnlineException ex) { if (!stop.IsCancellationRequested) Say(Why(ex.Why), T("Réessayer"), () => Take(p, over)); }
            catch (Exception ex) { App.Log(ex); if (!stop.IsCancellationRequested) Say(T("L'image n'a pas pu être enregistrée sur ton PC."), T("Réessayer"), () => Take(p, over)); }
            finally { over.Children.Remove(veil); }
        }

        // --- Les réglages de la recherche, retenus d'une fois sur l'autre ---
        void Again() { if (st.Searched) Run(st.Words, st.Label, st.ByMyMemory, 1); }
        void Refit(bool v) { s.WallpaperFit = v; s.Save(); Again(); }
        fit.Toggled += Refit;
        panel.Children.Add(Card(null, null, line, ideas,
            LabeledRow("Faits pour mon écran", "Seulement les images à la forme de ton écran, assez grandes pour rester nettes.", fit),
            SwitchRow("Manga et dessins animés", null, s.WallpaperManga, v => { s.WallpaperManga = v; s.Save(); Again(); }),
            SwitchRow("Traduire les mots rares en ligne", "Nacre connaît les mots courants. Les autres sont envoyés à MyMemory, qui les garde.", s.WallpaperTranslate, v => { s.WallpaperTranslate = v; s.Save(); })));
        panel.Children.Add(state);
        panel.Children.Add(results);
        panel.Children.Add(more);
        panel.Children.Add(new TextBlock
        {
            Text = T("Images de wallhaven.cc, classées « tout public » par le site. Il reçoit les mots cherchés et ton adresse internet. Les images appartiennent à leurs auteurs : garde-les pour ton bureau."),
            Opacity = 0.6, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0),
        });
        foreach (var p in st.Items) results.Children.Add(Result(p));
        ShowState();
        return panel;
    }
}
