using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Nacre.Models;
using Nacre.Services;

namespace Nacre.Views;

/// <summary>Paramètres de Nacre.</summary>
public static partial class SettingsWindow
{
    /// <summary>La fenêtre des paramètres ouverte (null sinon). L'éditeur de la barre ne s'ouvre pas tant qu'elle l'est (voir <c>BarEditor.Open</c>).</summary>
    public static Window? Current { get; private set; }

    /// <summary>Anciens noms de pages (raccourcis du bureau, de l'île, mode vitrine) → onglets actuels.</summary>
    private static string PageName(string page) => page switch
    {
        "Horloge" => "Bureau",
        "Dynamic Island" or "Notifications" => "Île et notifications",
        "Dock" or "Barre" => "Dock et barre",
        "Steam" => "Jeux",
        "Styles" => "Ambiances",
        _ => page,
    };

    /// <param name="show">false : la fenêtre est seulement construite (mode test).</param>
    public static Window Open(bool show = true, bool customTab = false, string? page = null)
    {
        // L'éditeur de la barre et les paramètres ne sont jamais ouverts ensemble : ouvrir les paramètres annule l'éditeur
        // (la barre redevient comme avant), pour qu'aucun des deux n'enregistre des valeurs que l'autre a changées.
        if (BarEditor.IsOpen) BarEditor.Current?.Cancel();
        var app = App.Current;
        var s = app.Settings;
        var w = Ui.DarkWindow(null, "Paramètres de Nacre", 980);
        var chip = (Style)Application.Current.Resources["Chip"];

        // --- Steam (onglet Jeux) ---
        var key = Ui.TextBox(s.SteamApiKey ?? "");
        var steamId = Ui.TextBox(s.SteamId64 ?? "");
        var getKey = Ui.Button("Obtenir ma clé Steam");
        getKey.Margin = new Thickness(0, 10, 0, 0);
        getKey.HorizontalAlignment = HorizontalAlignment.Left;
        getKey.Click += (_, _) => Process.Start(new ProcessStartInfo("https://steamcommunity.com/dev/apikey") { UseShellExecute = true });

        // --- Fond (onglet Bureau : la carte est construite avec les autres réglages du bureau) ---
        string? wallpaper = s.WallpaperPath;

        // --- Options avancées (choix en attente : appliqués avec « Enregistrer ») ---
        var advanced = new HashSet<string>(s.AdvancedOn);

        // --- Démarrage ---
        var startSwitch = new Switch(s.StartWithWindows);

        // --- Langue ---
        string lang = s.Language;
        var langRow = new WrapPanel();
        foreach (var (code, name) in new[] { ("auto", T("Comme Windows")) }.Concat(Languages))
        {
            var rb = new RadioButton { Style = chip, GroupName = "lang", Content = name, IsChecked = lang == code };
            rb.Checked += (_, _) => lang = code;
            langRow.Children.Add(rb);
        }

        // --- Mises à jour ---
        var updSwitch = new Switch(s.AutoUpdate);
        var updNow = Ui.Button(T("Rechercher maintenant"));
        updNow.Margin = new Thickness(0);
        var updStatus = new TextBlock { FontSize = 12, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = DimText, Text = Updater.Status, TextWrapping = TextWrapping.Wrap };
        void OnUpd() => updStatus.Text = Updater.Status;
        Updater.StatusChanged += OnUpd;
        w.Closed += (_, _) => Updater.StatusChanged -= OnUpd;
        updNow.Click += (_, _) => _ = Updater.CheckAsync(manual: true);

        // --- Masqués ---
        var unhide = Ui.Button(T("Réafficher les éléments masqués ({0})", s.Hidden.Count));
        unhide.Margin = new Thickness(0);
        unhide.HorizontalAlignment = HorizontalAlignment.Left;
        unhide.IsEnabled = s.Hidden.Count > 0;
        unhide.Click += (_, _) => { app.Library.UnhideAll(); unhide.IsEnabled = false; ((TextBlock)unhide.Content).Text = T("Réafficher les éléments masqués ({0})", 0); };

        // --- Personnaliser : les réglages s'appliquent en direct ; « Fermer » sans enregistrer revient en arrière ---
        var theme = s.Theme.Copy();
        // Disposition de la barre d'un style essayé (aperçu en direct) ; null = la disposition enregistrée, inchangée
        List<BarItem>? barItems = null;
        bool saved = false;
        w.Closed += (_, _) =>
        {
            // Les images des aperçus ne restent pas en mémoire
            Backdrops.ForgetThumbs();
            _wpCache = default;
            _userWp = null;
            Memory.TrimSoon();
            if (saved) return;
            // La barre retrouve sa disposition enregistrée avant que le thème ne la reconstruise
            if (barItems != null && app.Bar != null) app.Bar.PreviewItems = null;
            Theme.Apply(s.Theme);
            if (barItems != null && BarWindow.IsBarMode) app.Bar?.RebuildBar();
        };
        // Essayer un style : thème et disposition s'appliquent en direct (les mini-widgets déjà posés gardent leurs données)
        void ApplyStyle(NacreStyle st)
        {
            theme = Styles.MergeTheme(st, theme);
            bool wasBar = BarWindow.IsBarMode;
            // Une ambiance garde le dock ou la barre tels quels (disposition essayée comprise)
            if (st.Scope == StyleScope.Look) { Theme.Apply(theme); Build(); return; }
            // Un style sans disposition (« Dock ») laisse la disposition enregistrée telle quelle : l'aperçu d'un style essayé avant s'efface
            bool hadPreview = barItems != null;
            barItems = st.BarItems != null ? Styles.MergeItems(st, barItems ?? s.BarItems, s.BarItems) : null;
            if (app.Bar != null) app.Bar.PreviewItems = barItems;
            Theme.Apply(theme);
            if ((barItems != null || hadPreview) && wasBar && BarWindow.IsBarMode) app.Bar?.RebuildBar();
            Build();
        }

        // « Tout remettre par défaut » : la disposition essayée avec un style est abandonnée
        void ResetPreview()
        {
            bool had = barItems != null;
            barItems = null;
            if (app.Bar != null) app.Bar.PreviewItems = null;
            if (had && BarWindow.IsBarMode) app.Bar?.RebuildBar();
        }

        var save = Ui.Button("Enregistrer", primary: true);
        var cancel = Ui.Button("Fermer");
        cancel.Click += (_, _) => w.Close();
        // « Enregistrer » et « Modifier la disposition… » : mêmes réglages enregistrés ; renvoie vrai si la langue a changé
        bool Commit()
        {
            saved = true;
            if (barItems != null)
            {
                s.BarItems = barItems;
                if (app.Bar != null) app.Bar.PreviewItems = null;
            }
            s.Theme = theme.Copy();
            Theme.Apply(s.Theme);
            if (barItems != null && BarWindow.IsBarMode) app.Bar?.RebuildBar();
            bool steamChanged = (s.SteamApiKey ?? "") != key.Text.Trim() || (s.SteamId64 ?? "") != steamId.Text.Trim();
            s.SteamApiKey = string.IsNullOrWhiteSpace(key.Text) ? null : key.Text.Trim();
            s.SteamId64 = string.IsNullOrWhiteSpace(steamId.Text) ? null : steamId.Text.Trim();
            s.WallpaperPath = wallpaper;
            s.StartWithWindows = startSwitch.IsOn;
            s.AutoUpdate = updSwitch.IsOn;
            bool langChanged = Resolve(lang) != Resolve(s.Language);
            s.Language = lang;
            s.AdvancedOn = advanced;
            Advanced.Refresh();
            App.SetStartWithWindows(s.StartWithWindows, choice: true);
            s.Save();
            app.RefreshWallpaper();
            if (steamChanged) _ = app.Library.LoadAsync();
            w.Close();
            return langChanged;
        }
        save.Click += (_, _) => { if (Commit()) app.Restart(); };
        // Règle : l'éditeur de la barre et les paramètres ne sont jamais ouverts ensemble.
        // Ici on enregistre (aperçu compris), on ferme les paramètres, puis on ouvre l'éditeur.
        void EditLayout()
        {
            if (!BarWindow.IsBarMode) { MessageBox.Show(w, T("Choisis d'abord le style « Barre » (page Dock et barre)."), "Nacre"); return; }
            if (Commit()) { app.Restart(); return; }
            app.Dispatcher.BeginInvoke(() => { if (app.Bar != null) BarEditor.Open(app.Bar); }, System.Windows.Threading.DispatcherPriority.Background);
        }

        var version = System.Reflection.Assembly.GetExecutingAssembly().GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "";

        // --- Onglet Général ---
        var general = new StackPanel();
        general.Children.Add(PageHeader("Général", "Le démarrage, la langue et les mises à jour de Nacre."));
        general.Children.Add(Card(null, null,
            LabeledRow("Lancer Nacre au démarrage de Windows", "Nacre s'ouvre tout seul quand tu allumes ton PC.", startSwitch)));
        general.Children.Add(Card(T("Langue"), "Changer de langue relance Nacre après « Enregistrer ».", langRow));
        var updButtons = Ui.Row(updNow, updStatus);
        updButtons.Margin = new Thickness(0, 6, 0, 0);
        general.Children.Add(Card(T("Mises à jour"), null,
            LabeledRow("Mises à jour automatiques", "Nacre installe tout seul les nouvelles versions publiées.", updSwitch),
            updButtons));
        general.Children.Add(BugCard(w));
        general.Children.Add(Card("Éléments masqués", "Les applis et les jeux que tu as masqués dans le panneau des applis.", unhide));

        // --- Onglet Jeux ---
        var games = new StackPanel();
        games.Children.Add(PageHeader("Jeux", "La bibliothèque de jeux du panneau des applis et du menu de jeux."));
        games.Children.Add(Card("Bibliothèque Steam", "Avec ta clé API Steam, Nacre montre aussi les jeux Steam non installés.",
            SubLabel("Clé API Steam"), key, getKey,
            SubLabel("SteamID64 (détecté automatiquement) :"), steamId));
        games.Children.Add(new TextBlock { Text = T("Ta clé reste sur ce PC : elle n'est jamais mise dans un style ni envoyée ailleurs qu'à Steam."), Opacity = 0.6, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 0) });

        // --- Onglets : une liste à gauche, la page choisie à droite ---
        var nav = new StackPanel();
        var content = new Border();
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content, Padding = new Thickness(0, 0, 12, 0) };
        string current = PageName(page ?? (customTab ? "Apparence" : "Général"));
        void Build()
        {
            nav.Children.Clear();
            var pages = new List<(string name, string glyph, UIElement body)> { ("Général", "", general) };
            pages.Add(("Ambiances", "", StylesPage(w, s, () => theme, () => barItems ?? s.BarItems, () => wallpaper, ApplyStyle, Build)));
            pages.AddRange(Customize(w, () => theme, t => theme = t, () => barItems ?? s.BarItems, () => wallpaper, v => wallpaper = v, Build, EditLayout, ResetPreview));
            if (Advanced.All.Count > 0) pages.Add(("Options avancées", "\uE7BA", AdvancedPage(advanced)));
            pages.Add(("Jeux", "", games));
            if (!pages.Any(p => p.name == current)) current = "Général";
            foreach (var (name, glyph, body) in pages)
            {
                var item = new RadioButton
                {
                    Style = (Style)Application.Current.Resources["NavItem"], GroupName = "nav", IsChecked = name == current,
                    Content = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Children =
                        {
                            new TextBlock { Text = glyph, FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = 16, Width = 24, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) },
                            new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center },
                        },
                    },
                };
                item.Checked += (_, _) => { current = name; content.Child = body; scroll.ScrollToTop(); };
                nav.Children.Add(item);
                if (name == current) content.Child = body;
            }
        }
        Build();

        var left = new DockPanel { Width = 220, Margin = new Thickness(0, 0, 22, 0) };
        var logo = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Nacre;component/Assets/Logo.png"));
        w.Icon = logo;
        var title = new StackPanel { Orientation = Orientation.Horizontal, Children =
        {
            new Image { Source = logo, Width = 38, Height = 38, Margin = new Thickness(0, 0, 10, 0), SnapsToDevicePixels = true },
            new TextBlock { Text = T("Paramètres"), FontSize = 20, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center },
        } };
        RenderOptions.SetBitmapScalingMode(title, BitmapScalingMode.HighQuality);
        title.Margin = new Thickness(4, 0, 0, 14);
        DockPanel.SetDock(title, Dock.Top);
        left.Children.Add(title);
        var ver = new TextBlock { Text = $"Nacre {version}", Opacity = 0.45, FontSize = 12, Margin = new Thickness(12, 10, 0, 0) };
        DockPanel.SetDock(ver, Dock.Bottom);
        left.Children.Add(ver);
        left.Children.Add(nav);

        // Hauteur fixe : la fenêtre ne change pas de taille d'un onglet à l'autre
        double height = Math.Clamp(SystemParameters.WorkArea.Height - 220 - BarWindow.ClearTop - BarWindow.ClearBottom, 380, 680);
        var right = new DockPanel();
        var buttons = Ui.Buttons(cancel, save);
        DockPanel.SetDock(buttons, Dock.Bottom);
        right.Children.Add(buttons);
        scroll.Height = height;
        right.Children.Add(scroll);

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(left);
        Grid.SetColumn(right, 1);
        root.Children.Add(right);
        w.Content = Ui.Frame(root);
        if (show)
        {
            Current = w;
            w.Closed += (_, _) => { if (ReferenceEquals(Current, w)) Current = null; };
            w.ShowDialog();
        }
        return w;
    }

    /// <summary>« Signaler un bug » : montre ce qui sera déjà écrit, puis ouvre la page du projet. Rien n'est envoyé.</summary>
    private static Border BugCard(Window w)
    {
        var i = BugReport.Collect();
        var open = Ui.Button("Signaler un bug");
        open.Margin = new Thickness(0, 10, 0, 0);
        open.HorizontalAlignment = HorizontalAlignment.Left;
        open.Click += (_, _) =>
        {
            if (!BugReport.Open()) MessageBox.Show(w, T("Impossible d'ouvrir le navigateur."), "Nacre");
        };
        return Card("Un problème ?", "Ouvre dans ton navigateur la page du projet, avec un message à compléter. Rien n'est envoyé tant que tu ne l'envoies pas toi-même (il faut un compte GitHub gratuit).",
            new TextBlock
            {
                Text = T("Déjà rempli : Nacre {0} · {1} · écran {2} · ambiance {3} · mode {4}", i.Nacre, i.Windows, i.Screen, T(i.Ambiance), T(i.Mode)),
                FontSize = 12, Foreground = DimText, TextWrapping = TextWrapping.Wrap,
            }, open);
    }

    // =================================================================== Applis du dock

    /// <summary>
    /// La liste des applis du dock : les remettre dans l'ordre, les retirer, en ajouter d'autres.
    /// S'applique tout de suite (comme le clic droit sur le dock), sans attendre « Enregistrer ».
    /// </summary>
    private static UIElement DockAppsEditor(Brush dim)
    {
        var lib = App.Current.Library;
        var flat = (Style)Application.Current.Resources["Flat"];
        var iconFont = (FontFamily)Application.Current.Resources["IconFont"];
        var root = new StackPanel();
        var list = new StackPanel();
        var picker = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0) };
        var search = Ui.TextBox();
        var results = new StackPanel();

        Button Glyph(string glyph, string tip, Action onClick, bool enabled = true)
        {
            var b = new Button
            {
                Style = flat, ToolTip = tip, IsEnabled = enabled, Width = 32, Height = 32, Opacity = enabled ? 1 : 0.3,
                Content = new TextBlock { Text = glyph, FontFamily = iconFont, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            b.Click += (_, _) => { onClick(); Refresh(); };
            return b;
        }

        FrameworkElement AppLabel(AppItem a) => new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                new Image { Source = a.Icon, Width = 26, Height = 26, Margin = new Thickness(0, 0, 10, 0) },
                new TextBlock { Text = a.Name, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis },
            },
        };

        void Refresh()
        {
            list.Children.Clear();
            var dock = lib.Dock;
            if (dock.Count == 0)
                list.Children.Add(new TextBlock { Text = T("Le dock est vide : ajoute une appli ci-dessous."), FontSize = 13, Foreground = dim, Margin = new Thickness(0, 2, 0, 4) });
            for (int i = 0; i < dock.Count; i++)
            {
                var a = dock[i];
                var row = new Grid { Margin = new Thickness(0, 1, 0, 1) };
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var buttons = Ui.Row(
                    Glyph("", "Vers la gauche", () => lib.MoveInDock(a, -1), i > 0),
                    Glyph("", "Vers la droite", () => lib.MoveInDock(a, 1), i < dock.Count - 1),
                    Glyph("", "Retirer du dock", () => lib.SetInDock(a, false)));
                Grid.SetColumn(buttons, 1);
                row.Children.Add(AppLabel(a));
                row.Children.Add(buttons);
                list.Children.Add(row);
            }
            FillResults();
        }

        // Toutes les applis installées qui ne sont pas déjà dans le dock (une seule fois chacune)
        void FillResults()
        {
            results.Children.Clear();
            if (picker.Visibility != Visibility.Visible) return;
            var q = search.Text.Trim();
            var inDock = lib.Dock.Select(d => d.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var apps = lib.AllApps
                .Where(a => !inDock.Contains(a.Name) && (q.Length == 0 || a.Name.Contains(q, StringComparison.OrdinalIgnoreCase)))
                .DistinctBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                .Take(60).ToList();
            if (apps.Count == 0)
                results.Children.Add(new TextBlock { Text = T("Aucune appli trouvée."), FontSize = 13, Foreground = dim, Margin = new Thickness(4) });
            foreach (var a in apps)
            {
                var b = new Button { Style = flat, Content = AppLabel(a), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(6, 4, 6, 4), ToolTip = T("Ajouter au dock") };
                b.Click += (_, _) => { lib.SetInDock(a, true); Refresh(); };
                results.Children.Add(b);
            }
        }

        var add = Ui.Button("Ajouter une appli…");
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.Margin = new Thickness(0, 6, 0, 0);
        add.Click += (_, _) =>
        {
            bool open = picker.Visibility != Visibility.Visible;
            picker.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            add.Content = open ? "Fermer la liste" : "Ajouter une appli…";
            if (open) { FillResults(); search.Focus(); }
        };
        search.TextChanged += (_, _) => FillResults();
        picker.Children.Add(search);
        picker.Children.Add(new ScrollViewer { MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = results, Margin = new Thickness(0, 6, 0, 0) });

        root.Children.Add(list);
        root.Children.Add(add);
        root.Children.Add(picker);
        root.Children.Add(new TextBlock
        {
            Text = T("Les changements s'appliquent tout de suite. Clic droit sur une icône du dock ou du panneau des applis marche aussi."),
            FontSize = 12, Foreground = dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
        });
        Refresh();
        return root;
    }

    // =================================================================== Options avancées

    /// <summary>La page des options avancées : toutes éteintes au départ, chacune avec ce qu'elle fait et ce qu'elle risque.</summary>
    private static UIElement AdvancedPage(HashSet<string> chosen)
    {
        var panel = new StackPanel();
        panel.Children.Add(PageHeader("Options avancées", "Elles vont plus loin que Nacre seul : elles touchent à Windows ou aux autres applis. Lis le risque avant d'allumer."));
        foreach (var o in Advanced.All)
        {
            var risk = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Ui.B("#FFC46B"), Margin = new Thickness(0, 4, 0, 0) };
            risk.Text = T("Risque : {0}", T(o.Risk));
            panel.Children.Add(Card(null, null,
                SwitchRow(o.Name, o.What, chosen.Contains(o.Id), v => { if (v) chosen.Add(o.Id); else chosen.Remove(o.Id); }), risk));
        }
        panel.Children.Add(new TextBlock
        {
            Text = T("Tout est éteint par défaut, et coupé tout seul pendant un jeu ou une vidéo en plein écran. Si quelque chose se passe mal, ferme Nacre : Windows redevient comme avant."),
            FontSize = 12, Opacity = 0.6, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 0),
        });
        return panel;
    }

    // =================================================================== Ambiances et styles

    /// <summary>
    /// La page « Ambiances » : les ambiances (le look), les dispositions (le dock ou la barre) et les styles de
    /// l'utilisateur, qui gardent les deux (clic = essayer en direct) ; enregistrer le style actuel, importer, et sur un
    /// style perso : exporter, renommer, supprimer. La liste des styles perso est enregistrée tout de suite ; ce qu'on
    /// essaie, lui, ne l'est qu'avec « Enregistrer ».
    /// </summary>
    private static UIElement StylesPage(Window w, Settings s, Func<ThemeSettings> getTheme, Func<List<BarItem>?> getItems, Func<string?> getWallpaper, Action<NacreStyle> apply, Action rebuild)
    {
        var dim = Ink.A(0xB3);
        var flat = (Style)Application.Current.Resources["Flat"];
        var panel = new StackPanel();
        static TextBlock Section(string text, double top) => new() { Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, top, 0, 6) };
        TextBlock Hint(string text) => new() { Text = text, Opacity = 0.6, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };

        // <paramref name="self"/> : le style qu'on renomme (son propre nom ne compte pas comme un doublon)
        string Unique(string name, NacreStyle? self = null)
        {
            name = Styles.CleanName(name);
            string n = name;
            for (int i = 2; s.SavedStyles.Any(x => x != self && x.Name.Equals(n, StringComparison.CurrentCultureIgnoreCase)); i++) n = $"{name} ({i})";
            return n;
        }

        Button SmallButton(string text, Action onClick)
        {
            var b = new Button
            {
                Style = flat, Padding = new Thickness(3, 2, 3, 2),
                Content = new TextBlock { Text = text, FontSize = 12, Foreground = dim },
            };
            b.Click += (_, _) => onClick();
            return b;
        }

        FrameworkElement Tile(NacreStyle st, bool mine)
        {
            var box = new StackPanel { Width = 186, Margin = new Thickness(0, 0, 6, 12) };
            var b = new Button { Style = flat, ToolTip = T("Essayer ce style"), HorizontalAlignment = HorizontalAlignment.Left };
            // Une disposition se montre avec le look en cours ; un style perso, avec le sien
            var shown = Styles.MergeTheme(st, getTheme());
            var thumb = StyleThumb(new NacreStyle { Theme = shown, BarItems = st.BarItems }, wallpaper: Backdrops.Thumb(shown.BackdropNow, Theme.AccentOf(shown)));
            var ring = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(2), Padding = new Thickness(1), BorderBrush = Brushes.Transparent, Child = thumb };
            if (!mine && Styles.IsCurrent(st, getTheme())) ring.SetResourceReference(Border.BorderBrushProperty, "Accent");
            b.Content = new StackPanel
            {
                Children =
                {
                    ring,
                    new TextBlock { Text = mine ? st.Name : T(st.Name), FontSize = 13, Margin = new Thickness(2, 6, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 180 },
                },
            };
            b.Click += (_, _) => apply(st);
            box.Children.Add(b);
            if (mine)
            {
                var actions = new WrapPanel { Margin = new Thickness(-4, 2, 0, 0), MaxWidth = 196 };
                actions.Children.Add(SmallButton(T("Exporter…"), () =>
                {
                    var safe = string.Concat(st.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
                    var dlg = new SaveFileDialog { Title = T("Exporter le style"), FileName = safe + Styles.Extension, DefaultExt = Styles.Extension, Filter = T("Style Nacre") + "|*" + Styles.Extension };
                    if (dlg.ShowDialog(w) != true) return;
                    try { Styles.Export(st, dlg.FileName); }
                    catch { MessageBox.Show(w, T("Impossible d'écrire ce fichier."), "Nacre"); }
                }));
                actions.Children.Add(SmallButton(T("Renommer"), () =>
                {
                    var answer = InputWindow.Ask(w, T("Renommer le style"), T("Nouveau nom :"), st.Name);
                    if (answer == null || Styles.CleanName(answer) == st.Name) return;
                    st.Name = Unique(answer, st);
                    s.Save();
                    rebuild();
                }));
                actions.Children.Add(SmallButton(T("Supprimer"), () =>
                {
                    if (MessageBox.Show(w, T("Supprimer le style « {0} » ?", st.Name), "Nacre", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                    s.SavedStyles.Remove(st);
                    s.Save();
                    rebuild();
                }));
                box.Children.Add(actions);
            }
            return box;
        }

        // Une ambiance : son aperçu en grand, son nom et ce qui la caractérise
        FrameworkElement AmbianceCard(NacreStyle st, string about)
        {
            bool on = Styles.IsCurrent(st, getTheme());
            var title = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 8, 6, 0) };
            title.Children.Add(new TextBlock { Text = T(st.Name), FontSize = 16, FontWeight = FontWeights.SemiBold });
            if (on)
            {
                var check = new TextBlock { Text = "\uE73E", FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = 13, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                check.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                title.Children.Add(check);
            }
            var card = new Border
            {
                Width = 308, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(2), Padding = new Thickness(5, 5, 5, 9),
                Background = Ink.A(on ? (byte)0x16 : (byte)0x0A), BorderBrush = Ink.A(0x1C),
                Child = new StackPanel
                {
                    Children =
                    {
                        new Viewbox { Stretch = Stretch.Uniform, Child = AmbianceScene(Styles.MergeTheme(st, getTheme()), getWallpaper()) },
                        title,
                        new TextBlock { Text = T(about), FontSize = 12, MinHeight = 32, Foreground = dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 2, 6, 0) },
                    },
                },
            };
            if (on) card.SetResourceReference(Border.BorderBrushProperty, "Accent");
            var b = new Button { Style = flat, Content = card, ToolTip = T("Essayer cette ambiance"), Margin = new Thickness(0, 0, 8, 8) };
            b.Click += (_, _) => apply(st);
            return b;
        }

        panel.Children.Add(PageHeader("Ambiances", "Change tout Nacre d'un coup : couleurs, formes, police, horloge, fond et mouvements. Clique pour essayer."));
        var ambiances = new WrapPanel { Margin = new Thickness(-4, 0, -12, 0) };
        foreach (var st in Styles.Ambiances)
            ambiances.Children.Add(AmbianceCard(st, st.Name switch
            {
                "Nacre" => "Verre clair sur ton fond d'écran, léger rebond.",
                "Aurore" => "Ciel violet et turquoise, formes très rondes, mouvements lents.",
                "Rétro" => "Les années 2000 : ciel bleu, colline verte, verre brillant.",
                "Forêt" => "Sous-bois sombre, lumière douce, verre mousse arrondi.",
                "Océan" => "Sous la surface : bleu profond, verre d'eau très rond, mouvements lents.",
                "Désert" => "Dunes au crépuscule, verre sable clair, textes noirs.",
                "Cosmos" => "Nuit étoilée, verre sombre bleu glacé, mouvements nets.",
                _ => "",
            }));
        panel.Children.Add(ambiances);
        panel.Children.Add(Card(null, null, SwitchRow("Garder mon fond d'écran", "Les ambiances changent tout sauf le fond. Le fond de Windows et Wallpaper Engine ne sont jamais modifiés.",
            getTheme().KeepWallpaper, v => { var t = getTheme(); t.KeepWallpaper = v; Theme.Apply(t); rebuild(); })));

        panel.Children.Add(Section(T("Dispositions"), 8));
        panel.Children.Add(new TextBlock { Text = T("Le dock ou la barre, et ce qu'il y a dessus. Elles gardent ton ambiance."), FontSize = 12, Foreground = dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, -2, 0, 8) });
        var builtIn = new WrapPanel();
        foreach (var st in Styles.BuiltIn) builtIn.Children.Add(Tile(st, false));
        panel.Children.Add(builtIn);

        panel.Children.Add(Section(T("Mes styles"), 10));
        // Le style en cours, en grand, avec de quoi le garder ou en importer un autre
        var currentThumb = new Viewbox { Width = 250, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 16, 0), Child = StyleThumb(new NacreStyle { Theme = getTheme(), BarItems = getItems() ?? BarLayout.Default() }, wallpaper: PreviewWallpaper(getWallpaper(), getTheme())) };
        var currentText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        currentText.Children.Add(new TextBlock { Text = T("Ton style actuel"), FontSize = 16, FontWeight = FontWeights.SemiBold });
        currentText.Children.Add(new TextBlock { Text = T("Garde-le dans « Mes styles » pour y revenir plus tard, ou partage-le en fichier."), FontSize = 12, Foreground = dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 10) });
        var currentRow = new DockPanel();
        DockPanel.SetDock(currentThumb, Dock.Left);
        currentRow.Children.Add(currentThumb);
        currentRow.Children.Add(currentText);
        panel.Children.Add(Card(null, null, currentRow));

        if (s.SavedStyles.Count == 0)
            panel.Children.Add(new TextBlock { Text = T("Aucun style enregistré pour l'instant."), FontSize = 13, Foreground = dim, Margin = new Thickness(0, 0, 0, 8) });
        else
        {
            var mine = new WrapPanel();
            foreach (var st in s.SavedStyles.ToList()) mine.Children.Add(Tile(st, true));
            panel.Children.Add(mine);
        }

        var saveStyle = Ui.Button(T("Enregistrer mon style…"));
        saveStyle.Margin = new Thickness(0, 0, 8, 0);
        saveStyle.Click += (_, _) =>
        {
            var answer = InputWindow.Ask(w, T("Enregistrer mon style"), T("Nom du style :"), T("Mon style"));
            if (answer == null) return;
            s.SavedStyles.Add(Styles.Capture(Unique(answer), getTheme(), getItems()));
            s.Save();
            rebuild();
        };
        var import = Ui.Button(T("Importer…"));
        import.Margin = new Thickness(0);
        import.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog { Title = T("Importer un style"), Filter = T("Style Nacre") + "|*" + Styles.Extension };
            if (dlg.ShowDialog(w) != true) return;
            var st = Styles.Import(dlg.FileName);
            if (st == null) { MessageBox.Show(w, T("Ce fichier n'est pas un style Nacre valide."), "Nacre"); return; }
            st.Name = Unique(st.Name);
            s.SavedStyles.Add(st);
            s.Save();
            apply(st); // l'essaie tout de suite (et redessine la page)
        };
        var row = Ui.Row(saveStyle, import);
        currentText.Children.Add(row);
        panel.Children.Add(Hint(T("Cliquer sur un style l'essaie tout de suite : « Enregistrer » le garde, « Fermer » revient comme avant.")));
        panel.Children.Add(Hint(T("Un style ne garde que l'apparence et la disposition de la barre : jamais la clé Steam, les notes, la ville de la météo ni rien de personnel.")));
        return panel;
    }

    /// <summary>Petite image d'un style : un écran teinté de sa couleur, avec sa barre ou son dock.</summary>
    private static FrameworkElement StyleThumb(NacreStyle st, double W = 180, double H = 100, ImageSource? wallpaper = null)
    {
        var t = st.Theme;
        var accent = Theme.AccentOf(t);
        var screen = new Grid { Width = W, Height = H, ClipToBounds = true };
        screen.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = wallpaper != null ? new ImageBrush(wallpaper) { Stretch = Stretch.UniformToFill }
                : new LinearGradientBrush(Color.FromRgb((byte)(accent.R * 0.55), (byte)(accent.G * 0.55), (byte)(accent.B * 0.55)), Color.FromRgb(0x12, 0x13, 0x1A), 45),
            BorderBrush = Ink.A(0x33), BorderThickness = new Thickness(1),
        });
        // Fond des docks et de la barre : uni (sombre) ou verre (clair)
        byte shade = (byte)(255 * (1 - Math.Clamp(t.Darkness, 0, 0.6)));
        double round = Math.Clamp(t.Roundness, 0.1, 1.4);
        Brush rimBrush = t.RimAccent ? new SolidColorBrush(accent) : new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255));
        Color Surface(double opacity)
        {
            double a = (t.Surface is "glass" or "gloss" && !t.Light ? 0.28 : 0.85) * Math.Clamp(opacity, 0.12, 1);
            if (t.Light) { var light = Glass.LightBase(accent, t.ColorTint, t.Darkness); return Color.FromArgb((byte)(255 * a), light.R, light.G, light.B); }
            var baseColor = t.Surface is "glass" or "gloss" ? Color.FromRgb(shade, shade, shade) : Color.FromRgb(0x24, 0x25, 0x2C);
            return Color.FromArgb((byte)(255 * a), baseColor.R, baseColor.G, baseColor.B);
        }
        Border Dot(double size, bool accentDot = false) => new()
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 4 * round), Margin = new Thickness(1.2, 0, 1.2, 0),
            Background = accentDot ? new SolidColorBrush(accent) : Ink.For(t, 0xD0), VerticalAlignment = VerticalAlignment.Center,
        };

        if (t.BarMode != "bar" || st.BarItems == null)
        {
            // Dock au milieu et deux petits docks dans les coins
            var dock = new Border
            {
                Height = Math.Clamp(9 * t.DockIcon / 58, 7, 12) + 6, CornerRadius = new CornerRadius(6 * round), Padding = new Thickness(4, 0, 4, 0), Background = new SolidColorBrush(Surface(1)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 5),
                BorderBrush = rimBrush, BorderThickness = new Thickness(0.6),
            };
            var dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            for (int i = 0; i < 6; i++) dots.Children.Add(Dot(Math.Clamp(9 * t.DockIcon / 58, 7, 12), i == 0));
            dock.Child = dots;
            screen.Children.Add(dock);
            foreach (var side in new[] { HorizontalAlignment.Left, HorizontalAlignment.Right })
                screen.Children.Add(new Border
                {
                    Width = 22, Height = 11, CornerRadius = new CornerRadius(Math.Min(5.5, 5 * round)), Background = new SolidColorBrush(Surface(1)),
                    BorderBrush = rimBrush, BorderThickness = new Thickness(0.6),
                    HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(6, 0, 6, 6),
                });
            return Wrap(screen);
        }

        // La barre : hauteur, position, forme, largeur, opacité, liseré, puis ses éléments par ancre
        double h = Math.Round(t.BarHeight / 48 * 13), m = t.BarShape == "floating" ? 4 : 0, cell = h / 2;
        bool top = t.BarPosition == "top", fit = t.BarWidth == "fit";
        var bar = new Grid
        {
            Height = h, Margin = new Thickness(m, top ? m : 0, m, top ? 0 : m),
            VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom,
            HorizontalAlignment = fit ? HorizontalAlignment.Center : HorizontalAlignment.Stretch,
        };
        bar.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(m > 0 ? Math.Min(h / 2, h / 2.6 * round) : 0), Background = new SolidColorBrush(Surface(t.BarOpacity)),
            BorderThickness = new Thickness(t.BarBorder == "none" ? 0 : 0.8),
            BorderBrush = t.BarBorder == "accent" ? new SolidColorBrush(accent) : rimBrush,
        });
        if (t.BarTint > 0)
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(m > 0 ? Math.Min(h / 2, h / 2.6 * round) : 0), Background = new SolidColorBrush(Color.FromArgb((byte)(90 * t.BarTint), accent.R, accent.G, accent.B)) });

        var groups = new Grid { Margin = new Thickness(3, 0, 3, 0) };
        foreach (var (anchor, align) in new[] { ("left", HorizontalAlignment.Left), ("center", HorizontalAlignment.Center), ("right", HorizontalAlignment.Right) })
        {
            var g = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = align, VerticalAlignment = VerticalAlignment.Center };
            foreach (var i in st.BarItems.Where(i => i.Anchor == anchor))
            {
                if (i.Type == BarTypes.Flex) continue;
                if (i.Gap > 0) g.Children.Add(new Border { Width = Math.Min(i.Gap, 3) * cell * 0.5 });
                double d = Math.Max(4, h * 0.5);
                switch (i.Type)
                {
                    case BarTypes.Widget:
                        g.Children.Add(new Border { Width = Math.Clamp(i.Span, 3, 8) * cell * 0.75, Height = d * 0.8, CornerRadius = new CornerRadius(2), Background = Ink.For(t, 0x70), Margin = new Thickness(1.2, 0, 1.2, 0) });
                        break;
                    case BarTypes.Separator:
                        g.Children.Add(new Border { Width = 0.8, Height = d, Background = Ink.For(t, 0x60), Margin = new Thickness(1.5, 0, 1.5, 0) });
                        break;
                    case BarTypes.Pinned:
                    case BarTypes.Running:
                        for (int k = 0; k < (i.Type == BarTypes.Pinned ? 3 : 2); k++)
                        {
                            g.Children.Add(Dot(d, k == 0 && i.Type == BarTypes.Pinned));
                            if (t.BarLabels && i.Type == BarTypes.Running) g.Children.Add(new Border { Width = d * 1.6, Height = d * 0.35, Background = Ink.For(t, 0x60), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 2, 0) });
                        }
                        break;
                    case BarTypes.Clock:
                        g.Children.Add(new Border { Width = d * 2, Height = d * 0.5, Background = Ink.For(t, 0xC0), Margin = new Thickness(1.2, 0, 1.2, 0) });
                        break;
                    case BarTypes.Search:
                        g.Children.Add(new Border { Width = d, Height = d, CornerRadius = new CornerRadius(d / 2), BorderThickness = new Thickness(1), BorderBrush = Ink.For(t, 0xD0), Margin = new Thickness(1.2, 0, 1.2, 0) });
                        break;
                    default:
                        g.Children.Add(Dot(d * (i.Type == BarTypes.Apps ? 1 : 0.6), i.Type == BarTypes.Apps));
                        break;
                }
            }
            groups.Children.Add(g);
        }
        if (fit)
        {
            // Ajustée au contenu : un seul groupe, centré
            var all = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
            foreach (var g in groups.Children.OfType<StackPanel>().ToList()) { groups.Children.Remove(g); g.HorizontalAlignment = HorizontalAlignment.Left; all.Children.Add(g); }
            bar.Children.Add(all);
        }
        else bar.Children.Add(groups);
        screen.Children.Add(bar);
        return Wrap(screen);

        static FrameworkElement Wrap(Grid g) => new Border { CornerRadius = new CornerRadius(8), Child = g, ClipToBounds = true };
    }

    // =================================================================== Personnaliser

    private static readonly (string name, string hex)[] Presets =
    {
        ("Bleu", "#5B7CFA"), ("Indigo", "#7C6BFA"), ("Violet", "#B06BFA"), ("Rose", "#F25C9A"), ("Rouge", "#F2545B"),
        ("Orange", "#F59E3B"), ("Jaune", "#E8C33A"), ("Vert", "#3FC27A"), ("Turquoise", "#2EC4C9"), ("Gris", "#9AA3B5"),
    };

    /// <summary>
    /// Les onglets « Apparence », « Dock et barre », « Bureau » « Fenêtres » et « Île et notifications ». Chaque réglage s'applique tout
    /// de suite à tout le bureau et aux aperçus (aperçu en direct). <paramref name="rebuild"/> reconstruit les onglets
    /// (après « Par défaut », une nouvelle police…).
    /// </summary>
    private static List<(string name, string glyph, UIElement body)> Customize(Window w, Func<ThemeSettings> get, Action<ThemeSettings> set,
        Func<List<BarItem>?> getItems, Func<string?> getWallpaper, Action<string?> setWallpaper, Action rebuild, Action onEditLayout, Action onReset)
    {
        var t = get();
        var chip = (Style)Application.Current.Resources["Chip"];
        var dim = DimText;
        var refresh = new List<Action>();
        void Preview() { Theme.Apply(t); foreach (var r in refresh) r(); }
        string Pct(double v) => $"{Math.Round(v * 100)} %";

        var pages = new List<(string name, string glyph, UIElement body)>();
        StackPanel panel = null!;
        void Page(string name, string glyph, string subtitle) { panel = new StackPanel(); panel.Children.Add(PageHeader(name, subtitle)); pages.Add((name, glyph, panel)); }

        // =========================================================== Apparence
        Page("Apparence", "", "La couleur et la matière des docks, des volets et des widgets.");
        panel.Children.Add(LiveHolder(() => DockScene(t, getWallpaper()), refresh));

        // --- Couleur du thème ---
        var colorName = new TextBlock { FontSize = 13, Foreground = dim, Margin = new Thickness(0, 0, 0, 8) };
        var swatches = new WrapPanel();
        void ShowName()
        {
            colorName.Text = t.Accent == "windows" ? T("Couleur de Windows (suit tes réglages Windows)")
                : T(Presets.FirstOrDefault(p => p.hex.Equals(t.Accent, StringComparison.OrdinalIgnoreCase)).name ?? "") is { Length: > 0 } n ? n : T("Perso ({0})", t.Accent);
        }
        void Refresh()
        {
            swatches.Children.Clear();
            foreach (var (name, hex) in Presets) swatches.Children.Add(Swatch(name, (Color)ColorConverter.ConvertFromString(hex), null, t.Accent.Equals(hex, StringComparison.OrdinalIgnoreCase), () => Pick(hex)));
            swatches.Children.Add(Swatch("Couleur de Windows", Theme.WindowsAccent() ?? Theme.DefaultAccent, "", t.Accent == "windows", () => Pick("windows")));
            bool custom = t.Accent != "windows" && !Presets.Any(p => p.hex.Equals(t.Accent, StringComparison.OrdinalIgnoreCase));
            swatches.Children.Add(Swatch("Couleur perso…", custom ? Theme.AccentOf(t) : Ink.Of(t.Light, 0x30), "", custom, AskCustom));
            ShowName();
        }
        void Pick(string accent) { t.Accent = accent; Preview(); Refresh(); }
        void AskCustom()
        {
            var answer = InputWindow.Ask(w, "Couleur perso", "Code couleur (par ex. #FF8800) :", Theme.Hex(Theme.AccentOf(t)));
            if (answer == null) return;
            var hex = answer.Trim();
            if (!hex.StartsWith('#')) hex = "#" + hex;
            try { var c = (Color)ColorConverter.ConvertFromString(hex); Pick(Theme.Hex(c)); }
            catch { MessageBox.Show(w, T("Ce code couleur n'est pas reconnu.\nExemple : #FF8800"), "Nacre"); }
        }
        Refresh();
        panel.Children.Add(Card("Couleur du thème", null, colorName, swatches));

        // --- Matière : verre liquide, uni ou ombré ---
        panel.Children.Add(Card("Fond des docks et widgets", "En uni ou ombré, la teinte sombre, la couleur et les reflets ci-dessous s'appliquent aussi.",
            TextChips("surface", new[] { ("Verre liquide", "glass"), ("Verre brillant", "gloss"), ("Uni", "solid"), ("Légèrement ombré", "shaded") }, t.Surface, v => { t.Surface = v; Preview(); })));
        panel.Children.Add(Card("Couleur des textes", "Noirs : les docks, les volets, les menus et les fenêtres de Nacre deviennent clairs. L'horloge du bureau garde sa propre couleur.",
            TextChips("ink", new[] { ("Blancs", "0"), ("Noirs", "1") }, t.Light ? "1" : "0", v => { t.Light = v == "1"; Preview(); })));
        panel.Children.Add(Card("Verre liquide", null,
            SliderRow("Transparence", 0, 1, t.Clarity, Pct, v => { t.Clarity = v; Preview(); }),
            SliderRow("Flou", 0, 60, t.Blur, v => $"{Math.Round(v)}", v => { t.Blur = v; Preview(); }),
            SliderRow("Teinte sombre", 0, 0.6, t.Darkness, Pct, v => { t.Darkness = v; Preview(); }),
            SliderRow("Couleur dans le verre", 0, 1, t.ColorTint, Pct, v => { t.ColorTint = v; Preview(); }),
            SliderRow("Reflets et liseré", 0, 1, t.Rim, Pct, v => { t.Rim = v; Preview(); }),
            SubLabel("Couleur du liseré"),
            TextChips("rimcolor", new[] { ("Lumineux", "0"), ("Couleur du thème", "1") }, t.RimAccent ? "1" : "0", v => { t.RimAccent = v == "1"; Preview(); }),
            SliderRow("Arrondi des coins", 0.1, 1.4, t.Roundness, Pct, v => { t.Roundness = v; Preview(); }),
            SliderRow("Ombre", 0, 1, t.Shadow, Pct, v => { t.Shadow = v; Preview(); })));

        // --- Police et animations ---
        var uiInstalled = new HashSet<string>(Fonts.SystemFontFamilies.Select(f => f.Source), StringComparer.OrdinalIgnoreCase);
        var uiFonts = new List<(string label, string value)>();
        foreach (var (label, family) in new[] { ("Segoe UI", "Segoe UI"), ("Bahnschrift", "Bahnschrift"), ("Georgia", "Georgia"), ("Consolas", "Consolas"), ("Cascadia", "Cascadia Code"), ("Arial", "Arial"), ("Verdana", "Verdana") })
            if (uiInstalled.Contains(family)) uiFonts.Add((label, family));
        if (!uiFonts.Any(f => f.value.Equals(t.UiFont, StringComparison.OrdinalIgnoreCase))) uiFonts.Add((t.UiFont, t.UiFont));
        var uiFontRow = TextChips("uifont", uiFonts.ToArray(), t.UiFont, v => { t.UiFont = v; Preview(); }, showFont: true);
        var otherUiFont = OtherFontButton();
        otherUiFont.Click += (_, _) =>
        {
            var answer = InputWindow.Ask(w, "Police de l'interface", "Nom d'une police installée (par ex. Arial Black) :", t.UiFont);
            if (answer == null) return;
            var name = uiInstalled.FirstOrDefault(f => f.Equals(answer.Trim(), StringComparison.OrdinalIgnoreCase));
            if (name == null) { MessageBox.Show(w, T("Cette police n'est pas installée sur ce PC."), "Nacre"); return; }
            t.UiFont = name;
            Preview();
            rebuild(); // la nouvelle police apparaît dans la liste
        };
        uiFontRow.Children.Add(otherUiFont);
        // Une pastille qui traverse la piste : le mouvement choisi, tout de suite
        var ball = new Border { Width = 26, Height = 26, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), RenderTransform = new TranslateTransform() };
        ball.SetResourceReference(Border.BackgroundProperty, "Accent");
        var motionDemo = new Border { Width = 330, Height = 38, Background = Ink.A(0x14), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0), Cursor = System.Windows.Input.Cursors.Hand, ToolTip = T("Clique pour revoir le mouvement"), Child = ball };
        bool ballRight = false;
        void ShapeBall() { double k = Math.Clamp(t.Roundness, 0.1, 1); ball.CornerRadius = new CornerRadius(13 * k); motionDemo.CornerRadius = new CornerRadius(19 * k); }
        void PlayMotion() { ballRight = !ballRight; Motion.Run((TranslateTransform)ball.RenderTransform, TranslateTransform.XProperty, Motion.Grow, ballRight ? 250 : 0); }
        ShapeBall();
        refresh.Add(ShapeBall);
        motionDemo.MouseLeftButtonDown += (_, e) => e.Handled = true; // ne déplace pas la fenêtre
        motionDemo.MouseLeftButtonUp += (_, _) => PlayMotion();
        panel.Children.Add(Card("Police et animations", null,
            SubLabel("Police de l'interface"), uiFontRow,
            SubLabel("Animations"),
            TextChips("animations", new[] { ("Normales", "normal"), ("Réduites", "reduced"), ("Aucune", "none") }, t.Animations, v => { t.Animations = v; Preview(); }),
            new TextBlock { Text = T("Réduites : pas de rebond ni de ressort. Aucune : tout change d'un coup."), Opacity = 0.6, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) },
            SubLabel("Caractère des mouvements"),
            TextChips("motion", Motion.Characters.Select(c => (c.Name, c.Id)).ToArray(), t.Motion, v => { t.Motion = v; Preview(); PlayMotion(); }), motionDemo));

        // --- Par défaut ---
        var reset = Ui.Button("Tout remettre par défaut");
        reset.Margin = new Thickness(0, 4, 0, 0);
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        reset.Click += (_, _) =>
        {
            onReset(); // l'aperçu d'une disposition de style essayé s'efface
            var fresh = new ThemeSettings();
            set(fresh);
            Theme.Apply(fresh);
            rebuild();
        };
        panel.Children.Add(reset);
        panel.Children.Add(new TextBlock { Text = T("Remet tout le style par défaut : couleur, verre, dock, barre, horloge et île."), Opacity = 0.6, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });

        // =========================================================== Dock et barre
        Page("Dock et barre", "", "Choisis entre le dock façon Mac et la barre façon Windows, puis règle-les.");

        var dockGroup = new StackPanel();
        var barGroup = new StackPanel();
        var modeRow = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        modeRow.ColumnDefinitions.Add(new ColumnDefinition());
        modeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        modeRow.ColumnDefinitions.Add(new ColumnDefinition());
        var showOther = new Button { Style = (Style)Application.Current.Resources["Flat"], HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(4, 4, 4, 4), Margin = new Thickness(0, 0, 0, 10) };
        bool otherOpen = false;
        Border? dockCard = null, barCard = null;

        FrameworkElement ModeCard(string mode, string title, string subtitle)
        {
            var thumbTheme = t.Copy();
            thumbTheme.BarMode = mode;
            var thumb = new Viewbox { Width = 120, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 12, 0), Child = StyleThumb(new NacreStyle { Theme = thumbTheme, BarItems = mode == "bar" ? getItems() ?? BarLayout.Default() : null }) };
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold });
            text.Children.Add(new TextBlock { Text = subtitle, FontSize = 12, Foreground = dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            var inner = new DockPanel();
            DockPanel.SetDock(thumb, Dock.Left);
            inner.Children.Add(thumb);
            inner.Children.Add(text);
            var card = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(12), BorderThickness = new Thickness(2), Child = inner };
            if (mode == "dock") dockCard = card; else barCard = card;
            var b = new Button { Style = (Style)Application.Current.Resources["Flat"], Content = card, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            b.Click += (_, _) => { if (t.BarMode == mode) return; t.BarMode = mode; otherOpen = false; Preview(); ShowMode(); };
            return b;
        }

        void ShowMode()
        {
            bool bar = t.BarMode == "bar";
            foreach (var (card, on) in new[] { (dockCard, !bar), (barCard, bar) })
            {
                if (card == null) continue;
                if (on) card.SetResourceReference(Border.BorderBrushProperty, "Accent"); else card.BorderBrush = Ink.A(0x1C);
                card.Background = on ? Ink.A(0x16) : Ink.A(0x0A);
            }
            dockGroup.Visibility = !bar || otherOpen ? Visibility.Visible : Visibility.Collapsed;
            barGroup.Visibility = bar || otherOpen ? Visibility.Visible : Visibility.Collapsed;
            showOther.Content = new TextBlock
            {
                FontSize = 12, Foreground = dim, TextDecorations = TextDecorations.Underline,
                Text = otherOpen ? T("Masquer les réglages du style non utilisé")
                    : bar ? T("Voir aussi les réglages du dock (pas utilisé en ce moment)") : T("Voir aussi les réglages de la barre (pas utilisée en ce moment)"),
            };
        }
        showOther.Click += (_, _) => { otherOpen = !otherOpen; ShowMode(); };

        var dockMode = ModeCard("dock", "Dock", "Façon Mac : un dock au milieu et deux petits docks dans les coins.");
        var barMode = ModeCard("bar", "Barre", "Façon Windows : une seule barre, en haut ou en bas, à disposer comme tu veux.");
        Grid.SetColumn(barMode, 2);
        modeRow.Children.Add(dockMode);
        modeRow.Children.Add(barMode);
        panel.Children.Add(modeRow);
        panel.Children.Add(new TextBlock { Text = T("Le dock et la barre gardent chacun leurs réglages : tu peux passer de l'un à l'autre sans rien perdre."), Opacity = 0.6, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });

        // L'aperçu suit le style choisi : le dock (taille, grossissement, verre) ou la barre (forme, couleur, disposition)
        panel.Children.Add(LiveHolder(() => t.BarMode == "bar" ? BarScene(t, getItems(), getWallpaper()) : DockScene(t, getWallpaper()), refresh));
        refresh.Add(() =>
        {
            // Les vignettes des deux styles suivent aussi la couleur et la matière
            if (dockCard?.Child is DockPanel dp && dp.Children[0] is Viewbox vb1) { var th = t.Copy(); th.BarMode = "dock"; vb1.Child = StyleThumb(new NacreStyle { Theme = th }); }
            if (barCard?.Child is DockPanel bp && bp.Children[0] is Viewbox vb2) { var th = t.Copy(); th.BarMode = "bar"; vb2.Child = StyleThumb(new NacreStyle { Theme = th, BarItems = getItems() ?? BarLayout.Default() }); }
        });

        // --- Réglages du dock ---
        dockGroup.Children.Add(Card("Dock", null,
            SubLabel("Taille des icônes"),
            Chips("size", new[] { ("Petite", 48.0), ("Moyenne", 58.0), ("Grande", 68.0), ("Très grande", 76.0) }, t.DockIcon, v => { t.DockIcon = v; Preview(); }),
            SubLabel("Grossissement au survol"),
            Chips("mag", new[] { ("Aucun", 1.0), ("Léger", 1.18), ("Moyen", 1.3), ("Fort", 1.45) }, t.Magnify, v => { t.Magnify = v; Preview(); }),
            SwitchRow("Aperçu des fenêtres au survol d'une icône", null, t.DockPreviews, v => { t.DockPreviews = v; Preview(); })));
        dockGroup.Children.Add(Card("Affichage du dock", null,
            Chips("hide", new[] { ("Se cache quand une fenêtre passe dessous", 1.0), ("Toujours visible", 0.0) }, t.AutoHideDock ? 1 : 0, v => { t.AutoHideDock = v > 0.5; Preview(); }),
            SubLabel("Pour faire ressortir le dock caché, poser la souris tout en bas de l'écran…"),
            TextChips("reveal", new[] { ("Juste sous le dock", "dock"), ("N'importe où en bas", "edge") }, t.DockReveal, v => { t.DockReveal = v; Preview(); }),
            SubLabel("Petits docks (corbeille, son, réseau…)"),
            TextChips("corners", new[] { ("Se cachent comme le dock", "1"), ("Toujours visibles", "0") }, t.AutoHideCorners ? "1" : "0", v => { t.AutoHideCorners = v == "1"; Preview(); })));
        dockGroup.Children.Add(Card("Applis du dock", null, DockAppsEditor(dim)));

        // --- Réglages de la barre ---
        var barHeightRow = SliderRow("Hauteur", 36, 72, t.BarHeight, v => $"{Math.Round(v)} px", v => { t.BarHeight = Math.Round(v); Preview(); });
        var barIconRow = SliderRow("Taille des icônes", 20, 40, t.BarIcon, v => $"{Math.Round(v)} px", v => { t.BarIcon = Math.Round(v); Preview(); });
        // Taille de la barre : comme le dock, des tailles toutes faites (hauteur + icônes), puis les curseurs pour affiner
        var barSizes = Chips("barsize", new[] { ("Petite", 40.0), ("Moyenne", 48.0), ("Grande", 56.0), ("Très grande", 64.0) }, t.BarHeight, v =>
        {
            double icon = v switch { 40 => 24, 48 => 28, 56 => 32, _ => 36 };
            // Les curseurs suivent (ils enregistrent aussi la valeur dans le thème)
            ((Grid)barHeightRow).Children.OfType<Slider>().First().Value = v;
            ((Grid)barIconRow).Children.OfType<Slider>().First().Value = icon;
            t.BarHeight = v; t.BarIcon = icon; Preview();
        });
        barGroup.Children.Add(Card("Barre : place et forme", null,
            SubLabel("Position"),
            TextChips("barpos", new[] { ("Bas", "bottom"), ("Haut", "top") }, t.BarPosition, v => { t.BarPosition = v; Preview(); }),
            SubLabel("Forme"),
            TextChips("barshape", new[] { ("Collée", "docked"), ("Flottante", "floating") }, t.BarShape, v => { t.BarShape = v; Preview(); }),
            SliderRow("Marge du bord (flottante)", 0, 24, Math.Min(24, t.BarMargin), v => $"{Math.Round(v)} px", v => { t.BarMargin = Math.Round(v); Preview(); }),
            SubLabel("Largeur"),
            TextChips("barwidth", new[] { ("Tout l'écran", "full"), ("Ajustée au contenu", "fit") }, t.BarWidth, v => { t.BarWidth = v; Preview(); }),
            SubLabel("Taille de la barre"), barSizes, barHeightRow, barIconRow));
        barGroup.Children.Add(Card("Barre : applis et affichage", null,
            SubLabel("Applis"),
            TextChips("barlabels", new[] { ("Icônes seules", "0"), ("Icônes et noms", "1") }, t.BarLabels ? "1" : "0", v => { t.BarLabels = v == "1"; Preview(); }),
            SwitchRow("Regrouper les fenêtres d'une même appli", null, t.BarGroupWindows, v => { t.BarGroupWindows = v; Preview(); }),
            SubLabel("Affichage de la barre"),
            Chips("barhide", new[] { ("Se cache quand une fenêtre passe dessous", 1.0), ("Toujours visible", 0.0) }, t.BarAutoHide ? 1 : 0, v => { t.BarAutoHide = v > 0.5; Preview(); })));
        var editLayout = Ui.Button("Modifier la disposition…");
        editLayout.Margin = new Thickness(0, 8, 0, 0);
        editLayout.HorizontalAlignment = HorizontalAlignment.Left;
        editLayout.Click += (_, _) => onEditLayout();
        barGroup.Children.Add(Card("Apparence de la barre", null,
            SliderRow("Transparence", 0, 1, 1 - t.BarOpacity, Pct, v => { t.BarOpacity = 1 - v; Preview(); }),
            SliderRow("Couleur dans la barre", 0, 1, t.BarTint, Pct, v => { t.BarTint = v; Preview(); }),
            SubLabel("Liseré"),
            TextChips("barborder", new[] { ("Aucun", "none"), ("Fin", "thin"), ("Couleur du thème", "accent") }, t.BarBorder, v => { t.BarBorder = v; Preview(); })));
        barGroup.Children.Add(Card("Disposition de la barre", "Enregistre tes réglages, ferme les paramètres et ouvre l'éditeur de la barre.", editLayout));

        panel.Children.Add(dockGroup);
        panel.Children.Add(barGroup);
        panel.Children.Add(showOther);
        ShowMode();

        // =========================================================== Bureau
        Page("Bureau", "", "Le fond d'écran et la grande horloge du bureau.");
        panel.Children.Add(LiveHolder(() => ClockScene(t, getWallpaper()), refresh));

        // --- Fond du bureau ---
        var wpWindows = new RadioButton { Style = chip, GroupName = "wp" + w.GetHashCode(), Content = T("Fond d'écran Windows"), IsChecked = t.BackdropNow.Length == 0 && getWallpaper() == null };
        var wpCustom = new RadioButton { Style = chip, GroupName = "wp" + w.GetHashCode(), Content = T("Image perso…"), IsChecked = t.BackdropNow.Length == 0 && getWallpaper() != null };
        var wpAmbiance = new RadioButton { Style = chip, GroupName = "wp" + w.GetHashCode(), Content = T("Fond de l'ambiance"), IsChecked = t.BackdropNow.Length > 0, Visibility = t.Backdrop.Length > 0 ? Visibility.Visible : Visibility.Collapsed };
        // Choisir son propre fond le garde même si l'ambiance en a un
        void Keep(bool mine) { if (t.Backdrop.Length > 0) t.KeepWallpaper = mine; Preview(); }
        wpAmbiance.Checked += (_, _) => Keep(false);
        var wpLabel = new TextBlock { Text = getWallpaper() is string wpPath ? Path.GetFileName(wpPath) : "", FontSize = 12, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = dim };
        wpWindows.Checked += (_, _) => { setWallpaper(null); wpLabel.Text = ""; Keep(true); };
        wpCustom.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog { Title = T("Image de fond du bureau"), Filter = "Images|*.jpg;*.jpeg;*.png;*.webp;*.bmp" };
            if (dlg.ShowDialog(w) == true) { setWallpaper(dlg.FileName); wpLabel.Text = Path.GetFileName(dlg.FileName); Keep(true); }
            else if (t.BackdropNow.Length > 0) wpAmbiance.IsChecked = true;
            else if (getWallpaper() == null) wpWindows.IsChecked = true;
        };
        panel.Children.Add(Card("Fond du bureau", "L'image perso ne remplace que le fond de Nacre : celui de Windows ne change pas.", Ui.Row(wpAmbiance, wpWindows, wpCustom, wpLabel)));

        // --- Horloge ---
        var installed = new HashSet<string>(Fonts.SystemFontFamilies.Select(f => f.Source), StringComparer.OrdinalIgnoreCase);
        var fonts = new List<(string label, string value)>();
        foreach (var (label, family) in new[] { ("Segoe UI", "Segoe UI"), ("Variable", "Segoe UI Variable Display"), ("Bahnschrift", "Bahnschrift"), ("Georgia", "Georgia"), ("Consolas", "Consolas"), ("Cascadia", "Cascadia Code"), ("Impact", "Impact") })
            if (installed.Contains(family)) fonts.Add((label, family));
        if (!fonts.Any(f => f.value.Equals(t.ClockFont, StringComparison.OrdinalIgnoreCase))) fonts.Add((t.ClockFont, t.ClockFont));
        var fontRow = TextChips("font", fonts.ToArray(), t.ClockFont, v => { t.ClockFont = v; Preview(); }, showFont: true);
        var otherFont = OtherFontButton();
        otherFont.Click += (_, _) =>
        {
            var answer = InputWindow.Ask(w, "Police de l'horloge", "Nom d'une police installée (par ex. Arial Black) :", t.ClockFont);
            if (answer == null) return;
            var name = installed.FirstOrDefault(f => f.Equals(answer.Trim(), StringComparison.OrdinalIgnoreCase));
            if (name == null) { MessageBox.Show(w, T("Cette police n'est pas installée sur ce PC."), "Nacre"); return; }
            t.ClockFont = name;
            Preview();
            rebuild(); // la nouvelle police apparaît dans la liste
        };
        fontRow.Children.Add(otherFont);
        var clockColors = new WrapPanel();
        void RefreshClockColors()
        {
            clockColors.Children.Clear();
            clockColors.Children.Add(Swatch("Blanc", Colors.White, null, t.ClockColor.Equals("#FFFFFF", StringComparison.OrdinalIgnoreCase), () => PickClock("#FFFFFF")));
            clockColors.Children.Add(Swatch("Couleur du thème", Theme.AccentOf(t), "", t.ClockColor == "accent", () => PickClock("accent")));
            foreach (var (name, hex) in Presets) clockColors.Children.Add(Swatch(name, (Color)ColorConverter.ConvertFromString(hex), null, t.ClockColor.Equals(hex, StringComparison.OrdinalIgnoreCase), () => PickClock(hex)));
            bool custom = t.ClockColor != "accent" && !t.ClockColor.Equals("#FFFFFF", StringComparison.OrdinalIgnoreCase) && !Presets.Any(p => p.hex.Equals(t.ClockColor, StringComparison.OrdinalIgnoreCase));
            Color customColor = Ink.Of(t.Light, 0x30);
            if (custom) try { customColor = (Color)ColorConverter.ConvertFromString(t.ClockColor); } catch { }
            clockColors.Children.Add(Swatch("Couleur perso…", customColor, "", custom, AskClockColor));
        }
        void PickClock(string color) { t.ClockColor = color; Preview(); RefreshClockColors(); }
        void AskClockColor()
        {
            var answer = InputWindow.Ask(w, "Couleur de l'horloge", "Code couleur (par ex. #FF8800) :", t.ClockColor.StartsWith('#') ? t.ClockColor : "#FFFFFF");
            if (answer == null) return;
            var hex = answer.Trim();
            if (!hex.StartsWith('#')) hex = "#" + hex;
            try { var c = (Color)ColorConverter.ConvertFromString(hex); PickClock(Theme.Hex(c)); }
            catch { MessageBox.Show(w, T("Ce code couleur n'est pas reconnu.\nExemple : #FF8800"), "Nacre"); }
        }
        RefreshClockColors();
        panel.Children.Add(Card("Horloge", null,
            SliderRow("Taille", 60, 260, t.ClockSize, v => $"{Math.Round(v)}", v => { t.ClockSize = Math.Round(v); Preview(); }),
            SubLabel("Police"), fontRow,
            SubLabel("Épaisseur"),
            TextChips("weight", new[] { ("Très fine", "Thin"), ("Fine", "Light"), ("Normale", "Normal"), ("Grasse", "Bold") }, t.ClockWeight, v => { t.ClockWeight = v; Preview(); }),
            SubLabel("Couleur"), clockColors,
            SubLabel("Format"),
            TextChips("format", new[] { ("14:05", "24"), ("14:05:32", "24s"), ("2:05 PM", "12") }, t.ClockFormat, v => { t.ClockFormat = v; Preview(); }),
            SwitchRow("Date sous l'heure", null, t.ClockDate, v => { t.ClockDate = v; Preview(); })));

        // =========================================================== Fenêtres
        Page("Fenêtres", "\uE737", "Passer d'une fenêtre à l'autre, les ranger et les habiller.");
        panel.Children.Add(Card("Alt + Tab", null,
            SwitchRow("Carrousel de Nacre", "Éteint, Alt + Tab redevient celui de Windows.", t.AltTab, v => { t.AltTab = v; Preview(); }),
            Hint("Garde Alt enfoncé : Tab, les flèches ou la molette font défiler, Maj + Tab revient en arrière. Relâche Alt pour ouvrir la fenêtre choisie. Échap annule, Suppr ferme la fenêtre.")));
        panel.Children.Add(Card("Vue d'ensemble", null,
            SwitchRow("Vue d'ensemble de Nacre", "Windows + Tab étale toutes tes fenêtres à l'écran. Éteinte, c'est la vue des tâches de Windows.", t.Overview, v => { t.Overview = v; Preview(); }),
            SwitchRow("Bouton dans le dock", "Dans la barre, il s'ajoute et se retire avec « Modifier la disposition… ».", t.OverviewButton, v => { t.OverviewButton = v; Preview(); }),
            Hint("Clique sur une fenêtre pour l'ouvrir, sur sa croix pour la fermer, ou tape son nom pour la trouver.")));
        panel.Children.Add(Card("Bureaux virtuels", null,
            SwitchRow("Bureaux virtuels de Nacre", "Le bureau glisse quand tu changes, des points montrent où tu es. Éteints, Windows reprend ses bureaux et ses raccourcis.", t.Desktops, v => { t.Desktops = v; Preview(); }),
            SwitchRow("Points dans le dock", "Dans la barre, ils s'ajoutent et se retirent avec « Modifier la disposition… ».", t.DesktopsButton, v => { t.DesktopsButton = v; Preview(); }),
            Hint(VirtualDesktops.Available
                ? "Ctrl + Windows + ← ou → : bureau voisin. Ctrl + Windows + D : nouveau bureau. Ctrl + Windows + F4 : fermer le bureau. Dans la vue d'ensemble, glisse une fenêtre sur un bureau pour l'y envoyer."
                : "Cette version de Windows n'est pas reconnue : Windows garde ses bureaux virtuels.")));
        panel.Children.Add(LiveHolder(() => WindowsScene(t, getWallpaper()), refresh));
        panel.Children.Add(Card("Rangement", null,
            SwitchRow("Zones de Nacre", "Glisse une fenêtre en tenant Maj : les zones s'affichent, lâche-la dans l'une d'elles. Près du bord entre deux zones, elle prend les deux. Sans Maj, l'accrochage de Windows reste.", t.Snap, v => { t.Snap = v; Preview(); }),
            SubLabel("Forme des zones"),
            TextChips("snaplayout", new[] { ("Automatique", "auto") }.Concat(SnapZones.Layouts.Select(l => (l.Name, l.Id))).ToArray(), t.SnapLayout, v => { t.SnapLayout = v; Preview(); }),
            Hint("Automatique : des tiers sur un écran très large, des moitiés sinon."),
            SwitchRow("Windows + flèches par Nacre", "Éteint, Windows reprend ces raccourcis.", t.SnapKeys, v => { t.SnapKeys = v; Preview(); }),
            Hint("Windows + ← ou → : moitié de l'écran, appuie encore pour un tiers puis deux tiers. Windows + ↑ agrandit, Windows + ↓ rend la taille d'avant ou réduit la fenêtre.")));
        panel.Children.Add(Card("Habillage", "Seul le cadre change, par Windows lui-même : l'intérieur des applis n'est pas touché.",
            SwitchRow("Contour de la fenêtre active", "Un fin contour à la couleur de l'ambiance autour de la fenêtre où tu travailles.", t.WindowBorder, v => { t.WindowBorder = v; Preview(); }),
            SwitchRow("Coins selon l'ambiance", "Ronds, petits ou droits, comme les panneaux de Nacre. Éteint, ce sont ceux de Windows.", t.WindowCorners, v => { t.WindowCorners = v; Preview(); }),
            Hint("Barres de titre teintées et remplacement complet de l'accrochage de Windows : dans « Options avancées ».")));
        string? motionFocus = null; // le choix qu'on vient de changer : l'aperçu ne rejoue que lui
        panel.Children.Add(LiveHolder(() => { var scene = MotionScene(t, getWallpaper(), motionFocus); motionFocus = null; return scene; }, refresh));
        panel.Children.Add(Card("Animations des fenêtres", "Les fenêtres des autres applis s'ouvrent, se ferment et se réduisent au rythme de l'ambiance. Seule leur image bouge : l'intérieur des applis n'est pas touché.",
            SwitchRow("Animations de Nacre", "Éteintes, ce sont celles de Windows. Coupées toutes seules pendant un jeu ou une vidéo en plein écran.", t.WindowAnimations, v => { t.WindowAnimations = v; Preview(); }),
            SubLabel("Ouverture et fermeture"),
            TextChips("winopen", WindowFxMath.OpenStyles.Select(o => (T(o.Name), o.Id)).ToArray(), t.WindowOpenStyle, v => { t.WindowOpenStyle = v; motionFocus = "open"; Preview(); }),
            Hint("Selon l'ambiance : Nacre grandit avec un petit rebond, Aurore monte doucement, Rétro s'ouvre en quelques images."),
            SubLabel("Réduction vers le dock ou la barre"),
            TextChips("winmin", WindowFxMath.MinimizeStyles.Select(o => (o.Id == "fly" && Advanced.IsRunning("anim.genie") ? T("Vole vers l'icône (génie)") : T(o.Name), o.Id)).ToArray(), t.WindowMinimizeStyle, v => { t.WindowMinimizeStyle = v; motionFocus = "min"; Preview(); }),
            SwitchRow("Rangement et agrandissement en douceur", "La fenêtre glisse jusqu'à sa place : zones avec Maj, Windows + flèches, bouton Agrandir.", t.WindowPlaceAnimation, v => { t.WindowPlaceAnimation = v; Preview(); }),
            Hint("Effet génie, sortie de l'icône et bascule en fermant : dans « Options avancées ». Le réglage « Animations » (normales, réduites, aucune) compte aussi.")));
        // =========================================================== Outils
        Page("Outils", "\uE90F", "Fichiers, menus, volume, luminosité, capture d'écran et presse-papiers.");
        panel.Children.Add(Card("Explorateur de fichiers", null,
            SwitchRow("Explorateur de Nacre", "Windows + E, l'Explorateur du dock et les dossiers ouverts depuis Nacre s'ouvrent dans sa fenêtre. Éteint, c'est celui de Windows.", t.FileExplorer, v => { t.FileExplorer = v; Preview(); }),
            Hint("Espace : voir un fichier en grand sans l'ouvrir. Ctrl + Z : annuler la dernière action. Supprimer met à la corbeille."),
            Hint("Pour les dossiers ouverts par les autres applis : « Options avancées ».")));
        panel.Children.Add(Card("Menus clic droit", null,
            SwitchRow("Menus complets de Nacre", "Sur le bureau et dans l'explorateur de Nacre. Éteint : un menu court sur le bureau, et celui de Windows sur les fichiers.", t.Menus, v => { t.Menus = v; Preview(); }),
            Hint("Les lignes ajoutées par tes autres applis sont dans « Autres applis ». Maj + clic droit sur un fichier ouvre directement le menu de Windows."),
            Hint("Dans les autres applis, les menus restent ceux de Windows : Nacre ne peut pas les changer proprement.")));
        panel.Children.Add(Card("Volume et luminosité", "Le niveau s'affiche dans l'île, en haut de l'écran, à la place de l'indicateur de Windows.",
            SwitchRow("Touches de volume par Nacre", "Éteint, c'est l'indicateur de Windows. Pendant un jeu ou une vidéo en plein écran, Windows garde ces touches.", t.VolumeOsd, v => { t.VolumeOsd = v; Preview(); }),
            SwitchRow("Luminosité au clavier", "Ctrl + Windows + ↑ ou ↓ montent ou baissent la luminosité de l'écran, par crans de 10 %.", t.BrightnessKeys, v => { t.BrightnessKeys = v; Preview(); }),
            Hint(Brightness.Available == false
                ? "Cet écran ne se règle pas depuis l'ordinateur : utilise ses propres boutons."
                : "Un curseur de luminosité est aussi dans les réglages rapides. Un écran de PC fixe se règle par son câble : certains écrans ne l'acceptent pas.")));
        var light = App.Current.Settings.Light;
        // Un curseur qu'on glisse : une seule fois, quand il s'arrête
        var lightSoon = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        lightSoon.Tick += (_, _) => { lightSoon.Stop(); App.Current.Settings.Save(); App.Current.ApplyLight(); };
        void Light(Action change) { change(); lightSoon.Stop(); lightSoon.Start(); }
        var lightRows = new StackPanel { Visibility = light.Schedule ? Visibility.Visible : Visibility.Collapsed };
        foreach (var row in new[]
        {
            SliderRow("Le jour", 0, 100, light.Day, v => $"{Math.Round(v)} %", v => Light(() => light.Day = (int)Math.Round(v))),
            SliderRow("À partir de", 0, 95, light.DayAt / 15.0, v => LevelMath.HourText((int)Math.Round(v) * 15), v => Light(() => light.DayAt = (int)Math.Round(v) * 15)),
            SliderRow("La nuit", 0, 100, light.Night, v => $"{Math.Round(v)} %", v => Light(() => light.Night = (int)Math.Round(v))),
            SliderRow("À partir de", 0, 95, light.NightAt / 15.0, v => LevelMath.HourText((int)Math.Round(v) * 15), v => Light(() => light.NightAt = (int)Math.Round(v) * 15)),
        }) lightRows.Children.Add(row);
        panel.Children.Add(Card("Luminosité selon l'heure", null,
            SwitchRow("Changer toute seule", "L'écran s'adoucit le soir et remonte le matin. Entre les deux, tu règles ce que tu veux : Nacre n'y touche pas avant l'heure suivante.", light.Schedule,
                v => { Light(() => light.Schedule = v); lightRows.Visibility = v ? Visibility.Visible : Visibility.Collapsed; }),
            lightRows));
        panel.Children.Add(Card("Capture d'écran", null,
            SwitchRow("Outil de capture de Nacre", "Impr écran ou Windows + Maj + S : choisis une zone, une fenêtre ou tout l'écran. Éteint, c'est l'outil de Windows.", t.CaptureTool, v => { t.CaptureTool = v; Preview(); }),
            Hint("La capture est copiée et enregistrée dans Images › Captures d'écran. Clique sur la vignette pour l'annoter : stylo, surligneur, flèche, cadre, recadrer.")));
        panel.Children.Add(Card("Presse-papiers", null,
            SwitchRow("Historique de Nacre", "Windows + V : les 30 derniers textes, images et fichiers copiés, avec une recherche. Éteint, c'est celui de Windows.", t.ClipboardHistory, v => { t.ClipboardHistory = v; Preview(); }),
            Hint("Tout reste sur ce PC. Les épingles sont gardées (chiffrées pour ton compte Windows), le reste s'efface quand Nacre s'arrête. Ce qu'un gestionnaire de mots de passe copie n'est jamais gardé.")));

        // =========================================================== Île et notifications
        Page("Île et notifications", "", "La Dynamic Island en haut de l'écran et les bulles de notification.");
        panel.Children.Add(LiveHolder(() => IslandScene(t, getWallpaper()), refresh));
        panel.Children.Add(Card("Dynamic Island", null,
            SwitchRow("Dynamic Island", "Elle sort quand la souris touche le haut de l'écran, au milieu — même en y glissant un fichier.", t.IslandEnabled, v => { t.IslandEnabled = v; Preview(); }),
            SubLabel("Ce qu'elle montre"),
            SwitchRow("Musique en cours", null, t.IslandMusic, v => { t.IslandMusic = v; Preview(); }),
            SwitchRow("Étagère à fichiers", null, t.IslandShelf, v => { t.IslandShelf = v; Preview(); }),
            SwitchRow("Raccourcis d'applis", null, t.IslandApps, v => { t.IslandApps = v; Preview(); }),
            SliderRow("Zone qui la fait sortir", 120, 900, t.IslandZone, v => $"{Math.Round(v)} px", v => { t.IslandZone = Math.Round(v); Preview(); })));
        panel.Children.Add(Card("Notifications", null,
            SwitchRow("Cloche dans le petit dock", null, t.NotifBell, v => { t.NotifBell = v; Preview(); }),
            SwitchRow("Bulles en haut à droite (à la place de celles de Windows)", null, t.NotifToasts, v => { t.NotifToasts = v; Preview(); })));

        return pages;

        // ------------------------------------------------------------ petits éléments

        TextBlock Hint(string text) => new() { Text = T(text), FontSize = 12, Foreground = dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        Button OtherFontButton() => new()
        {
            Style = (Style)Application.Current.Resources["Flat"], Margin = new Thickness(0, 0, 6, 6),
            Content = new Border { CornerRadius = new CornerRadius(15), Padding = new Thickness(14, 6, 14, 6), Background = Ink.A(0x26), Child = new TextBlock { Text = T("Autre police…"), FontSize = 13 } },
        };

        FrameworkElement SliderRow(string label, double min, double max, double value, Func<double, string> format, Action<double> onChange)
        {
            var name = new TextBlock { Text = label, FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
            var shown = new TextBlock { Text = format(value), FontSize = 13, Foreground = dim, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };
            var slider = new Slider { Style = (Style)Application.Current.Resources["ThemeSlider"], Minimum = min, Maximum = max, Value = value, Margin = new Thickness(12, 0, 12, 0) };
            slider.ValueChanged += (_, e) => { shown.Text = format(e.NewValue); onChange(e.NewValue); };
            var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
            Grid.SetColumn(slider, 1);
            Grid.SetColumn(shown, 2);
            row.Children.Add(name);
            row.Children.Add(slider);
            row.Children.Add(shown);
            return row;
        }

        StackPanel Chips(string group, (string label, double value)[] choices, double current, Action<double> onPick)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (label, value) in choices)
            {
                var rb = new RadioButton { Style = chip, GroupName = group + w.GetHashCode(), Content = label, IsChecked = Math.Abs(value - current) < 0.01 };
                rb.Checked += (_, _) => onPick(value);
                row.Children.Add(rb);
            }
            return row;
        }

        WrapPanel TextChips(string group, (string label, string value)[] choices, string current, Action<string> onPick, bool showFont = false)
        {
            var row = new WrapPanel();
            foreach (var (label, value) in choices)
            {
                var rb = new RadioButton { Style = chip, GroupName = group + w.GetHashCode(), IsChecked = value.Equals(current, StringComparison.OrdinalIgnoreCase) };
                // Le nom de chaque police est écrit dans cette police
                rb.Content = showFont ? new TextBlock { Text = label, FontFamily = new FontFamily(value) } : label;
                rb.Checked += (_, _) => onPick(value);
                row.Children.Add(rb);
            }
            return row;
        }

        static Button Swatch(string tip, Color color, string? glyph, bool selected, Action onClick)
        {
            var dot = new Border
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = new SolidColorBrush(color),
                Child = glyph == null ? null : new TextBlock
                {
                    Text = glyph, FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = 13, Foreground = color.A < 0xFF ? Ink.Full : Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            var ring = new Border
            {
                Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Padding = new Thickness(3),
                BorderThickness = new Thickness(2), BorderBrush = selected ? Ink.Full : Brushes.Transparent, Child = dot,
            };
            var b = new Button { Style = (Style)Application.Current.Resources["Flat"], Content = ring, ToolTip = tip, Margin = new Thickness(0, 0, 6, 6) };
            b.Click += (_, _) => onClick();
            return b;
        }
    }
}
