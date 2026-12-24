using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Nacre.Services;

namespace Nacre.Views;

/// <summary>
/// L'accueil du premier lancement (bienvenue et langue, ambiance, dock ou barre, raccourcis) et la fenêtre « Nouveautés »
/// après une mise à jour. Les choix s'appliquent et s'enregistrent tout de suite : passer garde ce qui est déjà choisi.
/// </summary>
public static class WelcomeWindow
{
    private const double BodyWidth = 700;
    private static readonly Brush Dim = Ink.A(0xB3);
    private static Window? _current;

    public static Window Show(Welcome.Kind kind)
    {
        _current?.Close();
        var w = Ui.DarkWindow(null, kind == Welcome.Kind.Tour ? "Bienvenue dans Nacre" : "Nouveautés de Nacre", BodyWidth + 74);
        _current = w;
        w.Closed += (_, _) =>
        {
            if (ReferenceEquals(_current, w)) _current = null;
            Backdrops.ForgetThumbs();
            Memory.TrimSoon();
        };
        if (kind == Welcome.Kind.Tour) Tour(w); else News(w);
        w.Show();
        if (kind == Welcome.Kind.Tour) w.Activate();
        return w;
    }

    private static void Seen()
    {
        App.Current.Settings.Seen = Welcome.News;
        App.Current.Settings.Save();
    }

    // =================================================================== accueil

    private static void Tour(Window w)
    {
        var app = App.Current;
        var s = app.Settings;
        string startLang = L.Code;
        int step = 0;
        var body = new Border();
        var dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var skip = Ui.Button("");
        var back = Ui.Button("");
        var next = Ui.Button("", primary: true);

        void Render()
        {
            body.Child = Scroll(step switch { 0 => Language(), 1 => Ambiance(), 2 => Layout(), _ => Shortcuts() });
            Motion.Run(body, UIElement.OpacityProperty, Motion.Fade, 1, from: 0);
            dots.Children.Clear();
            for (int i = 0; i < 4; i++)
            {
                var d = new Border { Width = i == step ? 22 : 8, Height = 8, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 6, 0), Background = Ink.A(0x40) };
                if (i == step) d.SetResourceReference(Border.BackgroundProperty, "Accent");
                dots.Children.Add(d);
            }
            Label(skip, T("Passer"));
            Label(back, T("Retour"));
            Label(next, step == 0 ? T("Commencer") : step < 3 ? T("Suivant") : T("C'est parti"));
            skip.Visibility = step < 3 ? Visibility.Visible : Visibility.Collapsed;
            back.Visibility = step > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        FrameworkElement Language()
        {
            var chips = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 26, 0, 0) };
            foreach (var (code, name) in Languages)
            {
                var rb = new RadioButton { Style = (Style)Application.Current.Resources["Chip"], GroupName = "welcome-lang", Content = name, IsChecked = L.Code == code };
                rb.Checked += (_, _) =>
                {
                    // L'accueil change de langue tout de suite ; le bureau derrière, à la fin (Nacre se relance)
                    s.Language = code;
                    s.Save();
                    L.Init(code);
                    L.HookUi();
                    Render();
                };
                chips.Children.Add(rb);
            }
            var logo = new Image
            {
                Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Nacre;component/Assets/Logo.png")),
                Width = 112, Height = 112, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 22, 0, 18),
            };
            return new StackPanel
            {
                Children =
                {
                    logo,
                    new TextBlock { Text = T("Bienvenue dans Nacre"), FontSize = 30, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock
                    {
                        Text = T("Ton bureau change de visage. Choisis son allure en quatre petites étapes : tout se change ensuite dans les paramètres."),
                        FontSize = 15, Foreground = Dim, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 500, Margin = new Thickness(0, 10, 0, 0),
                    },
                    chips,
                },
            };
        }

        FrameworkElement Ambiance()
        {
            // Quatre par ligne : elles se voient toutes, même quand il y en a de nouvelles
            var row = new WrapPanel { MaxWidth = 4 * 170, HorizontalAlignment = HorizontalAlignment.Center };
            var rings = new List<(NacreStyle st, Border ring)>();
            void Mark() { foreach (var (st, ring) in rings) Ring(ring, Styles.IsCurrent(st, s.Theme)); }
            foreach (var st in Styles.Ambiances)
            {
                var (card, ring) = Choice(SettingsWindow.AmbianceScene(Styles.MergeTheme(st, s.Theme), s.WallpaperPath), 154, T(st.Name), null, () =>
                {
                    Styles.Apply(st, s);
                    Theme.Apply(s.Theme);
                    s.Save();
                    Mark();
                });
                rings.Add((st, ring));
                row.Children.Add(card);
            }
            Mark();
            var keep = new CheckBox { IsChecked = s.Theme.KeepBackdrop, Foreground = Ink.Full, Content = new TextBlock { Text = T("Garder mon fond d'écran"), FontSize = 14, TextWrapping = TextWrapping.Wrap }, HorizontalAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 16, 0, 0), Cursor = Cursors.Hand };
            void Keep() { s.Theme.KeepBackdrop = keep.IsChecked == true; s.Theme.Backdrop = s.Theme.KeepBackdrop ? "" : Styles.AmbianceOf(s.Theme).Theme.Backdrop; Theme.Apply(s.Theme); s.Save(); app.RefreshWallpaper(); Render(); }
            keep.Checked += (_, _) => Keep();
            keep.Unchecked += (_, _) => Keep();
            return Page(T("Choisis ton ambiance"), T("Couleurs, formes, police, horloge, fond et mouvements : regarde le bureau derrière, il change tout de suite."), row, keep);
        }

        FrameworkElement Layout()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var rings = new List<(string mode, Border ring)>();
            void Mark() { foreach (var (mode, ring) in rings) Ring(ring, s.Theme.BarMode == mode); }
            foreach (var (mode, name, hint) in new[]
            {
                ("dock", T("Dock"), T("Façon Mac : tes applis au centre, il se cache quand tu n'en as pas besoin.")),
                ("bar", T("Barre"), T("Façon Windows : toujours visible, et tu places chaque élément où tu veux.")),
            })
            {
                var look = s.Theme.Copy();
                look.BarMode = mode;
                var (card, ring) = Choice(SettingsWindow.AmbianceScene(look, s.WallpaperPath), 324, name, hint, () =>
                {
                    s.Theme.BarMode = mode;
                    Theme.Apply(s.Theme);
                    s.Save();
                    Mark();
                });
                rings.Add((mode, ring));
                row.Children.Add(card);
            }
            Mark();
            return Page(T("Dock ou barre ?"), T("Les deux gardent leurs réglages : tu peux passer de l'un à l'autre quand tu veux."), row);
        }

        FrameworkElement Shortcuts()
        {
            var t = s.Theme;
            var left = new StackPanel { Width = 340 };
            var right = new StackPanel { Width = 340, Margin = new Thickness(20, 0, 0, 0) };
            var rows = new[]
            {
                (T("Windows"), T("Chercher une appli ou un jeu")),
                (T("Alt + Tab"), T("Passer d'une fenêtre à l'autre")),
                (T("Windows + Tab"), T("Toutes les fenêtres et les bureaux")),
                (T("Windows + E"), T("Tes fichiers")),
                (T("Impr. écran"), T("Capturer l'écran")),
                (T("Windows + V"), T("Ce que tu as copié avant")),
                (T("Maj + glisser"), T("Ranger une fenêtre dans une zone")),
                (T("Haut de l'écran"), T("L'île : musique, minuteur, fichiers")),
            };
            for (int i = 0; i < rows.Length; i++) (i % 2 == 0 ? left : right).Children.Add(KeyRow(rows[i].Item1, rows[i].Item2));
            var foot = new TextBlock
            {
                Text = T("Clic droit sur le bureau : les paramètres. Clic droit sur le bouton des applis (la flèche) : « Quitter Nacre », et le bureau de Windows revient comme avant."),
                FontSize = 13, Foreground = Dim, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 18, 0, 0),
            };
            return Page(T("Les raccourcis utiles"), T("Presque tous s'éteignent dans les paramètres, si tu préfères ceux de Windows."),
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { left, right } }, foot);
        }

        skip.Click += (_, _) => w.Close();
        back.Click += (_, _) => { step--; Render(); };
        next.Click += (_, _) => { if (step == 3) w.Close(); else { step++; Render(); } };
        w.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.FocusedElement is not Button) { next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); e.Handled = true; }
        };
        w.Closed += (_, _) =>
        {
            Seen(); // fermer ou passer : l'accueil ne revient pas
            if (L.Code != startLang) app.Restart();
        };
        Render();
        w.Content = Ui.Frame(Assemble(body, dots, skip, back, next));
    }

    // =================================================================== nouveautés

    private static void News(Window w)
    {
        w.ShowActivated = false; // la mise à jour s'installe toute seule : on n'interrompt pas ce que la personne tape
        var app = App.Current;
        var s = app.Settings;
        string nacre = Styles.Ambiances[0].Theme.Backdrop;
        var pages = new StackPanel();

        // Le nouveau fond, à essayer d'un clic : une mise à jour ne change jamais le fond toute seule
        var look = s.Theme.Copy();
        look.Backdrop = nacre;
        string before = s.Theme.Backdrop;
        var put = Ui.Button("", primary: true);
        put.HorizontalAlignment = HorizontalAlignment.Center;
        put.Margin = new Thickness(0, 12, 0, 0);
        void Name() => Label(put, s.Theme.Backdrop != nacre ? T("Mettre ce fond") : before == nacre ? T("C'est ton fond actuel") : T("Remettre mon fond d'avant"));
        Name();
        put.IsEnabled = before != nacre;
        put.Click += (_, _) =>
        {
            s.Theme.Backdrop = s.Theme.Backdrop == nacre ? before : nacre;
            Theme.Apply(s.Theme);
            s.Save();
            Name();
        };
        var scene = new Viewbox { Width = 400, HorizontalAlignment = HorizontalAlignment.Center, Child = SettingsWindow.AmbianceScene(look, s.WallpaperPath, 240, widget: false) };
        pages.Children.Add(Page(T("De nouveaux fonds d'écran"), T("Le fond « Nacre » : des rubans de nacre en relief sur fond noir. Dans l'onglet « Fond d'écran » : 40 photos pour tous les écrans, même ultra-larges, et une recherche en ligne pour en trouver des milliers d'autres."), scene, put));

        // Vient d'une version plus ancienne : aussi ce que la v1.4 avait apporté
        if (s.Seen is not { } seen || Updater.IsNewer("1.4", seen)) { pages.Children.Add(new Border { Height = 34 }); pages.Children.Add(NewsOf14()); }

        var see = Ui.Button(T("Voir tous les fonds"));
        var ok = Ui.Button(T("C'est parti"), primary: true);
        ok.Click += (_, _) => w.Close();
        see.Click += (_, _) => { w.Close(); app.Dispatcher.BeginInvoke(() => SettingsWindow.Open(page: "Fond d'écran")); };
        w.Closed += (_, _) => Seen();
        w.Content = Ui.Frame(Assemble(new Border { Child = Scroll(pages) }, new StackPanel(), see, ok));
    }

    private static FrameworkElement NewsOf14()
    {
        var left = new StackPanel { Width = 322 }; // 322 + 20 + 322 : laisse la place de la barre de défilement
        var right = new StackPanel { Width = 322, Margin = new Thickness(20, 0, 0, 0) };
        var rows = new[]
        {
            ("\uE790", T("Des ambiances toutes prêtes"), T("Couleurs, verre, police et fond : tout le look change d'un clic.")),
            ("\uE7C4", T("Fenêtres"), T("Alt + Tab et vue d'ensemble de Nacre, zones de rangement, animations.")),
            ("\uE8A9", T("Bureaux virtuels"), T("Ctrl + Windows + ← ou → pour passer de l'un à l'autre.")),
            ("\uE8B7", T("Explorateur de fichiers"), T("Windows + E : onglets, deux volets, aperçu avec Espace.")),
            ("\uE722", T("Capture d'écran"), T("Impr. écran : une zone, une fenêtre ou tout l'écran, à annoter.")),
            ("\uE77F", T("Presse-papiers"), T("Windows + V : retrouve ce que tu as copié avant.")),
            ("\uE8FD", T("Menus clic droit"), T("Au style de Nacre, sur le bureau et les fichiers.")),
            ("\uE767", T("Son et luminosité"), T("Un indicateur discret dans l'île quand tu les changes.")),
        };
        for (int i = 0; i < rows.Length; i++) (i % 2 == 0 ? left : right).Children.Add(NewsRow(rows[i].Item1, rows[i].Item2, rows[i].Item3));
        return Page(T("Nacre a bien grandi"), T("Tes réglages n'ont pas bougé. Ces nouveautés sont allumées : chacune a son interrupteur dans les paramètres."),
            new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { left, right } });
    }

    // =================================================================== éléments

    private static void Label(Button b, string text) => ((TextBlock)b.Content).Text = text;

    private static FrameworkElement Assemble(FrameworkElement body, FrameworkElement left, params Button[] buttons)
    {
        var foot = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false };
        var row = Ui.Row(buttons);
        DockPanel.SetDock(row, Dock.Right);
        foot.Children.Add(row);
        foot.Children.Add(left);
        return new StackPanel { Width = BodyWidth, Children = { body, foot } };
    }

    /// <summary>Hauteur fixe (la fenêtre ne saute pas d'une étape à l'autre) ; sur un petit écran, le contenu défile.</summary>
    private static ScrollViewer Scroll(FrameworkElement page) => new()
    {
        Height = Math.Clamp(SystemParameters.WorkArea.Height - BarWindow.ClearTop - BarWindow.ClearBottom - 170, 200, 400),
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = page,
    };

    private static StackPanel Page(string title, string hint, params UIElement[] content)
    {
        var p = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = title, FontSize = 24, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = hint, FontSize = 14, Foreground = Dim, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 600, Margin = new Thickness(0, 6, 0, 20) },
            },
        };
        foreach (var c in content) p.Children.Add(c);
        return p;
    }

    private static void Ring(Border ring, bool on)
    {
        if (on) ring.SetResourceReference(Border.BorderBrushProperty, "Accent");
        else ring.BorderBrush = Ink.A(0x22);
    }

    /// <summary>Une vignette à cliquer : l'aperçu, le nom et une phrase. Celle qui est choisie a un contour de la couleur du thème.</summary>
    private static (FrameworkElement card, Border ring) Choice(FrameworkElement scene, double width, string name, string? hint, Action pick)
    {
        var ring = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(3), Padding = new Thickness(2), Child = new Viewbox { Width = width - 10, Child = scene } };
        var stack = new StackPanel { Width = width, Children = { ring, new TextBlock { Text = name, FontSize = 16, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) } } };
        if (hint != null) stack.Children.Add(new TextBlock { Text = hint, FontSize = 13, Foreground = Dim, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(8, 4, 8, 0) });
        var b = new Button { Style = (Style)Application.Current.Resources["Flat"], Content = stack, Margin = new Thickness(3, 0, 3, 0), Padding = new Thickness(4) };
        System.Windows.Automation.AutomationProperties.SetName(b, name);
        b.Click += (_, _) => pick();
        return (b, ring);
    }

    private static FrameworkElement KeyRow(string keys, string what)
    {
        var cap = new Border
        {
            Background = Ink.A(0x1C), BorderBrush = Ink.A(0x38), BorderThickness = new Thickness(1, 1, 1, 2), CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 4, 9, 5),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = keys, FontSize = 13, FontWeight = FontWeights.SemiBold },
        };
        return TwoColumns(128, cap, new TextBlock { Text = what, FontSize = 13.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
    }

    private static FrameworkElement NewsRow(string glyph, string title, string what)
    {
        var icon = new TextBlock { Text = glyph, FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = 22, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(4, 4, 0, 0) };
        icon.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        return TwoColumns(42, icon, new StackPanel
        {
            Children =
            {
                new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold },
                new TextBlock { Text = what, FontSize = 13, Foreground = Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) },
            },
        });
    }

    private static Grid TwoColumns(double first, FrameworkElement a, FrameworkElement b)
    {
        var g = new Grid { Margin = new Thickness(0, 7, 0, 7), MinHeight = 34 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(first) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(b, 1);
        g.Children.Add(a);
        g.Children.Add(b);
        return g;
    }
}
