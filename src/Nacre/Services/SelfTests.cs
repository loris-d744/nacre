namespace Nacre.Services;

/// <summary>Petites vérifications de la logique pure, lancées par <c>Nacre.exe --tests fichier</c>.</summary>
public static class SelfTests
{
    private static BarItem It(string id, string type, string anchor, int gap = 0, int span = 2) =>
        new() { Id = id, Type = type, Anchor = anchor, Gap = gap, Span = span };

    /// <summary>pinned = 6 cases ; running = 2 cases par fenêtre (<paramref name="windows"/> fenêtres) ; sinon Span.</summary>
    private static Func<BarItem, int> Spans(int windows = 4) => i => i.Type switch
    {
        BarTypes.Pinned => 6,
        BarTypes.Running => 2 * windows,
        BarTypes.Flex => 0,
        _ => i.Span,
    };

    private static BarPlace P(BarArrangement a, string id) => a.Places.First(p => p.Id == id);

    private static bool Overlap(IEnumerable<BarPlace> places, out string detail)
    {
        var l = places.Where(p => p.Span > 0).OrderBy(p => p.Start).ToList();
        for (int i = 1; i < l.Count; i++)
            if (l[i].Start < l[i - 1].Start + l[i - 1].Span) { detail = $"{l[i - 1]} chevauche {l[i]}"; return true; }
        detail = "";
        return false;
    }

    private static (string, bool, string) Check(string name, Func<string?> body)
    {
        try { var err = body(); return (name, err == null, err ?? ""); }
        catch (Exception ex) { return (name, false, ex.GetType().Name + " : " + ex.Message); }
    }

    private static string? Eq<T>(T actual, T expected, string what) =>
        EqualityComparer<T>.Default.Equals(actual, expected) ? null : $"{what} : {actual} au lieu de {expected}";

    public static IEnumerable<(string name, bool ok, string detail)> Run()
    {
        yield return Check("Welcome_TourNewsOrNothing", () =>
            Eq(Welcome.What(""), Welcome.Kind.Tour, "première fois") ?? Eq(Welcome.What(null), Welcome.Kind.News, "vient de la v1.3.2")
            ?? Eq(Welcome.What("1.3"), Welcome.Kind.News, "ancienne") ?? Eq(Welcome.What(Welcome.News), Welcome.Kind.None, "déjà vu") ?? Eq(Welcome.What("1.9"), Welcome.Kind.None, "plus récent"));
        yield return Check("Screens_EdgesOfPrimaryOnly", () =>
            // Principal 1920×1080 ; d'autres écrans autour (à gauche, au-dessus, dessous, à droite et plus haut)
            Eq(Screens.AtTop(960, 0, 1920), true, "haut du principal") ?? Eq(Screens.AtTop(960, -400, 1920), false, "écran au-dessus")
            ?? Eq(Screens.AtTop(-500, 0, 1920), false, "écran à gauche") ?? Eq(Screens.AtTop(2500, 0, 1920), false, "écran à droite")
            ?? Eq(Screens.AtBottom(960, 1079, 1920, 1080), true, "bas du principal") ?? Eq(Screens.AtBottom(960, 1300, 1920, 1080), false, "écran dessous")
            ?? Eq(Screens.AtBottom(2500, 1079, 1920, 1080), false, "écran plus grand à droite") ?? Eq(Screens.AtBottom(-10, 1079, 1920, 1080), false, "écran à gauche"));
        yield return Check("Screens_OtherScale", () =>
        {
            static Native.NativeMethods.RECT Rc(int l, int t, int r, int b) => new() { Left = l, Top = t, Right = r, Bottom = b };
            // Écran à 150 % à côté d'un principal à 100 % : Windows nous montre la fenêtre plus petite qu'en vrai
            var v = Screens.ToOurs(Rc(3015, 300, 4185, 1485), Rc(3000, 300, 4200, 1500), Rc(2000, 200, 2800, 1000));
            var same = Screens.ToOurs(Rc(107, 100, 893, 693), Rc(100, 100, 900, 700), Rc(100, 100, 900, 700));
            return Eq(v, Rc(2010, 200, 2790, 990), "150 %") ?? Eq(same, Rc(107, 100, 893, 693), "même échelle");
        });
        yield return Check("Snap_OtherMonitorPlaces", () =>
        {
            // Écran de gauche, en coordonnées négatives, plus haut que le principal : chaque zone reste dedans et elles ne se chevauchent pas
            var work = new Native.NativeMethods.RECT { Left = -2560, Top = -300, Right = 0, Bottom = 1100 };
            foreach (var l in SnapZones.Layouts)
            {
                var z = SnapZones.Place(SnapZones.Resolve(l.Id, 2560, 1440), work);
                foreach (var r in z) if (r.Left < work.Left || r.Top < work.Top || r.Right > work.Right || r.Bottom > work.Bottom || r.Right <= r.Left || r.Bottom <= r.Top) return $"{l.Id} : une zone sort de l'écran";
            }
            return null;
        });
        yield return Check("Clipboard_ImagesStayLight", () =>
        {
            var l = new ClipList();
            l.Add(new ClipItem { Kind = ClipKind.Text, Key = "t", Text = "texte" });
            var pin = l.Add(new ClipItem { Kind = ClipKind.Image, Key = "p", Png = new byte[30 << 20] });
            l.Pin(pin, true);
            for (int i = 0; i < 8; i++) l.Add(new ClipItem { Kind = ClipKind.Image, Key = "i" + i, Png = new byte[15 << 20] });
            var err = Eq(l.Items.Count(x => x.Kind == ClipKind.Image && !x.Pinned), 4, "images gardées (15 Mo chacune)") ?? Eq(l.Items[0].Key, "i7", "la dernière d'abord")
                ?? Eq(l.Items.Any(x => x.Key == "p"), true, "épingle gardée") ?? Eq(l.Items.Any(x => x.Key == "t"), true, "texte gardé");
            l.Add(new ClipItem { Kind = ClipKind.Image, Key = "énorme", Png = new byte[70 << 20] });
            return err ?? Eq(l.Items[0].Key, "énorme", "une très grande image reste, seule");
        });
        yield return Check("Guardian_OnlyAfterACrash", () =>
            Eq(Guardian.MustRecover(false, false), true, "plantage") ?? Eq(Guardian.MustRecover(true, false), false, "fermé normalement")
            ?? Eq(Guardian.MustRecover(false, true), false, "un autre Nacre a pris la suite"));
        yield return Check("BugReport_Url", () =>
        {
            var url = BugReport.Url(new("1.4", "Windows 11 25H2 (26300.1)", BugReport.ScreenText(3440, 1440, 120, 2), "Rétro & co", "Dock"));
            var q = System.Web.HttpUtility.ParseQueryString(new Uri(url).Query);
            return Eq(q["template"], "bug.yml", "modèle") ?? Eq(q["ecran"], "3440×1440, 125 %, 2 écrans", "écran") ?? Eq(q["ambiance"], "Rétro & co", "caractères spéciaux")
                ?? Eq(q.Count, 6, "nombre de champs") ?? Eq(url.StartsWith("https://github.com/loris-d744/nacre/issues/new?"), true, "adresse")
                ?? Eq(BugReport.ScreenText(1280, 720, 96, 1), "1280×720, 100 %", "un écran");
        });
        yield return Check("Settings_DamagedFileKeepsUserSettings", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "nacre-test-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            try
            {
                var f = Path.Combine(dir, "settings.json");
                File.WriteAllText(f, "{\"Language\":\"ru\",\"Theme\":{\"BarMode\":\"bar\"}}"); // fichier de la v1.3.2 : pas de « Seen »
                var s = Settings.LoadFrom(f);
                var err = Eq(s.Language, "ru", "lecture") ?? Eq(s.Seen, null, "vient d'avant l'accueil") ?? Eq(s.Theme.Menus, true, "nouveauté allumée") ?? Eq(s.Theme.BarMode, "bar", "réglage gardé");
                File.WriteAllText(f, "{\"Language\":\"r"); // coupure de courant pendant l'écriture
                s = Settings.LoadFrom(f);
                err ??= Eq(s.Language, "ru", "fichier abîmé : dernière bonne copie") ?? Eq(File.Exists(Path.Combine(dir, "settings.abime.json")), true, "fichier abîmé mis de côté");
                File.WriteAllText(f, "null");
                err ??= Eq(Settings.LoadFrom(f).Language, "ru", "fichier vide");
                File.WriteAllText(f, "{\"Theme\":null,\"Widgets\":null}");
                return err ?? Eq(Settings.LoadFrom(f).Widgets.Count, 0, "listes absentes");
            }
            finally { Directory.Delete(dir, true); }
        });
        yield return Check("Translations_Complete", () =>
        {
            Dictionary<string, string> Read(string code)
            {
                using var st = typeof(SelfTests).Assembly.GetManifestResourceStream($"Nacre.Lang.{code}.json")!;
                return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(st)!;
            }
            static string Slots(string t) => string.Join(",", System.Text.RegularExpressions.Regex.Matches(t, @"\{\d+").Select(m => m.Value).Distinct().Order());
            var en = Read("en");
            foreach (var code in new[] { "en", "zh", "ru" })
            {
                var map = Read(code);
                if (en.Keys.FirstOrDefault(k => !map.ContainsKey(k)) is { } missing) return $"{code} : « {missing} » manque";
                if (map.Keys.FirstOrDefault(k => !en.ContainsKey(k)) is { } extra) return $"{code} : « {extra} » en trop";
                foreach (var (fr, t) in map) if (string.IsNullOrWhiteSpace(t) || Slots(fr) != Slots(t)) return $"{code} : « {fr} » mal traduit";
            }
            return null;
        });
        yield return Check("Arrange_LeftCenterRight", () =>
        {
            var a = BarGrid.Arrange(new[] { It("A", "x", "left"), It("B", "x", "center", 0, 4), It("C", "x", "right", 1) }, Spans(), 40);
            return Eq(P(a, "A").Start, 0, "A") ?? Eq(P(a, "B").Start, 18, "B") ?? Eq(P(a, "C").Start, 38, "C");
        });
        yield return Check("Arrange_Gaps", () =>
        {
            var a = BarGrid.Arrange(new[] { It("A", "x", "left"), It("B", "x", "left", 3) }, Spans(), 40);
            return Eq(P(a, "B").Start, 5, "B");
        });
        yield return Check("Arrange_CenterAvoidsLeft", () =>
        {
            var items = new[] { It("L", "x", "left", 0, 20), It("C", "x", "center", 0, 10) };
            var a = BarGrid.Arrange(items, Spans(), 40);
            if (P(a, "C").Start < 20) return $"centre à {P(a, "C").Start}";
            return Overlap(a.Places, out var d) ? d : null;
        });
        yield return Check("Arrange_Flex_PushesToCenter", () =>
        {
            var items = new[] { It("A", "x", "left"), It("F", BarTypes.Flex, "left", 0, 0), It("B", "x", "left"), It("C", "x", "center", 0, 4) };
            var a = BarGrid.Arrange(items, Spans(), 40);
            return Eq(P(a, "C").Start, 18, "C") ?? Eq(P(a, "B").Start, 15, "B");
        });
        yield return Check("Arrange_Overflow_GroupsRunning", () =>
        {
            var items = new[] { It("A", "x", "left", 0, 6), It("R", BarTypes.Running, "center", 0, 0), It("C", "x", "right", 0, 6) };
            var a = BarGrid.Arrange(items, Spans(20), 40);
            if (a.RunningShown >= 20) return "RunningShown = " + a.RunningShown;
            if (a.Scale != 1) return "Scale = " + a.Scale;
            if (a.Places.Any(p => p.Start + p.Span > 40)) return "une place dépasse 40";
            return Overlap(a.Places, out var d) ? d : null;
        });
        yield return Check("Arrange_Overflow_Labels", () =>
        {
            // Fenêtres avec leur nom : 5 cases chacune, 10 fenêtres ; le bouton « plus » prend 1 case de plus
            var items = new[] { It("A", "x", "left", 0, 6), It("R", BarTypes.Running, "center", 0, 0), It("C", "x", "right", 0, 6) };
            var a = BarGrid.Arrange(items, i => i.Type == BarTypes.Running ? 5 * 10 : i.Span, 40, 5);
            if (a.RunningShown >= 10 || a.RunningShown < 1) return "RunningShown = " + a.RunningShown;
            if (a.Scale != 1) return "Scale = " + a.Scale;
            if (P(a, "R").Span != a.RunningShown * 5 + 1) return $"R : {P(a, "R").Span} cases pour {a.RunningShown} fenêtres";
            if (a.Places.Any(p => p.Start + p.Span > 40)) return "une place dépasse 40";
            return Overlap(a.Places, out var d) ? d : null;
        });
        yield return Check("Arrange_Overflow_Scale", () =>
        {
            var items = new[] { It("A", "x", "left", 0, 20), It("B", "x", "center", 0, 20), It("C", "x", "right", 0, 20) };
            var a = BarGrid.Arrange(items, Spans(), 40);
            if (Math.Abs(a.Scale - 40.0 / 60) > 0.001) return "Scale = " + a.Scale;
            if (a.Places.Max(p => p.Start + p.Span) != 60) return "places non calculées sur 60 cases";
            return Overlap(a.Places, out var d) ? d : null;
        });
        yield return Check("Arrange_SmallScreen_NoOverlap", () =>
        {
            var a = BarGrid.Arrange(BarLayout.Default(), Spans(), 26);
            if (a.RunningShown >= 4) return "pas de regroupement : " + a.RunningShown;
            if (Overlap(a.Places, out var d)) return d;
            double max = 26 / a.Scale + 0.0001;
            return a.Places.Any(p => p.Start < 0 || p.Start + p.Span > max) ? "une place sort de [0, " + max + "]" : null;
        });
        yield return Check("DropAt_SnapsAndKeepsNeighbour", () =>
        {
            var items = new[] { It("A", "x", "left"), It("B", "x", "left", 4), It("C", "x", "left") };
            var r = BarGrid.DropAt(items, "C", 3, Spans(), 40);
            return Eq(r.anchor, "left", "ancre") ?? Eq(r.index, 1, "rang") ?? Eq(r.gap, 1, "écart") ?? Eq(r.nextGapDelta, -3, "delta");
        });
        yield return Check("DropAt_InsidePrevious", () =>
        {
            var items = new[] { It("A", "x", "left", 0, 10), It("B", "x", "left", 0, 2), It("C", "x", "left") };
            var r = BarGrid.DropAt(items, "C", 5, Spans(), 40);
            return Eq(r.index, 1, "rang") ?? Eq(r.gap, 0, "écart") ?? (r.nextGapDelta <= 0 ? null : "delta = " + r.nextGapDelta);
        });
        yield return Check("DropAt_RightAnchor_FreeSpace", () =>
        {
            var x = It("X", "x", "right", 4);
            var items = new[] { x, It("C", "x", "right") };
            var r = BarGrid.DropAt(items, "C", 35, Spans(), 40);
            var e = Eq(r.anchor, "right", "ancre") ?? Eq(r.gap, 1, "écart") ?? Eq(r.nextGapDelta, -3, "delta");
            if (e != null) return e;
            var c = It("C", "x", "right", r.gap);
            x.Gap += r.nextGapDelta;
            var a = BarGrid.Arrange(new[] { c, x }, Spans(), 40);
            return Eq(P(a, "C").Start, 35, "C") ?? Eq(P(a, "X").Start, 38, "X");
        });
        yield return Check("Arrange_FlexBothSides_NoOverlap", () =>
        {
            var items = new[]
            {
                It("A", "x", "left"), It("F1", BarTypes.Flex, "left", 0, 0), It("B", "x", "left"),
                It("C", "x", "right", 0, 30), It("F2", BarTypes.Flex, "right", 0, 0), It("D", "x", "right"),
            };
            var a = BarGrid.Arrange(items, Spans(), 40);
            if (Overlap(a.Places, out var d)) return d;
            return P(a, "B").Start + 2 <= P(a, "C").Start ? null : "B dépasse C";
        });
        yield return Check("DropAt_RightThird", () =>
        {
            var items = new[] { It("A", "x", "left"), It("C", "x", "left") };
            return Eq(BarGrid.DropAt(items, "C", 38, Spans(), 40).anchor, "right", "ancre");
        });
        yield return Check("Sanitize_Null", () =>
            Eq(string.Join(",", BarLayout.Sanitize(null).Select(i => i.Type)), string.Join(",", BarLayout.Default().Select(i => i.Type)), "types"));
        yield return Check("Sanitize_Bad", () =>
        {
            var w = It("w", BarTypes.Widget, "left", 0, 40);
            w.Data["kind"] = "weather";
            var l = BarLayout.Sanitize(new List<BarItem>
            {
                It("a", BarTypes.Apps, "center"), It("z", "inconnu", "left"), It("m", BarTypes.Search, "milieu"),
                It("g", BarTypes.Bell, "right", -2), w, It("c1", BarTypes.Clock, "right", 0, 4), It("c2", BarTypes.Clock, "right", 0, 4),
            });
            return Eq(l.Any(i => i.Type == "inconnu"), false, "type inconnu retiré")
                ?? Eq(l.First(i => i.Id == "m").Anchor, "center", "ancre")
                ?? Eq(l.First(i => i.Id == "g").Gap, 0, "écart")
                ?? Eq(l.First(i => i.Id == "w").Span, 8, "largeur du widget")
                ?? Eq(l.Count(i => i.Type == BarTypes.Clock), 1, "horloges");
        });
        yield return Check("Sanitize_TooMany", () =>
        {
            var many = new List<BarItem> { It("a", BarTypes.Apps, "center") };
            for (int n = 0; n < 3000; n++)
            {
                var w = It("w" + n, BarTypes.Widget, "left", 0, 4); w.Data["kind"] = "weather"; many.Add(w);
                many.Add(It("s" + n, BarTypes.Separator, "right", 0, 1));
                many.Add(It("f" + n, BarTypes.Flex, "right", 0, 0));
            }
            var l = BarLayout.Sanitize(many);
            return Eq(l.Count(i => i.Type == BarTypes.Widget), 8, "widgets")
                ?? Eq(l.Count(i => i.Type is BarTypes.Separator or BarTypes.Flex), 8, "séparateurs et flex")
                ?? (l.Count <= 48 ? null : "plus de 48 éléments")
                ?? Eq(l.Any(i => i.Type == BarTypes.Apps), true, "applis");
        });
        yield return Check("Style_Import_TooMany", () =>
        {
            var arr = string.Join(",", Enumerable.Range(0, 3000).Select(n => "{\"Type\":\"widget\",\"Data\":{\"kind\":\"weather\"}}"));
            var st = Styles.FromJson("{\"Name\":\"x\",\"Theme\":{},\"BarItems\":[" + arr + "]}");
            return st?.BarItems == null ? "style refusé" : Eq(st.BarItems.Count(i => i.Type == BarTypes.Widget), 8, "widgets");
        });
        yield return Check("Sanitize_Empty", () =>
            BarLayout.Sanitize(new()).Any(i => i.Type == BarTypes.Apps) ? null : "pas d'accès aux applis");
        yield return Check("ApplyDrop_KeepsNeighbour", () =>
        {
            var c = It("C", "x", "left");
            var items = new List<BarItem> { It("A", "x", "left"), It("B", "x", "left", 4), c };
            BarGrid.ApplyDrop(items, c, BarGrid.DropAt(items, "C", 3, Spans(), 40));
            var a = BarGrid.Arrange(items, Spans(), 40);
            return Eq(string.Join(",", items.Select(i => i.Id)), "A,C,B", "ordre") ?? Eq(P(a, "C").Start, 3, "C") ?? Eq(P(a, "B").Start, 6, "B");
        });
        yield return Check("Resize_KeepsNeighbour", () =>
        {
            var w = It("W", BarTypes.Widget, "left", 0, 3);
            var items = new List<BarItem> { w, It("B", "x", "left", 4) };
            BarGrid.Resize(items, w, 5);
            var a = BarGrid.Arrange(items, Spans(), 40);
            return Eq(P(a, "W").Span, 5, "largeur") ?? Eq(P(a, "B").Start, 7, "B");
        });
        yield return Check("Remove_ClosesHole", () =>
        {
            // Retirer B : C garde son propre écart (2) et vient se coller après A ; le bouton des applis ne part jamais
            var b = It("B", "x", "left", 1, 3);
            var apps = It("P", BarTypes.Apps, "left");
            var items = new List<BarItem> { It("A", "x", "left"), b, It("C", "x", "left", 2), apps };
            if (!BarGrid.Remove(items, b)) return "B non retiré";
            if (BarGrid.Remove(items, apps)) return "bouton des applis retiré";
            var a = BarGrid.Arrange(items, Spans(), 40);
            return Eq(items.First(i => i.Id == "C").Gap, 2, "écart de C") ?? Eq(P(a, "C").Start, 4, "C") ?? Eq(items.Count, 3, "éléments");
        });
        yield return Check("Widget_BarKinds", () =>
        {
            // Chaque type annoncé existe, et autant de widgets ont un BuildBar qu'il y a de types annoncés
            var unknown = Views.Widget.BarKinds.Where(k => Views.Widget.KindOf(k) == null).ToList();
            if (unknown.Count > 0) return "types inconnus : " + string.Join(",", unknown);
            int withBar = typeof(Views.Widget).Assembly.GetTypes()
                .Count(t => t.IsSubclassOf(typeof(Views.Widget)) && t.GetMethod(nameof(Views.Widget.BuildBar))?.DeclaringType == t);
            return Eq(withBar, Views.Widget.BarKinds.Count, "widgets avec BuildBar");
        });
        yield return Check("Style_Roundtrip", () => WithTemp(path =>
        {
            var s = new Settings { BarItems = BarLayout.Default() };
            s.Theme.Accent = "#123456";
            s.Theme.BarMode = "bar";
            s.Theme.UiFont = "Georgia"; s.Theme.Animations = "none"; s.Theme.Shadow = 0.2;
            Styles.Export(Styles.Capture("x", s), path);
            var st = Styles.Import(path);
            if (st == null) return "import null";
            return Eq(st.Theme.Accent, "#123456", "accent") ?? Eq(st.Theme.BarMode, "bar", "style")
                ?? Eq(st.Theme.UiFont, "Georgia", "police") ?? Eq(st.Theme.Animations, "none", "animations") ?? Eq(st.Theme.Shadow, 0.2, "ombre")
                ?? Eq(string.Join(",", st.BarItems?.Select(i => i.Type) ?? Array.Empty<string>()), string.Join(",", s.BarItems.Select(i => i.Type)), "types");
        }));
        yield return Check("Style_NoPersonalData", () => WithTemp(path =>
        {
            var s = new Settings { SteamApiKey = "CLESTEAMXYZ", SteamId64 = "76561190000000000", WallpaperPath = @"C:\Users\Moi\fond.jpg" };
            s.Notifications.Add(new NotificationRecord { Title = "NOTIFPERSO" });
            s.IslandShelf.Add(@"C:\Users\Moi\ETAGEREPERSO.txt");
            var note = new BarItem { Type = BarTypes.Widget, Anchor = "left", Span = 5 };
            note.Data["kind"] = "note"; note.Data["text"] = "NOTESECRETE";
            var ai = new BarItem { Type = BarTypes.Widget, Anchor = "left", Span = 5 };
            ai.Data["kind"] = "ai"; ai.Data["key"] = "sk-CLEIAXYZ";
            var weather = new BarItem { Type = BarTypes.Widget, Anchor = "left", Span = 5 };
            weather.Data["kind"] = "weather"; weather.Data["city"] = "VILLEPERSO";
            s.BarItems = new List<BarItem> { note, ai, weather, new() { Type = BarTypes.Apps } };
            Styles.Export(Styles.Capture("x", s), path);
            var text = File.ReadAllText(path);
            foreach (var bad in new[] { "SteamApiKey", "SteamId64", "Notifications", "IslandShelf", "CLESTEAMXYZ", "76561190000000000",
                "NOTIFPERSO", "ETAGEREPERSO", "NOTESECRETE", "sk-CLEIAXYZ", "VILLEPERSO", "fond.jpg" })
                if (text.Contains(bad, StringComparison.OrdinalIgnoreCase)) return "le fichier contient " + bad;
            // Le type de chaque mini-widget, lui, est gardé
            return text.Contains("\"note\"") && text.Contains("\"weather\"") ? null : "types des mini-widgets perdus";
        }));
        yield return Check("Style_Import_Bad", () => WithTemp(path =>
        {
            File.WriteAllText(path, "{ \"Name\": \"x\", \"Theme\": { \"Accent\": \"#12");
            if (Styles.Import(path) != null) return "JSON tronqué accepté";
            File.WriteAllText(path, """
                { "Name": "x", "Version": 1,
                  "Theme": { "BarHeight": 500, "Accent": "pas une couleur", "Blur": "beaucoup", "SteamApiKey": "CLE",
                            "UiFont": "a\u0001b", "Animations": "wobbly", "Shadow": 9 },
                  "BarItems": [ { "Type": "inconnu", "Anchor": "left" }, { "Type": "clock", "Anchor": "right", "Span": 4 },
                                { "Type": "widget", "Anchor": "left", "Span": 5, "Data": { "kind": "note", "text": "perso" } } ] }
                """);
            var st = Styles.Import(path);
            if (st == null) return "style valide refusé";
            return Eq(st.Theme.BarHeight, 72.0, "hauteur") ?? Eq(st.Theme.Accent, new ThemeSettings().Accent, "accent")
                ?? Eq(st.Theme.Blur, new ThemeSettings().Blur, "flou")
                ?? Eq(st.Theme.UiFont, "Segoe UI", "police") ?? Eq(st.Theme.Animations, "normal", "animations") ?? Eq(st.Theme.Shadow, 1.0, "ombre")
                ?? Eq(st.BarItems!.Any(i => i.Type == "inconnu"), false, "type inconnu retiré")
                ?? Eq(st.BarItems!.Any(i => i.Type == BarTypes.Clock), true, "heure gardée")
                ?? Eq(st.BarItems!.First(i => i.Type == BarTypes.Widget).Data.ContainsKey("text"), false, "texte de la note retiré");
        }));
        yield return Check("Style_Import_TooBig", () => WithTemp(path =>
        {
            // Un style valide mais suivi d'espaces jusqu'à dépasser 1 Mo : refusé sans être lu
            File.WriteAllText(path, "{ \"Name\": \"x\", \"Theme\": {} }" + new string(' ', (int)Styles.MaxFileBytes));
            return Styles.Import(path) == null ? null : "fichier de plus de 1 Mo accepté";
        }));
        foreach (var t in RunBase()) yield return t;
    }

    // ------------------------------------------------------------ ambiances, mouvements, plein écran, options avancées

    /// <summary>Les tests de la base commune (feuille de route, tâche 1).</summary>
    private static IEnumerable<(string name, bool ok, string detail)> RunBase()
    {
        yield return Check("Ambiance_KeepsLayoutAndChoices", () =>
        {
            foreach (var a in Styles.Ambiances)
            {
                var mine = new ThemeSettings
                {
                    BarMode = "bar", BarPosition = "top", BarHeight = 56, DockIcon = 68, BarTint = 0.3, Animations = "reduced",
                    KeepBackdrop = true, Backdrop = "dunes", ClockFormat = "12", NotifToasts = false, Accent = "#111111", UiFont = "Georgia",
                };
                var t = Styles.MergeTheme(a, mine);
                var err = Eq(t.BarMode, "bar", "barre") ?? Eq(t.BarPosition, "top", "position") ?? Eq(t.BarHeight, 56.0, "hauteur") ?? Eq(t.DockIcon, 68.0, "icônes")
                    ?? Eq(t.BarTint, 0.3, "teinte de la barre") ?? Eq(t.Animations, "reduced", "animations") ?? Eq(t.KeepBackdrop, true, "réglage gardé") ?? Eq(t.Backdrop, "dunes", "fond gardé")
                    ?? Eq(t.ClockFormat, "12", "format") ?? Eq(t.NotifToasts, false, "bulles")
                    ?? Eq(t.Accent, a.Theme.Accent, "accent") ?? Eq(t.UiFont, a.Theme.UiFont, "police") ?? Eq(t.Motion, a.Theme.Motion, "mouvements") ?? Eq(Styles.MergeTheme(a, new ThemeSettings { Backdrop = "dunes" }).Backdrop, a.Theme.Backdrop, "fond de l'ambiance") ?? Eq(Styles.AmbianceOf(t).Name, a.Name, "ambiance retrouvée");
                if (err != null) return a.Name + " : " + err;
                // Chaque ambiance est reconnue, et elle seule
                var found = string.Join(",", Styles.Ambiances.Where(x => Styles.IsCurrent(x, t)).Select(x => x.Name));
                if (found != a.Name) return $"{a.Name} reconnue comme « {found} »";
            }
            return null;
        });
        yield return Check("Layout_KeepsLook", () =>
        {
            var neon = Styles.MergeTheme(Styles.Ambiances.First(a => a.Theme.Backdrop == "retro"), new ThemeSettings());
            foreach (var l in Styles.BuiltIn)
            {
                var t = Styles.MergeTheme(l, neon);
                var err = Eq(t.Accent, neon.Accent, "accent") ?? Eq(t.Surface, neon.Surface, "matière") ?? Eq(t.Backdrop, "retro", "fond") ?? Eq(t.Roundness, neon.Roundness, "arrondi")
                    ?? Eq(t.BarMode, l.Theme.BarMode, "barre") ?? Eq(t.BarPosition, l.Theme.BarPosition, "position") ?? Eq(Styles.IsCurrent(l, t), true, "reconnue");
                if (err != null) return l.Name + " : " + err;
            }
            return null;
        });
        yield return Check("Ambiance_DefaultIsNacre", () =>
            Eq(Styles.IsCurrent(Styles.Ambiances[0], new ThemeSettings()), true, "Nacre = réglages par défaut")
            ?? Eq(new ThemeSettings().Backdrop, "", "fond de l'utilisateur par défaut (mise à jour)"));
        yield return Check("Light_Ink", () =>
        {
            // Textes noirs : éteints par défaut, gardés dans un fichier de style, et un texte noir se lit sur les surfaces claires
            var desert = Styles.Ambiances.First(a => a.Theme.Light);
            var st = Styles.FromJson(Styles.ToJson(Styles.Capture("x", new Settings { Theme = Styles.MergeTheme(desert, new ThemeSettings()) })))!;
            var nacre = Styles.MergeTheme(Styles.Ambiances[0], st.Theme);
            static double Lum(System.Windows.Media.Color c) { static double F(byte v) { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); } return 0.2126 * F(c.R) + 0.7152 * F(c.G) + 0.0722 * F(c.B); }
            static byte Over(byte top, byte alpha, byte under) => (byte)((top * alpha + under * (255 - alpha)) / 255);
            var veil = Views.Glass.LightVeil(Theme.AccentOf(desert.Theme), desert.Theme.Clarity, desert.Theme.ColorTint, desert.Theme.Darkness);
            // Le pire cas : une appli toute noire derrière le verre
            var worst = System.Windows.Media.Color.FromRgb(Over(veil.R, veil.A, 0), Over(veil.G, veil.A, 0), Over(veil.B, veil.A, 0));
            double contrast = (Lum(worst) + 0.05) / (Lum(Views.Ink.Of(true, 0xFF)) + 0.05);
            var ink = Views.Ink.A(0x26);
            Views.Ink.Set(true);
            var black = ink.Color;
            Views.Ink.Set(false);
            return Eq(new ThemeSettings().Light, false, "éteint par défaut") ?? Eq(st.Theme.Light, true, "gardé dans le fichier") ?? Eq(nacre.Light, false, "Nacre redevient sombre")
                ?? Eq(black, Views.Ink.Of(true, 0x26), "l'encre change sur place") ?? Eq(ink.Color, System.Windows.Media.Color.FromArgb(0x26, 255, 255, 255), "et revient")
                ?? (contrast >= 4.5 ? null : $"contraste {contrast:0.0} devant une appli noire (4,5 au moins)");
        });
        yield return Check("Style_OldFile", () =>
        {
            // Un style de la v1.3 (sans ambiance) : lu, appliqué en entier, avec les mouvements et le fond d'avant
            var st = Styles.FromJson("""{ "Name": "Vieux", "Version": 1, "Theme": { "Accent": "#F2545B", "Surface": "solid", "BarMode": "bar", "Roundness": 0.4 } }""");
            if (st == null) return "refusé";
            var t = Styles.MergeTheme(st, Styles.MergeTheme(Styles.Ambiances.First(a => a.Theme.Backdrop == "retro"), new ThemeSettings()));
            return Eq(st.Scope, StyleScope.All, "portée") ?? Eq(t.Accent, "#F2545B", "accent") ?? Eq(t.BarMode, "bar", "barre") ?? Eq(t.Roundness, 0.4, "arrondi")
                ?? Eq(t.Backdrop, "", "fond") ?? Eq(t.Motion, "bouncy", "mouvements") ?? Eq(t.RimAccent, false, "liseré");
        });
        yield return Check("Style_AmbianceRoundtrip", () =>
        {
            var s = new Settings { Theme = Styles.MergeTheme(Styles.Ambiances.First(a => a.Theme.Backdrop == "retro"), new ThemeSettings { KeepBackdrop = false }) };
            s.Theme.KeepBackdrop = true;
            s.AdvancedOn.Add("optionperso");
            var json = Styles.ToJson(Styles.Capture("x", s));
            if (json.Contains("KeepWallpaper") || json.Contains("KeepBackdrop") || json.Contains("optionperso") || json.Contains("Scope")) return "réglage de trop dans le fichier";
            var st = Styles.FromJson(json)!;
            var bad = Styles.FromJson("""{ "Theme": { "Backdrop": "C:\\\\fond.jpg", "Motion": "zigzag", "Roundness": 0 } }""")!;
            return Eq(st.Theme.Backdrop, "retro", "fond") ?? Eq(st.Theme.Motion, "sharp", "mouvements") ?? Eq(st.Theme.Surface, "gloss", "matière") ?? Eq(st.Theme.Roundness, 0.6, "arrondi")
                ?? Eq(bad.Theme.Backdrop, "", "fond inconnu") ?? Eq(bad.Theme.Motion, "bouncy", "mouvements inconnus") ?? Eq(bad.Theme.Roundness, 0.1, "arrondi borné");
        });
        yield return Check("Backdrops_Draw", () =>
        {
            foreach (var id in Backdrops.Ids)
            {
                if (Backdrops.Draw(id, Theme.DefaultAccent, 64, 36) is not System.Windows.Media.Imaging.BitmapSource b) return id + " non dessiné";
                if (b.PixelWidth != 64 || b.PixelHeight != 36 || !b.IsFrozen) return id + " : taille ou image non figée";
            }
            if (Styles.Ambiances.FirstOrDefault(a => a.Theme.Backdrop.Length > 0 && !Backdrops.Ids.Contains(a.Theme.Backdrop)) is { } lost) return lost.Name + " : fond inconnu";
            return Backdrops.Draw("inconnu", Theme.DefaultAccent, 64, 36) == null ? null : "fond inconnu dessiné";
        });
        yield return Check("Wallpapers_Catalog", () =>
        {
            foreach (var ratio in new[] { 4 / 3.0, 16 / 10.0, 16 / 9.0, 3440 / 1440.0, 32 / 9.0 })
            {
                var groups = Wallpapers.For(ratio);
                var all = groups.SelectMany(g => g.Items).Select(x => x.Id).ToList();
                if (all.Count != all.Distinct().Count()) return "un fond en double";
                if (Backdrops.Ids.Except(all).Any() || all.Count != Backdrops.Ids.Count) return "manque : " + string.Join(",", Backdrops.Ids.Except(all));
                if (Eq(groups[ratio >= 2 ? 1 : ^1].Name, Wallpapers.Wide, $"place des ultra-larges à {ratio:0.00}") is { } err) return err;
            }
            var names = typeof(Backdrops).Assembly.GetManifestResourceNames();
            int pictures = names.Count(n => n.StartsWith("Nacre.Fonds.")), small = names.Count(n => n.StartsWith("Nacre.Vignettes."));
            return Eq(small, pictures, "une vignette par image");
        });
        yield return Check("Wallpapers_Words", () =>
        {
            foreach (var (lang, typed, wanted) in new[]
            {
                ("fr", "Montagne", "mountain"), ("fr", "forêts", "forest"), ("fr", "plage au coucher du soleil", "beach sunset"), ("fr", "ville la nuit", "city night"),
                ("fr", "Chats noirs", "cat black"), ("fr", "feu d'artifice", "fireworks"), ("fr", "neon city", "neon city"), ("fr", "aurore boréale", "aurora borealis"),
                ("fr", "ours", "bear"), ("fr", "chevaux", "horse"), ("fr", "L'espace !", "space"), ("en", "fox -cat", "fox cat"),
                ("zh", "山", "mountain"), ("zh", "城市夜晚", "city night"), ("zh", "红色跑车", "red sports car"), ("ru", "Горы", "mountain"), ("ru", "чёрный кот", "black cat"),
            })
            {
                var (text, complete) = SearchWords.FromDictionary(typed, lang);
                if (text != wanted || !complete) return $"« {typed} » donne « {text} »" + (complete ? "" : " (inconnu)");
            }
            if (SearchWords.FromDictionary("zorglub bleu", "fr") is not ("zorglub blue", false)) return "un mot inconnu doit rester et être signalé";
            if (SearchWords.Clean("+tag -x @moi id:3 " + new string('a', 200)).IndexOfAny(new[] { '+', '-', '@', ':' }) >= 0) return "une commande du site est restée";
            if (SearchWords.Answer("{\"responseData\":{\"translatedText\":\"Night. City.\"},\"responseStatus\":200}") != "night city") return "réponse de MyMemory mal lue";
            if (SearchWords.Answer("{\"responseData\":{\"translatedText\":\"MYMEMORY WARNING: YOU USED ALL\"},\"responseStatus\":200}") != null) return "limite de MyMemory prise pour une traduction";
            return SearchWords.Answer("{\"responseData\":{\"translatedText\":null},\"responseStatus\":\"403\"}") == null ? null : "erreur de MyMemory prise pour une traduction";
        });
        yield return Check("Wallpapers_Online", () =>
        {
            static string One(string id = "abc123", string purity = "sfw", string type = "image/jpeg", string host = "w.wallhaven.cc", int w = 3440, long size = 1000) =>
                $"{{\"id\":\"{id}\",\"purity\":\"{purity}\",\"file_type\":\"{type}\",\"dimension_x\":{w},\"dimension_y\":1440,\"file_size\":{size},\"path\":\"https://{host}/full/a.jpg\",\"thumbs\":{{\"original\":\"https://th.wallhaven.cc/a.jpg\"}}}}";
            var json = "{\"data\":[" + string.Join(",", One(), One("png1", type: "image/png"), One(purity: "sketchy"), One(purity: "nsfw", type: "image/png"), One(type: "image/gif"), One(@"..\\x"),
                One(host: "wallhaven.cc.mechant.com"), One(host: "exemple.com"), One(w: 90000), One(size: 1L << 32)) + "],\"meta\":{\"total\":50,\"current_page\":1,\"last_page\":3}}";
            var r = OnlineWallpapers.Parse(json);
            if (string.Join(",", r.Items.Select(x => x.Id)) != "abc123,png1") return "gardées : " + string.Join(",", r.Items.Select(x => x.Id));
            if (r.Total != 50 || r.LastPage != 3) return "nombre de pages";
            foreach (var manga in new[] { true, false })
            {
                var url = OnlineWallpapers.SearchUrl("red car", 2, true, manga, 3440, 1440);
                if (!url.Contains("purity=100") || !url.Contains("q=red%20car") || !url.Contains("ratios=21x9,32x9") || !url.Contains("atleast=3440x1440") || !url.EndsWith("&page=2")) return url;
                if (url.Contains("categories=110") != manga) return "mangas : " + url;
            }
            if (!OnlineWallpapers.Ratios(16 / 9.0).StartsWith("16x9") || !OnlineWallpapers.Ratios(1.6).StartsWith("16x10") || !OnlineWallpapers.Ratios(32 / 9.0).StartsWith("32x9")) return "forme de l'écran";
            if (OnlineWallpapers.IsPicture(System.Text.Encoding.ASCII.GetBytes("<html>pas une image</html>"))) return "une page prise pour une image";
            return OnlineWallpapers.IdOf(@"C:\Images\wallhaven-abc.jpg") == null && OnlineWallpapers.Keep(@"C:\Images\a.jpg") == @"C:\Images\a.jpg" ? null : "une image perso prise pour un téléchargement";
        });
        yield return Check("Wallpapers_Crop", () =>
        {
            foreach (var (iw, ih) in new[] { (3840, 2400), (5120, 2160), (7680, 4320) })
                foreach (var ratio in new[] { 9 / 16.0, 1.6, 16 / 9.0, 3440 / 1440.0, 32 / 9.0 })
                    foreach (var focus in new[] { 0, 0.35, 1 })
                    {
                        var (x, y, w, h) = Wallpapers.Crop(iw, ih, ratio, focus);
                        if (x < 0 || y < 0 || x + w > iw || y + h > ih) return $"{iw}×{ih} à {ratio:0.00} : sort de l'image";
                        if (w != iw && h != ih) return $"{iw}×{ih} à {ratio:0.00} : coupé des deux côtés";
                        if (Math.Abs((double)w / h - ratio) > 0.01) return $"{iw}×{ih} à {ratio:0.00} : déformé ({(double)w / h:0.00})";
                    }
            return Eq(Wallpapers.Crop(3840, 2400, 3.2, 0).y, 0, "haut") ?? Eq(Wallpapers.Crop(3840, 2400, 3.2, 1).y, 1200, "bas")
                ?? Eq(Backdrops.SizeFor("nacre", 3440, 1440), (3440, 1440), "photo à la taille de l'écran") ?? Eq(Backdrops.SizeFor("aurora", 3440, 1440), (1920, 804), "fond dessiné");
        });
        yield return Check("Glass_Readable", () =>
        {
            // Un texte blanc se lit sur n'importe quel fond, et un fond sombre ne change pas
            foreach (var veil in new[] { 0, 0.12, 0.3 })
                for (double b = 0; b <= 1; b += 0.05)
                {
                    double d = Views.Glass.DarkenFor(b, veil, 1), shown = b * (1 - d) * (1 - veil) + veil;
                    double contrast = 1.05 / (Math.Pow((shown + 0.055) / 1.055, 2.4) + 0.05);
                    if (contrast < 4.5) return $"fond {b:0.00}, voile {veil:0.00} : contraste {contrast:0.0}";
                }
            var map = new byte[] { 0, 0, 0, 255 };
            return Eq(Views.Glass.DarkenFor(0.15, 0.1, 1), 0, "fond sombre") ?? Eq(Views.Glass.Brightness(map, 4, 1, new System.Windows.Rect(0, 0, 0.5, 1)), 0, "partie noire")
                ?? Eq(Views.Glass.Brightness(map, 4, 1, new System.Windows.Rect(0.8, 0, 5, 1)), 1, "partie claire, au bord");
        });
        yield return Check("Wallpaper_Upgrade", () =>
        {
            // La v1.4 cachait le fond de l'ambiance quand « Garder » était allumé : on doit toujours voir le sien
            ThemeSettings Read(string json) { var t = System.Text.Json.JsonSerializer.Deserialize<ThemeSettings>(json)!; t.Upgrade(); return t; }
            var kept = Read("""{ "Backdrop": "retro", "KeepWallpaper": true }""");
            var free = Read("""{ "Backdrop": "retro", "KeepWallpaper": false }""");
            var again = Read(System.Text.Json.JsonSerializer.Serialize(new ThemeSettings { Backdrop = "dunes", KeepBackdrop = true }));
            return Eq(kept.Backdrop, "", "son fond") ?? Eq(kept.KeepBackdrop, true, "gardé") ?? Eq(free.Backdrop, "retro", "fond de l'ambiance") ?? Eq(free.KeepBackdrop, false, "pas gardé")
                ?? Eq(again.Backdrop, "dunes", "relu") ?? Eq(again.KeepBackdrop, true, "relu gardé");
        });
        yield return Check("Motion_StartAndEnd", () =>
        {
            foreach (var c in Motion.Characters)
                foreach (var anim in new[] { "normal", "reduced", "none" })
                    foreach (var s in new[] { Motion.Pop, Motion.Grow, Motion.Arrive, Motion.Settle, Motion.Enter, Motion.Exit, Motion.Slide, Motion.Fade })
                    {
                        if (Motion.Progress(s, 1, c, anim) != 1) return $"{c.Id}, {anim} : n'arrive pas";
                        if (anim != "none" && Motion.Progress(s, 0, c, anim) != 0) return $"{c.Id}, {anim} : ne part pas de 0";
                        // Pas de saut visible à l'arrivée d'un ressort
                        if (c.Steps == 0 && s.Curve == Curve.Spring && Math.Abs(1 - Motion.Progress(s, 0.995, c, anim)) > 0.01) return $"{c.Id} : saut à la fin";
                    }
            // Le glissement d'un bureau à l'autre se voit : départ et arrivée en douceur, sans dépasser
            var soft = Motion.Characters[0];
            if (Motion.Progress(Motion.Slide, 0.2, soft, "normal") > 0.05) return "glissement : départ trop brusque";
            if (Math.Abs(Motion.Progress(Motion.Slide, 0.5, soft, "normal") - 0.5) > 0.001) return "glissement : pas à mi-chemin au milieu";
            if (Motion.Progress(Motion.Slide, 0.8, soft, "normal") < 0.95) return "glissement : arrivée trop lente";
            if (Enumerable.Range(0, 101).Max(i => Motion.Progress(Motion.Slide, i / 100.0, soft, "normal")) > 1) return "glissement : dépasse l'arrivée";
            return null;
        });
        yield return Check("Motion_RespectsAnimations", () =>
        {
            double Peak(MotionCharacter c, string anim) => Enumerable.Range(0, 101).Max(i => Motion.Progress(Motion.Pop, i / 100.0, c, anim));
            if (Peak(Motion.Characters[0], "normal") < 1.05) return "pas de rebond en normal";
            foreach (var c in Motion.Characters)
            {
                if (Peak(c, "reduced") > 1.0001) return c.Id + " : rebond en réduites";
                if (Motion.Milliseconds(600, c, "reduced") > 160) return c.Id + " : trop long en réduites";
                if (Motion.Milliseconds(600, c, "none") > 1 || Motion.Progress(Motion.Pop, 0.01, c, "none") != 1) return c.Id + " : bouge encore sans animation";
            }
            var dry = Motion.CharacterOf("stepped");
            int images = Enumerable.Range(0, 101).Select(i => Motion.Progress(Motion.Grow, i / 100.0, dry, "normal")).Distinct().Count();
            return Eq(images, dry.Steps + 1, "images du mouvement sec") ?? Eq(Motion.CharacterOf("inconnu").Id, "bouncy", "caractère inconnu");
        });
        yield return Check("FullScreen_Judge", () =>
        {
            Native.NativeMethods.RECT R(int l, int t, int r, int b) => new() { Left = l, Top = t, Right = r, Bottom = b };
            var screen = R(0, 0, 2560, 1440);
            const long popup = 0x90000000, framed = 0x14CF0000; // sans cadre ; fenêtre ordinaire
            bool J(Native.NativeMethods.RECT w, long style = popup, bool zoomed = false, bool visible = true, long ex = 0, string cls = "UnityWndClass", Native.NativeMethods.RECT? mon = null) =>
                FullScreen.Judge(new FullScreen.Facts(w, mon ?? screen, visible, zoomed, style, ex, cls));
            return Eq(J(screen), true, "jeu sans bordure")
                ?? Eq(J(screen, cls: "Chrome_WidgetWin_1"), true, "vidéo dans un navigateur")
                ?? Eq(J(R(2560, 0, 4480, 1080), mon: R(2560, 0, 4480, 1080)), true, "deuxième écran")
                ?? Eq(J(screen, popup, zoomed: true), true, "agrandie sans cadre (jeu)")
                ?? Eq(J(R(-8, -8, 2568, 1448), framed, zoomed: true), false, "fenêtre agrandie")
                ?? Eq(J(R(0, 0, 2560, 1400)), false, "ne couvre pas tout")
                ?? Eq(J(screen, visible: false), false, "cachée")
                ?? Eq(J(screen, cls: "WorkerW"), false, "bureau Windows")
                ?? Eq(J(screen, cls: "Windows.UI.Core.CoreWindow"), false, "menu Démarrer")
                ?? Eq(J(screen, ex: 0x20), false, "calque traversé par les clics")
                ?? Eq(J(screen, ex: 0x80), false, "fenêtre outil");
        });
        yield return Check("Advanced_OffPausedStopped", () =>
        {
            var calls = new List<bool>();
            bool game = false;
            var chosen = new Settings().AdvancedOn;
            if (chosen.Count > 0) return "une option est allumée par défaut";
            foreach (var real in Advanced.All) if (string.IsNullOrWhiteSpace(real.Risk) || string.IsNullOrWhiteSpace(real.What)) return real.Id + " : explication ou risque manquant";
            var option = new AdvancedOption("test", "x", "x", "x", calls.Add);
            var before = Advanced.All.ToList();
            try
            {
                Advanced.All.Clear();
                Advanced.All.Add(option);
                Advanced.Start(chosen.Contains, () => game);
                if (calls.Count > 0) return "lancée sans avoir été choisie";
                chosen.Add("test"); Advanced.Refresh(); Advanced.Refresh();
                game = true; Advanced.Refresh();
                if (Advanced.IsRunning("test")) return "encore en marche pendant un jeu";
                game = false; Advanced.Refresh();
                Advanced.Stop();
                return Eq(string.Join(",", calls.Select(c => c ? 1 : 0)), "1,0,1,0", "marche, jeu, retour, fermeture");
            }
            finally { Advanced.All.Clear(); Advanced.All.AddRange(before); }
        });
        yield return Check("WindowOrder_RecentFirstMinimizedLast", () =>
        {
            SwitchWindow W(int h, bool min = false) => new(h, "f" + h, min);
            string Ids(IEnumerable<SwitchWindow> l) => string.Join(",", l.Select(w => w.Handle));
            var recent = new List<IntPtr>();
            foreach (int h in new[] { 1, 2, 3, 2, 9 }) WindowOrder.Push(recent, h); // 9 : fermée depuis
            var stacked = new[] { W(5), W(4, true), W(1), W(3, true), W(6), W(2) };
            var l = WindowOrder.Sort(stacked, recent);
            for (int i = 100; i < 300; i++) WindowOrder.Push(recent, i);
            return Eq(Ids(l), "2,1,5,6,3,4", "ordre")
                ?? Eq(WindowOrder.Start(l, 2, false), 1, "fenêtre devant : on commence par la précédente")
                ?? Eq(WindowOrder.Start(l, 77, false), 0, "sur le bureau : la dernière utilisée")
                ?? Eq(WindowOrder.Start(l, 2, true), 5, "Maj : la dernière de la liste")
                ?? Eq(WindowOrder.Start(new[] { W(2) }, 2, false), 0, "une seule fenêtre")
                ?? Eq(WindowOrder.Start(Array.Empty<SwitchWindow>(), 2, false), -1, "aucune fenêtre")
                ?? (recent.Count > 64 ? "la mémoire grossit : " + recent.Count : null);
        });
        yield return Check("Keys_AltTab", () =>
        {
            var down = new HashSet<int>();
            bool leave = false;
            var k = new KeyLogic(down.Contains, () => leave) { AltTab = true, Overview = true };
            string log = "";
            // Comme Windows : l'état des touches change après le passage dans le crochet
            void Press(int vk) { var d = k.Key(vk, true); Note(vk, d); if (!d.Swallow) down.Add(Generic(vk)); }
            void Release(int vk) { var d = k.Key(vk, false); Note(vk, d); down.Remove(Generic(vk)); }
            static int Generic(int vk) => vk switch { KeyLogic.LAlt or KeyLogic.RAlt => KeyLogic.Alt, KeyLogic.LShift => KeyLogic.Shift, KeyLogic.RCtrl => KeyLogic.Ctrl, _ => vk };
            void Note(int vk, KeyDecision d)
            {
                if (d.Swallow && vk is KeyLogic.LAlt or KeyLogic.LShift or KeyLogic.RCtrl or KeyLogic.LWin) log += "COINCÉE ";
                if (d.Command != KeyCommand.None) log += d.Command + " ";
            }
            Press(KeyLogic.LAlt); Press(KeyLogic.Tab); Press(KeyLogic.LShift); var shift = k.Key(KeyLogic.LShift, false); Release(KeyLogic.LShift);
            if (!shift.Mask || shift.Swallow) return "Alt + Maj changerait la langue du clavier";
            Release(KeyLogic.LAlt); Release(KeyLogic.Tab); log = "";
            string Take() { var l = log.Trim(); log = ""; return l; }

            Press(KeyLogic.LAlt); Press(KeyLogic.Tab); Release(KeyLogic.Tab); Release(KeyLogic.LAlt);
            var err = Eq(Take(), "Begin Pick", "appui rapide");
            Press(KeyLogic.LAlt); Press(KeyLogic.LShift); Press(KeyLogic.Tab); Press(KeyLogic.Tab); Release(KeyLogic.LShift); Press(KeyLogic.Right); Press(KeyLogic.Escape); Release(KeyLogic.LAlt);
            err ??= Eq(Take(), "BeginBack Previous Next Cancel", "Maj, flèche, Échap");
            Press(KeyLogic.LAlt); Press(KeyLogic.Tab); Press(KeyLogic.Enter); Release(KeyLogic.LAlt);
            err ??= Eq(Take(), "Begin Pick", "Entrée ne choisit qu'une fois");
            Press(KeyLogic.LAlt); Press(KeyLogic.Tab); down.Remove(KeyLogic.Alt); // Alt relâché sans que Nacre l'ait vu
            err ??= Eq(k.Key(0x41, true).Swallow, false, "la lettre passe") ?? Eq(Take(), "Begin", "avant") ?? Eq(k.Choosing, false, "abandonné");
            down.Clear();
            Press(KeyLogic.RCtrl); Press(KeyLogic.LAlt); Press(KeyLogic.Tab); Release(KeyLogic.Tab); Release(KeyLogic.LAlt); Release(KeyLogic.RCtrl);
            err ??= Eq(Take(), "", "Ctrl+Alt+Tab reste à Windows");
            Press(KeyLogic.Tab); Release(KeyLogic.Tab);
            err ??= Eq(Take(), "", "Tab seul");
            Press(KeyLogic.LWin); Press(KeyLogic.Tab); Press(KeyLogic.Tab); Release(KeyLogic.Tab); Release(KeyLogic.LWin);
            err ??= Eq(Take(), "Overview", "Windows+Tab, sans ouvrir la recherche");
            Press(KeyLogic.LWin); Release(KeyLogic.LWin); Press(KeyLogic.LWin); Press(0x45); Release(0x45); Release(KeyLogic.LWin);
            err ??= Eq(Take(), "WinAlone", "Windows seule, puis Windows+E");
            down.Add(KeyLogic.Alt); Press(KeyLogic.Tab); Release(KeyLogic.Tab); Press(KeyLogic.Tab); Release(KeyLogic.Tab); down.Remove(KeyLogic.Alt);
            err ??= Eq(Take(), "", "Alt pressé devant une fenêtre administrateur : Windows garde la main");
            leave = true;
            Press(KeyLogic.LAlt); Press(KeyLogic.Tab); Release(KeyLogic.Tab); Release(KeyLogic.LAlt);
            err ??= Eq(Take(), "", "laissé à Windows");
            (leave, k.AltTab, k.Overview) = (false, false, false);
            Press(KeyLogic.LAlt); err ??= Eq(k.Key(KeyLogic.Tab, true), default, "interrupteur coupé"); Release(KeyLogic.LAlt);
            Press(KeyLogic.LWin); err ??= Eq(k.Key(KeyLogic.Tab, true), default, "vue d'ensemble coupée"); Release(KeyLogic.LWin);
            return err ?? Eq(Take(), "", "coupés");
        });
        yield return Check("Keys_Desktops", () =>
        {
            var down = new HashSet<int>();
            bool leave = false;
            var k = new KeyLogic(down.Contains, () => leave) { AltTab = true, Overview = true, Desktops = true };
            string log = "";
            void Press(int vk) { var d = k.Key(vk, true); Note(vk, d); if (!d.Swallow) down.Add(Generic(vk)); }
            void Release(int vk) { var d = k.Key(vk, false); Note(vk, d); down.Remove(Generic(vk)); }
            static int Generic(int vk) => vk switch { KeyLogic.LAlt => KeyLogic.Alt, KeyLogic.LShift => KeyLogic.Shift, KeyLogic.RCtrl => KeyLogic.Ctrl, _ => vk };
            void Note(int vk, KeyDecision d)
            {
                if (d.Swallow && vk is KeyLogic.LShift or KeyLogic.RCtrl or KeyLogic.LWin or KeyLogic.LAlt) log += "COINCÉE ";
                if (d.Command != KeyCommand.None) log += d.Command + (d.Mask ? "+vide " : " ");
            }
            string Take() { var l = log.Trim(); log = ""; return l; }

            Press(KeyLogic.RCtrl); Press(KeyLogic.LWin); Press(KeyLogic.Right); Release(KeyLogic.Right); Press(KeyLogic.Left); Release(KeyLogic.Left); Release(KeyLogic.LWin); Release(KeyLogic.RCtrl);
            var err = Eq(Take(), "DeskRight+vide DeskLeft+vide", "Ctrl + Windows + flèches");
            Press(KeyLogic.LWin); Press(KeyLogic.RCtrl); Press(KeyLogic.D); Press(KeyLogic.D); Release(KeyLogic.D); Press(KeyLogic.F4); Release(KeyLogic.F4); Release(KeyLogic.RCtrl); Release(KeyLogic.LWin);
            err ??= Eq(Take(), "DeskNew+vide DeskClose+vide", "D gardée enfoncée : un seul bureau ; puis F4");
            Press(KeyLogic.LWin); Press(KeyLogic.Right); Release(KeyLogic.Right); Release(KeyLogic.LWin);
            err ??= Eq(Take(), "", "Windows + → (sans Ctrl) reste à Windows");
            Press(KeyLogic.RCtrl); Press(KeyLogic.Right); Release(KeyLogic.Right); Release(KeyLogic.RCtrl);
            err ??= Eq(Take(), "", "Ctrl + → reste à l'appli");
            Press(KeyLogic.RCtrl); Press(KeyLogic.LWin); Press(KeyLogic.LShift); Press(KeyLogic.Right); Release(KeyLogic.Right); Release(KeyLogic.LShift); Release(KeyLogic.LWin); Release(KeyLogic.RCtrl);
            err ??= Eq(Take(), "", "avec Maj : Windows");
            leave = true;
            Press(KeyLogic.RCtrl); Press(KeyLogic.LWin); Press(KeyLogic.Right); Release(KeyLogic.Right); Release(KeyLogic.LWin); Release(KeyLogic.RCtrl);
            err ??= Eq(Take(), "", "laissé à Windows (fenêtre administrateur, jeu exclusif)");
            (leave, k.Desktops) = (false, false);
            Press(KeyLogic.RCtrl); Press(KeyLogic.LWin); err ??= Eq(k.Key(KeyLogic.Right, true), default, "interrupteur coupé"); Release(KeyLogic.LWin); Release(KeyLogic.RCtrl);
            return err ?? Eq(Take(), "", "coupé") ?? (down.Count > 0 ? "touches restées enfoncées : " + string.Join(",", down) : null);
        });
        yield return Check("Desks_Math", () =>
            Eq(DeskMath.Step(0, 3, 1), 1, "suivant") ?? Eq(DeskMath.Step(2, 3, 1), -1, "au bout à droite") ?? Eq(DeskMath.Step(0, 3, -1), -1, "au bout à gauche")
            ?? Eq(DeskMath.Step(-1, 3, 1), -1, "bureau inconnu") ?? Eq(DeskMath.Step(1, 3, -1), 0, "précédent")
            ?? Eq(DeskMath.Fallback(0, 3), 1, "fermer le premier : ses fenêtres vont à droite") ?? Eq(DeskMath.Fallback(2, 3), 1, "sinon à gauche")
            ?? Eq(DeskMath.Fallback(0, 1), -1, "le dernier bureau reste") ?? Eq(DeskMath.Fallback(5, 3), -1, "hors liste")
            ?? Eq(DeskMath.Direction(2, 0), -1, "sens gauche") ?? Eq(DeskMath.Direction(0, 2), 1, "sens droite") ?? Eq(DeskMath.Direction(1, 1), 0, "sur place")
            ?? Eq(DeskMath.Name("  Travail ", 0), "Travail", "nom donné") ?? (DeskMath.Name("", 1).Contains('2') ? null : "nom par défaut sans numéro : " + DeskMath.Name("", 1))
            ?? Eq(DeskMath.DotsWidth(1), 20.0, "un point") ?? Eq(DeskMath.DotsWidth(3), 46.0, "trois points")
            ?? (DeskMath.DotsWidth(DeskMath.MaxDots + 5) > DeskMath.DotsWidth(DeskMath.MaxDots) ? "trop de bureaux : l'indicateur s'élargit au lieu d'écrire le nombre" : null));
        yield return Check("Keys_Snap", () =>
        {
            var down = new HashSet<int>();
            bool leave = false, game = false;
            var k = new KeyLogic(down.Contains, () => leave, () => game) { AltTab = true, Overview = true, Desktops = true, Snap = true };
            string log = "";
            void Press(int vk) { var d = k.Key(vk, true); Note(vk, d); if (!d.Swallow) down.Add(Generic(vk)); }
            void Release(int vk) { var d = k.Key(vk, false); Note(vk, d); down.Remove(Generic(vk)); }
            static int Generic(int vk) => vk switch { KeyLogic.LAlt => KeyLogic.Alt, KeyLogic.LShift => KeyLogic.Shift, KeyLogic.RCtrl => KeyLogic.Ctrl, _ => vk };
            void Note(int vk, KeyDecision d)
            {
                if (d.Swallow && vk is KeyLogic.LShift or KeyLogic.RCtrl or KeyLogic.LWin or KeyLogic.LAlt) log += "COINCÉE ";
                if (d.Command != KeyCommand.None) log += d.Command + (d.Mask ? "+vide " : " ");
            }
            string Take() { var l = log.Trim(); log = ""; return l; }

            Press(KeyLogic.LWin); Press(KeyLogic.Left); Release(KeyLogic.Left); Press(KeyLogic.Left); Press(KeyLogic.Left); Release(KeyLogic.Left);
            Press(KeyLogic.Up); Release(KeyLogic.Up); Press(KeyLogic.Down); Release(KeyLogic.Down); Press(KeyLogic.Right); Release(KeyLogic.Right); Release(KeyLogic.LWin);
            var err = Eq(Take(), "SnapLeft+vide SnapLeft+vide SnapUp+vide SnapDown+vide SnapRight+vide", "Windows + flèches (← gardée enfoncée : une seule fois)");
            Press(KeyLogic.RCtrl); Press(KeyLogic.LWin); Press(KeyLogic.Right); Release(KeyLogic.Right); Release(KeyLogic.LWin); Release(KeyLogic.RCtrl);
            err ??= Eq(Take(), "DeskRight+vide", "avec Ctrl : bureau voisin");
            Press(KeyLogic.LWin); Press(KeyLogic.LShift); Press(KeyLogic.Left); Release(KeyLogic.Left); Release(KeyLogic.LShift); Release(KeyLogic.LWin);
            err ??= Eq(Take(), "", "Windows + Maj + ← (autre écran) reste à Windows");
            Press(KeyLogic.Left); Release(KeyLogic.Left);
            err ??= Eq(Take(), "", "← seule reste à l'appli");
            game = true;
            Press(KeyLogic.LWin); Press(KeyLogic.Left); Release(KeyLogic.Left); Release(KeyLogic.LWin);
            err ??= Eq(Take(), "", "jeu en plein écran : Windows");
            (game, leave) = (false, true);
            Press(KeyLogic.LWin); Press(KeyLogic.Up); Release(KeyLogic.Up); Release(KeyLogic.LWin);
            err ??= Eq(Take(), "", "fenêtre administrateur : Windows");
            (leave, k.Snap) = (false, false);
            Press(KeyLogic.LWin); err ??= Eq(k.Key(KeyLogic.Left, true), default, "interrupteur coupé"); Release(KeyLogic.LWin);
            return err ?? Eq(Take(), "", "coupé") ?? (down.Count > 0 ? "touches restées enfoncées : " + string.Join(",", down) : null);
        });
        yield return Check("Snap_Layouts", () =>
        {
            static Native.NativeMethods.RECT R(int l, int t, int r, int b) => new() { Left = l, Top = t, Right = r, Bottom = b };
            var err = Eq(SnapZones.Resolve("auto", 3440, 1440).Id, "thirds", "écran très large : tiers")
                ?? Eq(SnapZones.Resolve("auto", 1920, 1080).Id, "halves", "écran 16:9 : moitiés")
                ?? Eq(SnapZones.Resolve("inconnu", 1280, 720).Id, "halves", "modèle inconnu")
                ?? Eq(SnapZones.Resolve("quarters", 3440, 1440).Id, "quarters", "modèle choisi");
            // Chaque modèle couvre toute la zone de travail, sans trou ni chevauchement, à chaque taille d'écran (dock réservé en bas)
            foreach (var (w, h) in new[] { (1280, 720), (1920, 1080), (2560, 1440), (3440, 1440), (1366, 768) })
                foreach (var layout in SnapZones.Layouts)
                {
                    var work = R(0, 0, w, h - 61);
                    var zones = SnapZones.Place(layout, work);
                    long area = zones.Sum(z => (long)(z.Right - z.Left) * (z.Bottom - z.Top));
                    if (area != (long)w * (h - 61)) return $"{layout.Id} à {w}×{h} : surface {area} au lieu de {(long)w * (h - 61)}";
                    for (int i = 0; i < zones.Length; i++)
                        for (int j = i + 1; j < zones.Length; j++)
                            if (zones[i].Left < zones[j].Right && zones[j].Left < zones[i].Right && zones[i].Top < zones[j].Bottom && zones[j].Top < zones[i].Bottom)
                                return $"{layout.Id} à {w}×{h} : zones {i} et {j} se chevauchent";
                    if (zones.Any(z => z.Left < 0 || z.Top < 0 || z.Right > w || z.Bottom > h - 61)) return $"{layout.Id} à {w}×{h} : zone hors de l'écran";
                }
            // Zone sous la souris, et fusion près du bord commun
            var thirds = SnapZones.Place(SnapZones.Resolve("thirds", 3440, 1440), R(0, 0, 3000, 1000));
            err ??= Eq(SnapZones.Hit(thirds, 500, 500, 40), (0, -1), "milieu du premier tiers")
                ?? Eq(SnapZones.Hit(thirds, 990, 500, 40), (0, 1), "près du bord avec le deuxième : les deux")
                ?? Eq(SnapZones.Hit(thirds, 1010, 500, 40), (1, 0), "de l'autre côté du bord")
                ?? Eq(SnapZones.Hit(thirds, 2500, 500, 40), (2, -1), "dernier tiers")
                ?? Eq(SnapZones.Hit(thirds, 3500, 500, 40), (-1, -1), "hors des zones")
                ?? Eq(SnapZones.Target(thirds, (0, 1)), (Native.NativeMethods.RECT?)R(0, 0, 2000, 1000), "deux tiers")
                ?? Eq(SnapZones.Target(thirds, (-1, -1)), null, "rien de visé");
            var main = SnapZones.Place(SnapZones.Resolve("main", 0, 0), R(0, 0, 1000, 1000));
            err ??= Eq(SnapZones.Hit(main, 610, 495, 40), (1, 2), "les deux petites, l'une sur l'autre")
                ?? Eq(SnapZones.Hit(main, 590, 495, 40), (0, -1), "la grande ne fusionne pas avec une petite (pas tout un côté)");
            return err;
        });
        yield return Check("Snap_Keys", () =>
        {
            var work = new Native.NativeMethods.RECT { Left = 0, Top = 0, Right = 3440, Bottom = 1379 };
            var err = Eq(SnapZones.Next(SnapSpot.None, true), SnapSpot.Left2, "← : moitié gauche")
                ?? Eq(SnapZones.Next(SnapSpot.Left2, true), SnapSpot.Left3, "encore : tiers")
                ?? Eq(SnapZones.Next(SnapSpot.Left3, true), SnapSpot.Left23, "encore : deux tiers")
                ?? Eq(SnapZones.Next(SnapSpot.Left23, true), SnapSpot.Left2, "encore : on recommence")
                ?? Eq(SnapZones.Next(SnapSpot.Left3, false), SnapSpot.None, "→ depuis la gauche : taille d'avant")
                ?? Eq(SnapZones.Next(SnapSpot.Right23, true), SnapSpot.None, "← depuis la droite : taille d'avant")
                ?? Eq(SnapZones.Next(SnapSpot.None, false), SnapSpot.Right2, "→ : moitié droite")
                ?? Eq(SnapZones.Place(SnapSpot.Right3, work).Left, 2293, "tiers droit")
                ?? Eq(SnapZones.Place(SnapSpot.Left23, work).Right, 2293, "deux tiers gauche");
            foreach (var s in Enum.GetValues<SnapSpot>().Where(s => s != SnapSpot.None))
            {
                var r = SnapZones.Place(s, work);
                err ??= Eq(SnapZones.SpotOf(r, work), s, "place reconnue : " + s);
                err ??= Eq(SnapZones.SpotOf(new() { Left = r.Left + 3, Top = r.Top - 2, Right = r.Right - 4, Bottom = r.Bottom + 1 }, work), s, "à quelques pixels près : " + s);
            }
            var c = SnapZones.Centered(work);
            return err ?? Eq(SnapZones.SpotOf(c, work), SnapSpot.None, "au milieu : aucune place")
                ?? Eq((c.Left + c.Right) / 2, 1720, "centrée");
        });
        yield return Check("Frames_Corners", () =>
        {
            ThemeSettings Ambiance(string name) => Styles.Ambiances.First(s => s.Name == name).Theme!;
            return Eq(WindowFrames.CornerOf(Ambiance("Nacre").Roundness), 0, "Nacre : coins de Windows (ronds)")
                ?? Eq(WindowFrames.CornerOf(Ambiance("Aurore").Roundness), 0, "Aurore : ronds")
                ?? Eq(WindowFrames.CornerOf(Ambiance("Rétro").Roundness), 3, "Rétro : petits coins")
                ?? Eq(WindowFrames.CornerOf(0.1), 1, "arrondi au plus bas : coins droits")
                ?? Eq(WindowFrames.ColorRef(System.Windows.Media.Color.FromRgb(0x12, 0x34, 0x56)), 0x563412, "couleur au format de Windows");
        });
        yield return Check("Keys_NormalWindowNotElevated", () =>
            Eq(KeyHook.IsElevated(GetShellWindow()), false, "le bureau de Windows passe pour administrateur")
            ?? Eq(KeyHook.IsWindowsSwitcher(GetShellWindow()), false, "le bureau passe pour l'Alt+Tab de Windows"));
        yield return Check("Carousel_NoOverlapInside", () =>
        {
            var rnd = new Random(7);
            foreach (var (w, h) in new[] { (1100.0, 288.0), (1500.0, 432.0), (1850.0, 560.0) })
                foreach (int n in new[] { 1, 2, 3, 7, 25 })
                {
                    var aspects = Enumerable.Range(0, n).Select(_ => 0.4 + rnd.NextDouble() * 2.6).ToList();
                    double width = WindowLayout.CarouselWidth(aspects, new System.Windows.Size(w, h), 22);
                    if (width > w + 0.01) return $"panneau trop large : {width} pour {w}";
                    for (double at = 0; at <= n - 1; at += 0.25)
                    {
                        var p = WindowLayout.Carousel(aspects, at, new System.Windows.Size(w, h), 22);
                        for (int i = 0; i < n; i++)
                        {
                            var r = p[i].Rect;
                            if (p[i].Opacity > 0 && (r.Left < -0.6 || r.Right > w + 0.6 || r.Top < -0.6 || r.Bottom > h + 0.6)) return $"{n} fenêtres, position {at} : la {i} dépasse";
                            if (i > 0 && p[i - 1].Rect.Right > r.Left) return $"{n} fenêtres, position {at} : {i - 1} et {i} se chevauchent";
                        }
                        if (at % 1 == 0 && (p[(int)at].Opacity < 1 || p[(int)at].Rect.Width < p.Max(x => x.Rect.Height * 0.3))) return $"la fenêtre choisie n'est pas nette ({p[(int)at].Opacity})";
                    }
                }
            return null;
        });
        yield return Check("Overview_NoOverlapInside", () =>
        {
            var rnd = new Random(3);
            foreach (var (sw, sh) in new[] { (1280.0, 720.0), (1920.0, 1080.0), (3440.0, 1440.0), (1080.0, 1920.0) })
                for (int n = 1; n <= 60; n++)
                {
                    var area = new System.Windows.Rect(50, 84, sw - 100, sh - 118);
                    var sizes = Enumerable.Range(0, n).Select(_ => new System.Windows.Size(150 + rnd.NextDouble() * sw, 100 + rnd.NextDouble() * sh)).ToList();
                    double least = 150;
                    var r = WindowLayout.Grid(sizes, area, 30, 34, ref least);
                    if (r.Length != n) return $"{r.Length} places pour {n} fenêtres";
                    for (int i = 0; i < n; i++)
                    {
                        if (Math.Max(r[i].Width, r[i].Height) < 20) return $"{sw}x{sh}, {n} fenêtres : la {i} est invisible ({r[i]})";
                        if (r[i].Left < area.Left - 0.5 || r[i].Right > area.Right + 0.5 || r[i].Top < area.Top - 0.5 || r[i].Bottom > area.Bottom + 0.5) return $"{sw}x{sh}, {n} fenêtres : la {i} dépasse ({r[i]})";
                        if (r[i].Width > sizes[i].Width + 0.5 && r[i].Height > 40.5) return $"la {i} est grossie";
                        for (int j = 0; j < i; j++) if (System.Windows.Rect.Intersect(r[i], r[j]) is { IsEmpty: false } x && x.Width > 0.1 && x.Height > 0.1) return $"{sw}x{sh}, {n} fenêtres : {j} et {i} se chevauchent";
                    }
                }
            return null;
        });
        yield return Check("Overview_Arrows", () =>
        {
            // 3 en haut, 2 en bas
            var r = new[] { (0, 0), (110, 0), (220, 0), (55, 100), (165, 100) }.Select(p => new System.Windows.Rect(p.Item1, p.Item2, 100, 60)).ToArray();
            int N(int from, int dx, int dy) => WindowLayout.Neighbour(r, from, dx, dy);
            return Eq(N(0, 1, 0), 1, "droite") ?? Eq(N(2, 1, 0), 3, "bout de ligne") ?? Eq(N(0, -1, 0), 0, "début") ?? Eq(N(2, 0, 1), 4, "bas") ?? Eq(N(3, 0, -1), 0, "haut")
                ?? Eq(N(4, 0, 1), 4, "tout en bas") ?? Eq(N(-1, 1, 0), 0, "rien de choisi") ?? Eq(WindowLayout.Neighbour(Array.Empty<System.Windows.Rect>(), -1, 1, 0), -1, "aucune");
        });
        // --- Animations des fenêtres (tâche 5) ---
        var winBox = new System.Windows.Rect(400, 200, 1200, 800);
        var iconBox = new System.Windows.Rect(950, 1380, 56, 56);
        var picSize = new System.Windows.Size(1200, 800);
        var allFx = Enum.GetValues<WindowFx>();
        System.Windows.Rect Seen(FxPiece[] p, int n)
        {
            var u = System.Windows.Rect.Empty;
            for (int i = 0; i < n; i++) if (p[i].Opacity > 0 && !p[i].Dest.IsEmpty) u.Union(p[i].Dest);
            return u;
        }
        static bool Near(System.Windows.Rect a, System.Windows.Rect b, double px = 1.01) =>
            Math.Abs(a.Left - b.Left) <= px && Math.Abs(a.Top - b.Top) <= px && Math.Abs(a.Right - b.Right) <= px && Math.Abs(a.Bottom - b.Bottom) <= px;
        yield return Check("WindowFx_EndsAtPlace", () =>
        {
            foreach (var fx in allFx)
            {
                var p = new FxPiece[48];
                WindowFxMath.Frame(fx, 1, picSize, winBox, fx == WindowFx.Move ? new System.Windows.Rect(0, 0, 300, 300) : iconBox, p);
                int n = WindowFxMath.PiecesOf(fx);
                if (!Near(Seen(p, n), winBox)) return $"{fx} : {Seen(p, n)} au lieu de la fenêtre";
                for (int i = 0; i < n; i++) if (p[i].Opacity < 0.999) return $"{fx} : morceau {i} pas opaque ({p[i].Opacity:0.##})";
            }
            return null;
        });
        yield return Check("WindowFx_GoneAtZero", () =>
        {
            foreach (var fx in allFx.Where(f => f != WindowFx.Move))
            {
                var p = new FxPiece[48];
                WindowFxMath.Frame(fx, 0, picSize, winBox, iconBox, p);
                if (!Seen(p, WindowFxMath.PiecesOf(fx)).IsEmpty) return $"{fx} : encore visible à 0";
            }
            return null;
        });
        yield return Check("WindowFx_FlyAndMove", () =>
        {
            var p = new FxPiece[1];
            WindowFxMath.Frame(WindowFx.Fly, 0.01, picSize, winBox, iconBox, p);
            var inIcon = iconBox; inIcon.Inflate(14, 14);
            if (!inIcon.Contains(p[0].Dest)) return $"vole : {p[0].Dest} hors de l'icône";
            if (Math.Abs(p[0].Dest.Width / p[0].Dest.Height - 1.5) > 0.05) return "vole : proportions perdues";
            var old = new System.Windows.Rect(0, 0, 640, 480);
            WindowFxMath.Frame(WindowFx.Move, 0, picSize, winBox, old, p);
            return Near(p[0].Dest, old) ? null : $"rangement : départ {p[0].Dest} au lieu de {old}";
        });
        yield return Check("WindowFx_Genie_NoGaps", () =>
        {
            int n = WindowFxMath.PiecesOf(WindowFx.Genie);
            var p = new FxPiece[n];
            var above = new System.Windows.Rect(950, 4, 56, 56); // barre en haut
            var outer = System.Windows.Rect.Union(winBox, iconBox); outer.Union(above); outer.Inflate(1, 1);
            foreach (var icon in new[] { iconBox, above })
                foreach (var v in new[] { 1, 0.8, 0.55, 0.3, 0.1 })
                {
                    WindowFxMath.Frame(WindowFx.Genie, v, picSize, winBox, icon, p);
                    var seen = p.Where(x => x.Opacity > 0 && !x.Dest.IsEmpty).OrderBy(x => x.Dest.Top).ToList();
                    if (seen.Count == 0) return $"v={v} : rien de visible";
                    for (int i = 0; i < seen.Count; i++)
                    {
                        if (!outer.Contains(seen[i].Dest)) return $"v={v} : morceau hors du trajet {seen[i].Dest}";
                        if (seen[i].Dest.Width > winBox.Width + 0.5) return $"v={v} : plus large que la fenêtre";
                        if (i > 0 && Math.Abs(seen[i].Dest.Top - seen[i - 1].Dest.Bottom) > 0.01) return $"v={v} icône {(icon == above ? "en haut" : "en bas")} : fente entre deux bandes";
                        if (i > 0 && Math.Abs(seen[i].Source.Top - seen[i - 1].Source.Bottom) > 0.01) return $"v={v} : image découpée de travers";
                    }
                }
            return null;
        });
        yield return Check("WindowFx_Tilt_Perspective", () =>
        {
            int n = WindowFxMath.PiecesOf(WindowFx.Tilt);
            var p = new FxPiece[n];
            WindowFxMath.Frame(WindowFx.Tilt, 0.5, picSize, winBox, iconBox, p);
            var seen = p.Where(x => x.Opacity > 0 && !x.Dest.IsEmpty).OrderBy(x => x.Dest.Top).ToList();
            if (seen.Count < n / 2) return "trop peu de bandes visibles";
            if (seen[0].Dest.Width >= seen[^1].Dest.Width) return "le haut n'est pas plus étroit que le bas";
            if (seen[0].Dest.Top <= winBox.Top || Math.Abs(seen[^1].Dest.Bottom - winBox.Bottom) > 1) return "ne pivote pas autour du bas";
            return seen.All(x => x.Dest.Left >= winBox.Left - 0.5 && x.Dest.Right <= winBox.Right + 0.5) ? null : "déborde sur les côtés";
        });
        yield return Check("WindowFx_Choices", () =>
            Eq(WindowFxMath.OpenFx("auto", "soft"), WindowFx.Rise, "Aurore") ?? Eq(WindowFxMath.OpenFx("auto", "bouncy"), WindowFx.Zoom, "Nacre")
            ?? Eq(WindowFxMath.StepsOf("auto", "sharp"), 6, "Rétro saccadé") ?? Eq(WindowFxMath.StepsOf("zoom", "sharp"), 0, "zoom choisi")
            ?? Eq(WindowFxMath.StepsOf("retro", "bouncy"), 6, "Rétro choisi") ?? Eq(WindowFxMath.OpenFx("??", "bouncy"), WindowFx.Zoom, "inconnu")
            ?? Eq(WindowFxMath.MinimizeFx("fly", genie: true), WindowFx.Genie, "génie") ?? Eq(WindowFxMath.MinimizeFx("drop", false), WindowFx.Slide, "descend")
            ?? Eq(WindowFxMath.MinimizeFx("fade", genie: true), WindowFx.Sink, "le choix passe avant le génie")
            ?? Eq(WindowFxMath.MinimizeFx("??", false), WindowFx.Fly, "réduction inconnue")
            ?? Eq(WindowFxMath.OpenStyles.Select(o => o.Id).Distinct().Count(), WindowFxMath.OpenStyles.Length, "choix en double"));
        yield return Check("Keys_AltF4", () =>
        {
            var down = new HashSet<int>();
            var k = new KeyLogic(down.Contains, () => false) { AltTab = true, Desktops = true };
            down.Add(KeyLogic.Alt);
            var d = k.Key(KeyLogic.F4, true);
            if (d.Command != KeyCommand.CloseKey || d.Swallow || d.Mask) return $"Alt+F4 : {d}";
            k.Key(KeyLogic.F4, false);
            down.Add(KeyLogic.Ctrl);
            if (k.Key(KeyLogic.F4, true).Command == KeyCommand.CloseKey) return "Ctrl+Alt+F4 compté comme fermeture";
            down.Clear(); down.Add(KeyLogic.Ctrl); down.Add(KeyLogic.LWin);
            return Eq(k.Key(KeyLogic.F4, true).Command, KeyCommand.DeskClose, "Ctrl+Windows+F4");
        });
        yield return Check("Keys_Tools", () =>
        {
            var down = new HashSet<int>();
            bool full = false;
            var k = new KeyLogic(down.Contains, () => false, () => full) { Volume = true, Brightness = true, Capture = true, Clipboard = true, Snap = true, Desktops = true };
            string? Is(int vk, KeyCommand want, bool mask, string what)
            {
                var d = k.Key(vk, true);
                return d.Command == want && d.Swallow && d.Mask == mask ? null : $"{what} : {d}";
            }
            // Volume : gardée enfoncée, la touche se répète ; son relâchement est aussi retenu
            var err = Is(KeyLogic.VolumeUpKey, KeyCommand.VolumeUp, false, "volume +") ?? Is(KeyLogic.VolumeUpKey, KeyCommand.VolumeUp, false, "volume + répété");
            if (err != null) return err;
            if (!k.Key(KeyLogic.VolumeUpKey, false).Swallow) return "relâchement du volume laissé passer";
            err = Is(KeyLogic.VolumeMuteKey, KeyCommand.VolumeMute, false, "sourdine");
            k.Key(KeyLogic.VolumeMuteKey, false);
            // Impr écran : une seule capture même gardée enfoncée
            err ??= Is(KeyLogic.PrintScreen, KeyCommand.Capture, false, "Impr écran");
            if (err != null) return err;
            if (k.Key(KeyLogic.PrintScreen, true).Command != KeyCommand.None) return "Impr écran répétée";
            k.Key(KeyLogic.PrintScreen, false);
            down.Add(KeyLogic.Alt);
            if (k.Key(KeyLogic.PrintScreen, true).Swallow) return "Alt + Impr écran retenue (c'est Windows)";
            k.Key(KeyLogic.PrintScreen, false);
            down.Clear(); down.Add(KeyLogic.LWin); down.Add(KeyLogic.Shift);
            err = Is(KeyLogic.S, KeyCommand.Capture, true, "Windows + Maj + S");
            k.Key(KeyLogic.S, false);
            down.Remove(KeyLogic.Shift);
            if (k.Key(KeyLogic.S, true).Swallow) return "Windows + S retenue (recherche de Windows)";
            k.Key(KeyLogic.S, false);
            err ??= Is(KeyLogic.V, KeyCommand.Clipboard, true, "Windows + V");
            k.Key(KeyLogic.V, false);
            down.Add(KeyLogic.Ctrl);
            err ??= Is(KeyLogic.Up, KeyCommand.BrightUp, true, "Ctrl + Windows + ↑") ?? Is(KeyLogic.Down, KeyCommand.BrightDown, true, "Ctrl + Windows + ↓");
            k.Key(KeyLogic.Up, false); k.Key(KeyLogic.Down, false);
            down.Remove(KeyLogic.Ctrl);
            err ??= Eq(k.Key(KeyLogic.Up, true).Command, KeyCommand.SnapUp, "Windows + ↑ reste au rangement");
            k.Key(KeyLogic.Up, false);
            if (err != null) return err;
            // Jeu ou vidéo en plein écran : tout reste à Windows
            full = true; down.Clear();
            if (k.Key(KeyLogic.VolumeDownKey, true).Swallow || k.Key(KeyLogic.PrintScreen, true).Swallow) return "plein écran : touches retenues";
            k.Key(KeyLogic.VolumeDownKey, false); k.Key(KeyLogic.PrintScreen, false);
            // Interrupteurs coupés : Windows
            full = false; k.Volume = k.Capture = k.Clipboard = k.Brightness = false;
            if (k.Key(KeyLogic.VolumeDownKey, true).Swallow || k.Key(KeyLogic.PrintScreen, true).Swallow) return "coupé : touches retenues";
            down.Add(KeyLogic.LWin);
            return k.Key(KeyLogic.V, true).Swallow ? "coupé : Windows + V retenue" : null;
        });
        yield return Check("Levels_Steps", () =>
            Eq(LevelMath.VolumeStep(0.50f, true), 0.52f, "50 % +") ?? Eq(LevelMath.VolumeStep(0.51f, true), 0.52f, "51 % +")
            ?? Eq(LevelMath.VolumeStep(0.51f, false), 0.50f, "51 % -") ?? Eq(LevelMath.VolumeStep(0.50f, false), 0.48f, "50 % -")
            ?? Eq(LevelMath.VolumeStep(0f, false), 0f, "0 % -") ?? Eq(LevelMath.VolumeStep(1f, true), 1f, "100 % +")
            ?? Eq(LevelMath.VolumeStep(0.99f, true), 1f, "99 % +")
            ?? Eq(LevelMath.BrightStep(47, true), 50, "47 +") ?? Eq(LevelMath.BrightStep(47, false), 40, "47 -")
            ?? Eq(LevelMath.BrightStep(50, true), 60, "50 +") ?? Eq(LevelMath.BrightStep(0, false), 0, "0 -")
            ?? Eq(LevelMath.BrightStep(100, true), 100, "100 +") ?? Eq(LevelMath.BrightStep(-5, true), 10, "hors bornes"));
        yield return Check("Capture_Zones", () =>
        {
            var screen = new PixRect(0, 0, 3440, 1440);
            var wins = new List<PixRect> { new(100, 100, 800, 600), new(0, 0, 3440, 1400) };
            return Eq(CaptureMath.FromDrag(500, 400, 100, 50, screen), new PixRect(100, 50, 400, 350), "glisser à l'envers")
                ?? Eq(CaptureMath.FromDrag(3000, 1000, 4000, 2000, screen), new PixRect(3000, 1000, 440, 440), "coupé à l'écran")
                ?? Eq(CaptureMath.FromDrag(-50, -50, -10, -10, screen).IsEmpty, true, "hors de l'écran")
                ?? Eq(CaptureMath.WindowAt(wins, 200, 200, screen), wins[0], "fenêtre du dessus")
                ?? Eq(CaptureMath.WindowAt(wins, 2000, 200, screen), wins[1], "fenêtre du dessous")
                ?? Eq(CaptureMath.WindowAt(wins, 2000, 1420, screen), screen, "aucune fenêtre : l'écran")
                ?? Eq(CaptureMath.WindowAt(new List<PixRect> { new(-8, -8, 3456, 1456) }, 5, 5, screen), screen, "fenêtre agrandie coupée")
                ?? Eq(CaptureMath.IsClick(10, 10, 13, 12), true, "petit glisser = clic") ?? Eq(CaptureMath.IsClick(10, 10, 20, 10), false, "vrai glisser")
                ?? Eq(CaptureMath.FileName("Capture", new DateTime(2026, 12, 21, 15, 30, 12), _ => false), "Capture 2026-12-21 153012.png", "nom")
                ?? Eq(CaptureMath.FileName("Capture", new DateTime(2026, 12, 21, 15, 30, 12), f => !f.Contains("(3)")), "Capture 2026-12-21 153012 (3).png", "nom déjà pris");
        });
        yield return Check("Clip_History", () =>
        {
            var list = new ClipList();
            ClipItem Text(string t) => new() { Kind = ClipKind.Text, Key = "t:" + t, Text = t };
            var first = list.Add(Text("a"));
            list.Add(Text("b"));
            list.Add(Text("a")); // même contenu : remonte, pas de double
            if (list.Items.Count != 2 || list.Items[0] != first) return "doublon ou ordre faux";
            list.Pin(first, true);
            for (int i = 0; i < 40; i++) list.Add(Text("x" + i));
            if (list.Items.Count(x => !x.Pinned) != ClipList.Max) return $"{list.Items.Count(x => !x.Pinned)} éléments non épinglés";
            if (!list.Items.Contains(first)) return "l'épingle a été retirée";
            if (list.Items[0].Text != "x39") return "le plus récent n'est pas en haut";
            if (list.Search("X3").Count != 10) return $"recherche : {list.Search("X3").Count}";
            list.Add(Text("Éléphant rose"));
            if (list.Search("elephant ROSE").Count != 1) return "recherche sans accents";
            list.ClearUnpinned();
            if (list.Items.Count != 1 || !list.Items[0].Pinned) return "effacer garde les épingles";
            list.Restore(new[] { Text("a"), Text("p") });
            if (list.Items.Count != 2 || !list.Items.All(x => x.Pinned)) return "épingles relues";
            for (int i = 0; i < 60; i++) list.Pin(list.Add(Text("pin" + i)), true);
            return list.Items.Count(x => x.Pinned) == ClipList.MaxPinned ? null : $"{list.Items.Count(x => x.Pinned)} épingles";
        });
        yield return Check("Clip_Rules", () =>
            Eq(ClipRules.Keep(false, false, null), true, "texte normal") ?? Eq(ClipRules.Keep(true, false, null), false, "marqué à exclure")
            ?? Eq(ClipRules.Keep(false, true, null), false, "Clipboard Viewer Ignore") ?? Eq(ClipRules.Keep(false, false, 0), false, "CanIncludeInClipboardHistory = 0")
            ?? Eq(ClipRules.Keep(false, false, 1), true, "CanIncludeInClipboardHistory = 1")
            ?? Eq(ClipRules.KeepText("   "), false, "blanc") ?? Eq(ClipRules.KeepText(new string('a', ClipRules.MaxTextChars + 1)), false, "trop long")
            ?? Eq(ClipRules.KeepImage(3440, 1440), true, "capture") ?? Eq(ClipRules.KeepImage(10000, 10000), false, "image géante")
            ?? Eq(ClipRules.Preview("  un   deux\r\n\r\n  trois "), "un deux\ntrois", "aperçu")
            ?? Eq(ClipRules.Preview(new string('a', 300), 10), "aaaaaaaaaa…", "aperçu coupé")
            ?? Eq(ClipRules.Age(new DateTime(2026, 12, 21, 10, 0, 0), new DateTime(2026, 12, 21, 10, 5, 30)), ("Il y a {0} min", 5), "âge")
            ?? Eq(ClipRules.Age(new DateTime(2026, 12, 20, 23, 0, 0), new DateTime(2026, 12, 21, 10, 0, 0)).text, "Hier", "hier"));
        yield return Check("Files_Names", () =>
        {
            foreach (var bad in new[] { "", "  ", "a:b", "a/b", "fin.", "fin ", "CON", "nul.txt", new string('a', 256) })
                if (FileRules.NameProblem(bad) == null) return $"« {bad} » accepté";
            foreach (var good in new[] { "photo.jpg", ".gitignore", "Été 2026", "console.txt", "a.b.c" })
                if (FileRules.NameProblem(good) != null) return $"« {good} » refusé";
            var taken = new HashSet<string> { "Nouveau dossier", "Nouveau dossier (2)" };
            return Eq(FileRules.FreeName("Nouveau dossier", taken.Contains), "Nouveau dossier (3)", "nom libre")
                ?? Eq(FileRules.BaseLength("photo.jpg", false), 5, "sans extension") ?? Eq(FileRules.BaseLength(".gitignore", false), 10, "nom qui commence par un point")
                ?? Eq(FileRules.BaseLength("v1.2", true), 4, "dossier")
                ?? Eq(FileReader.LabelOf("a.txt", false, true), "a", "extension cachée") ?? Eq(FileReader.LabelOf("a.txt", false, false), "a.txt", "extension montrée")
                ?? Eq(FileReader.LabelOf("a.lnk", false, false), "a", "raccourci") ?? Eq(FileReader.LabelOf(".env", false, true), ".env", "rien que l'extension");
        });
        yield return Check("Files_Paths", () =>
            Eq(FileRules.Clean("\"C:/a/b/\""), @"C:\a\b", "nettoyé") ?? Eq(FileRules.Clean("C:"), @"C:\", "disque") ?? Eq(FileRules.Clean(@"C:\"), @"C:\", "racine")
            ?? Eq(FileRules.Parent(@"C:\a\b"), @"C:\a", "parent") ?? Eq(FileRules.Parent(@"C:\a"), @"C:\", "parent d'un dossier de la racine")
            ?? Eq(FileRules.Parent(@"C:\"), "", "au-dessus d'un disque : l'accueil") ?? Eq(FileRules.Parent(""), "", "accueil")
            ?? Eq(FileRules.IsInside(@"C:\a\b", @"C:\a"), true, "dedans") ?? Eq(FileRules.IsInside(@"C:\ab", @"C:\a"), false, "nom qui commence pareil")
            ?? Eq(FileRules.IsInside(@"C:\a", @"C:\"), true, "dans le disque") ?? Eq(FileRules.IsInside(@"C:\a", @"C:\a"), false, "lui-même")
            ?? Eq(string.Join("|", FileRules.Crumbs(@"C:\a\b").Select(c => c.name)), "C:|a|b", "adresse"));
        yield return Check("Light_DayPart", () =>
        {
            (bool, double) At(int h, int m, int day = 480, int night = 1200) { var (d, n) = LevelMath.DayPart(new TimeSpan(h, m, 0), day, night); return (d, n.TotalMinutes); }
            return Eq(At(12, 0), (true, 480.0), "midi") ?? Eq(At(23, 0), (false, 540.0), "nuit") ?? Eq(At(3, 0), (false, 300.0), "avant l'aube")
                ?? Eq(At(8, 0), (true, 720.0), "pile le matin") ?? Eq(At(20, 0), (false, 720.0), "pile le soir")
                ?? Eq(At(23, 0, 1320, 360), (true, 420.0), "journée qui passe minuit") ?? Eq(LevelMath.HourText(485), "8:05", "texte");
        });
        yield return Check("Files_Drop", () =>
        {
            var one = new[] { @"C:\a\f.txt" };
            return Eq(FileRules.DropEffect(one, @"C:\b", false, false), FileRules.Drop.Move, "même disque")
                ?? Eq(FileRules.DropEffect(one, @"D:\b", false, false), FileRules.Drop.Copy, "autre disque")
                ?? Eq(FileRules.DropEffect(one, @"D:\b", false, true), FileRules.Drop.Move, "Maj") ?? Eq(FileRules.DropEffect(one, @"C:\b", true, false), FileRules.Drop.Copy, "Ctrl")
                ?? Eq(FileRules.DropEffect(one, @"C:\a", false, false), FileRules.Drop.None, "déjà là") ?? Eq(FileRules.DropEffect(one, @"C:\a", true, false), FileRules.Drop.Copy, "Ctrl sur place : un double")
                ?? Eq(FileRules.DropEffect(new[] { @"C:\a" }, @"C:\a\b", true, false), FileRules.Drop.None, "dossier dans lui-même")
                ?? Eq(FileRules.DropEffect(one, "", false, false), FileRules.Drop.None, "accueil");
        });
        yield return Check("Files_Undo", () =>
        {
            // Ce qui a remplacé un fichier existant ne se défait pas : on perdrait ce qui était là
            var step = FileRules.Plan(UndoKind.Move, new[] { new FileRules.Done("a", "b", false), new FileRules.Done("c", "d", true) });
            if (step is not { Items.Count: 1 } || step.Items[0].From != "a") return "déplacement";
            if (FileRules.Plan(UndoKind.Copy, new[] { new FileRules.Done("a", "b", true) }) != null) return "copie par-dessus";
            if (FileRules.Plan(UndoKind.Delete, new[] { new FileRules.Done("a", "", false) }) != null) return "suppression sans corbeille";
            return FileRules.Plan(UndoKind.Copy, new[] { new FileRules.Done("a", "b", false) })!.Items[0].From == "" ? null : "copie";
        });
        yield return Check("Files_Sort", () =>
        {
            FileEntry F(string n, long size = 0, int day = 1, bool folder = false) => new() { Name = n, Label = n, Path = n, Size = size, Modified = new DateTime(2026, 1, day), Created = new DateTime(2026, 2, 28 - day), IsFolder = folder };
            var all = new[] { F("f10.txt", 5, 3), F("f2.txt", 9, 1), F("z", folder: true), F("a.jpg", 5, 2) };
            string By(string by, bool desc) => string.Join(" ", FileSort.Sort(all, by, desc).Select(e => e.Name));
            return Eq(By(FileSort.Name, false), "z a.jpg f2.txt f10.txt", "nom") ?? Eq(By(FileSort.Name, true), "z f10.txt f2.txt a.jpg", "nom, sens inverse")
                ?? Eq(By(FileSort.Size, true), "z f2.txt a.jpg f10.txt", "taille") ?? Eq(By(FileSort.Date, true), "f10.txt a.jpg f2.txt z", "date : dossiers mélangés, à égalité le nom")
                ?? Eq(By(FileSort.Date, false), "f2.txt z a.jpg f10.txt", "date, plus ancien d'abord") ?? Eq(By(FileSort.Created, true), "f2.txt z a.jpg f10.txt", "date d'ajout");
        });
        yield return Check("Files_Renew", () =>
        {
            FileEntry F(string n, long size = 1, bool folder = false) => new() { Name = n, Label = n, Path = n, Size = size, IsFolder = folder };
            string Names(IEnumerable<FileEntry> l) => string.Join(" ", l.Select(e => e.Name));
            var old = FileSort.Sort(new[] { F("f10"), F("f2"), F("b"), F("z", folder: true) }, FileSort.Name, false); // z b f2 f10
            old[2].Selected = true;
            List<FileEntry> Read(params FileEntry[] now) => FileSort.Renew(old, now.ToList(), FileSort.Name, false, true);
            if (Read(F("f10"), F("f2"), F("b"), F("z", folder: true)) != old) return "rien de changé : la même liste";
            var r = Read(F("f3"), F("f10"), F("a", folder: true), F("f2", 7), F("z", folder: true), F("zz")); // b parti, f2 plus gros, trois nouveaux
            if (Eq(Names(r), "a z f2 f3 f10 zz", "ordre") is { } e1) return e1;
            if (!r[2].Selected || r[2].Size != 7) return "le fichier changé garde sa sélection";
            if (r[4] != old[3]) return "le fichier inchangé garde son objet";
            // Au hasard : toujours comme un tri complet, quel que soit l'ordre choisi
            var rnd = new Random(7);
            foreach (var (by, desc) in new[] { (FileSort.Name, false), (FileSort.Name, true), (FileSort.Size, true), (FileSort.Type, false), (FileSort.Date, true) })
                for (int k = 0; k < 30; k++)
                {
                    var before = FileSort.Sort(Enumerable.Range(0, 60).Where(_ => rnd.Next(3) > 0).Select(i => F("n" + i + (i % 3 == 0 ? ".txt" : ".jpg"), i % 7, i % 11 == 0)), by, desc);
                    var now = Enumerable.Range(0, 60).Where(_ => rnd.Next(3) > 0).Select(i => F("n" + i + (i % 3 == 0 ? ".txt" : ".jpg"), rnd.Next(5) == 0 ? 9 : i % 7, i % 11 == 0)).ToList();
                    string want = Names(FileSort.Sort(now, by, desc));
                    if (Eq(Names(FileSort.Renew(before, now, by, desc, true)), want, $"{by} {desc}") is { } e2) return e2;
                }
            return Eq(Names(FileSort.Renew(old, new() { F("y"), F("c") }, null, false, true)), "y c", "accueil : ordre gardé");
        });
        yield return Check("Files_Layout", () =>
        {
            var g = new FileLayout(true, 1000, 50_000, 120, 140, 10); // 8 colonnes
            var (first, end) = g.Range(100_000, 100_800);
            if (end - first > 64) return $"{end - first} éléments pour un écran";
            if (Eq(g.Columns, 8, "colonnes") is { } e1) return e1;
            for (int i = 0; i < 40; i++) { var c = g.Cell(i); if (g.IndexAt(c.X + 5, c.Y + 5) != i) return $"élément {i}"; }
            var few = new FileLayout(true, 1000, 10, 120, 140, 10);
            return Eq(few.IndexAt(990 - 5, 10 + 140 + 5), -1, "vide de la dernière ligne") ?? Eq(few.Step(5, 0, 1), 9, "bas vers une ligne incomplète") ?? Eq(few.Step(9, 0, 1), 9, "déjà en bas")
                ?? Eq(few.Step(9, 0, -1), 1, "haut") ?? Eq(few.Step(-1, 0, 1), 0, "rien de choisi") ?? Eq(new FileLayout(false, 500, 3, 500, 34, 6).Step(2, 0, -2), 0, "liste");
        });
        yield return Check("Files_Selection", () =>
        {
            var s = new FileSelection();
            s.Reset(Enumerable.Range(0, 6).Select(i => new FileEntry { Name = "f" + i, Label = "f" + i, Path = "f" + i }).ToList());
            string Now() => string.Concat(s.Items.Select(i => i.Selected ? "1" : "0"));
            s.Click(1, false, false); s.Click(4, false, true);
            if (Eq(Now(), "011110", "Maj") is { } a) return a;
            s.Click(2, true, false);
            if (Eq(Now(), "010110", "Ctrl") is { } b) return b;
            s.Band(s.Items.Where(i => i.Selected).ToHashSet(), new[] { 0, 1 });
            if (Eq(Now(), "100110", "cadre") is { } c) return c;
            s.Only(5);
            s.Reset(s.Items.Take(5).ToList()); // l'élément courant a été supprimé
            if (Eq(s.Focus, 4, "voisin") is { } d) return d;
            s.Click(-1, false, false);
            return Eq(Now(), "00000", "clic dans le vide") ?? Eq(s.Find("f3"), 3, "lettres tapées") ?? Eq(s.Find("f"), 0, "lettre répétée");
        });
        yield return Check("Files_History", () =>
        {
            var h = new FileHistory();
            h.Go("a"); h.Go("b"); h.Go("B"); h.Go("c");
            if (h.Back() != "b" || h.Back() != "a" || h.CanBack) return "précédent";
            if (h.Forward() != "b") return "suivant";
            h.Go("d");
            return h.CanForward ? "l'ancienne suite est restée" : Eq(h.Back(), "b", "après un détour");
        });
        yield return Check("Files_Views", () =>
        {
            var f = new FilesSettings();
            f.Remember(@"C:\A", false, FileSort.Date, true);
            if (f.ViewOf(@"c:\a") != (false, FileSort.Date, true)) return "retenue";
            f.Remember(@"C:\a", true, FileSort.Name, false);
            if (f.Views.Count != 0) return "comme au départ : rien à retenir";
            for (int i = 0; i < 400; i++) f.Remember("d" + i, false, FileSort.Name, false);
            f.UseEverywhere(false, FileSort.Date, true);
            if (f.Views.Count != 0 || f.ViewOf("autre") != (false, FileSort.Date, true)) return "partout";
            f.Remember("autre", true, FileSort.Name, false);
            if (f.ViewOf("autre") != (true, FileSort.Name, false)) return "un dossier à part, malgré le choix partout";
            f.Remember("autre", false, FileSort.Date, true);
            if (f.Views.Count != 0) return "comme partout : rien à retenir";
            f = new FilesSettings();
            for (int i = 0; i < 400; i++) f.Remember("d" + i, false, FileSort.Name, false);
            return Eq(f.Views.Count, 300, "limite") ?? Eq(f.ViewOf("inconnu"), (true, FileSort.Name, false), "départ");
        });
        yield return Check("Files_Details", () =>
            Eq(FileRules.MediaText(1920, 1080, 0), "1920 × 1080", "image") ?? Eq(FileRules.MediaText(0, 0, 1_850_000_000), "3:05", "son")
            ?? Eq(FileRules.MediaText(1280, 720, 36_610_000_000), "1280 × 720 · 1:01:01", "vidéo") ?? Eq(FileRules.MediaText(0, 0, 0), "", "rien de connu")
            ?? Eq(FileRules.Join("a", null, "", "b"), "a · b", "morceaux")
            ?? Eq(FileDetails.Get(new FileEntry { Name = "a.txt" }, () => true), "", "rien à chercher dans un texte")
            ?? Eq(FileDetails.Get(new FileEntry { Name = "a.jpg", Attributes = (FileAttributes)0x00400000 }, () => true), "", "dans le nuage : jamais lu"));
        yield return Check("Files_Key", () =>
        {
            var down = new HashSet<int>();
            var k = new KeyLogic(down.Contains, () => false, () => false) { Files = true };
            down.Add(KeyLogic.LWin);
            k.Key(KeyLogic.LWin, true);
            var d = k.Key(KeyLogic.E, true);
            if (d != new KeyDecision(true, true, KeyCommand.Files)) return $"Windows + E : {d}";
            if (k.Key(KeyLogic.E, true) != new KeyDecision(true, false, KeyCommand.None)) return "touche gardée enfoncée";
            k.Key(KeyLogic.E, false);
            down.Add(KeyLogic.Shift);
            if (k.Key(KeyLogic.E, true) != default) return "avec Maj : à Windows";
            down.Remove(KeyLogic.Shift);
            down.Remove(KeyLogic.LWin);
            k.Key(KeyLogic.LWin, false);
            if (k.Key(KeyLogic.ComputerKey, true) != new KeyDecision(true, false, KeyCommand.Files)) return "touche « Ordinateur »";
            if (k.Key(KeyLogic.ComputerKey, true) != new KeyDecision(true, false, KeyCommand.None)) return "« Ordinateur » gardée enfoncée";
            if (!k.Key(KeyLogic.ComputerKey, false).Swallow) return "« Ordinateur » relâchée";
            k.Files = false;
            if (k.Key(KeyLogic.ComputerKey, true) != default) return "« Ordinateur », interrupteur coupé : à Windows";
            k.Key(KeyLogic.ComputerKey, false);
            k.Files = true;
            down.Add(KeyLogic.LWin);
            k.Key(KeyLogic.LWin, true);
            k.Files = false;
            return k.Key(KeyLogic.E, true) == default ? null : "interrupteur coupé";
        });
        yield return Check("Zip_SafePath", () =>
            Eq(Zips.SafePath("a/b.txt"), @"a\b.txt", "simple") ?? Eq(Zips.SafePath("../x"), null, "sort de l'archive") ?? Eq(Zips.SafePath(@"a\..\..\x"), null, "sort de l'archive, au milieu")
            ?? Eq(Zips.SafePath("/etc/x"), null, "racine") ?? Eq(Zips.SafePath("C:/x"), null, "disque") ?? Eq(Zips.SafePath("a/b:c?.txt"), @"a\b_c_.txt", "signes interdits")
            ?? Eq(Zips.SafePath("a./con.txt"), @"a\_con.txt", "noms réservés"));
        yield return Check("Zip_ReadExtract", () => ZipTest());
        yield return Check("Drop_Names", () =>
        {
            // Trois fichiers annoncés par une autre appli : un normal, un qui cherche à sortir du dossier, un dossier ; et un compte faux
            var b = new byte[4 + 3 * 592];
            b[0] = 200;
            void Put(int i, string name) => System.Text.Encoding.Unicode.GetBytes(name).CopyTo(b, 4 + i * 592 + 72);
            Put(0, "été.txt"); Put(1, @"..\dehors.txt"); Put(2, "dossier");
            b[4 + 2 * 592] = 4; b[4 + 2 * 592 + 36] = 0x10;
            var n = Incoming.Names(b);
            return Eq(string.Join("|", n.Select(x => x ?? "-")), "été.txt|-|-", "noms") ?? Eq(Incoming.Names(new byte[2]).Count, 0, "trop court");
        });
        yield return Check("Files_Operations", () => FileOpsTest());
        foreach (var t in MenuTests()) yield return t;
        yield return Check("Lang_SameKeys", () =>
        {
            Dictionary<string, string> Read(string code)
            {
                using var s = typeof(L).Assembly.GetManifestResourceStream($"Nacre.Lang.{code}.json")!;
                return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(s)!;
            }
            var langs = new[] { "en", "zh", "ru" }.ToDictionary(c => c, Read);
            var all = langs.Values.SelectMany(d => d.Keys).ToHashSet();
            foreach (var a in Styles.Ambiances.Concat(Styles.BuiltIn)) if (a.Name is not ("Nacre" or "Windows")) all.Add(a.Name);
            foreach (var c in Motion.Characters) all.Add(c.Name);
            foreach (var o in Advanced.All) { all.Add(o.Name); all.Add(o.What); all.Add(o.Risk); }
            foreach (var (code, d) in langs)
                if (all.FirstOrDefault(k => !d.ContainsKey(k)) is { } missing) return $"{code} : « {missing} » non traduit";
            return null;
        });
    }

    private static ShellMenuNode Node(string text, string? verb = null, params ShellMenuNode[] sub) =>
        new() { Text = text, Verb = verb, Id = sub.Length == 0 ? 1 : 0, Sub = sub.Length == 0 ? null : sub.ToList() };

    private static IEnumerable<(string, bool, string)> MenuTests()
    {
        yield return Check("Menu_Label", () =>
            Eq(MenuMath.Label("&Ouvrir\tCtrl+O"), ("_Ouvrir", "Ctrl+O"), "raccourci")
            ?? Eq(MenuMath.Label("Copier en t&ant que chemin"), ("Copier en t_ant que chemin", ""), "lettre")
            ?? Eq(MenuMath.Label("Noir && blanc").text, "Noir & blanc", "vrai &")
            ?? Eq(MenuMath.Label("mon_fichier &x").text, "mon__fichier _x", "souligné")
            ?? Eq(MenuMath.Label("fin &").text, "fin ", "& seul") ?? Eq(MenuMath.Plain("a_b"), "a__b", "nom"));
        yield return Check("Menu_OthersOnly", () =>
        {
            var line = new ShellMenuNode { Line = true };
            var off = Node("Recherche…"); off.Enabled = false;
            var l = MenuMath.Others(new[] { line, Node("&Ouvrir", "open"), line, Node("7-Zip", null, Node("Extraire"), line, Node("Copier", "COPY")), line, line, Node("Vide", null, off), Node("", "x"),
                Node("Ouvrir avec", null, Node("Paint")), line, Node("Imprimer", "print"), Node("P&ropriétés", "properties"), line }, n => n.Text == "Ouvrir avec");
            return Eq(string.Join("|", l.Select(n => n.Line ? "-" : n.Text)), "7-Zip|-|Imprimer", "lignes") ?? Eq(l[0].Sub!.Count, 1, "sous-menu");
        });
        yield return Check("Menu_TrimLines", () =>
            Eq(string.Concat(MenuMath.Trim("--a--b-", c => c == '-')), "a-b", "traits") ?? Eq(MenuMath.Trim("---", c => c == '-').Count, 0, "que des traits"));
        yield return Check("Menu_Tiles", () =>
            Eq(MenuMath.Tiles(5, 54, 300), (60, 300), "rangée remplie") ?? Eq(MenuMath.Tiles(5, 70, 300), (70, 350), "menu élargi") ?? Eq(MenuMath.Tiles(0, 0, 220), (0, 220), "sans boutons"));
        yield return Check("Menu_GrowsFromPointer", () =>
            Eq(MenuMath.Origin(100, 100, 200, 300, 95, 98), (0, 0), "vers le bas") ?? Eq(MenuMath.Origin(100, 100, 200, 300, 105, 402), (0, 1), "vers le haut") ?? Eq(MenuMath.Origin(100, 100, 200, 300, 301, 98), (1, 0), "vers la gauche"));
        yield return Check("Menu_NewTypes", () =>
            Eq(string.Join(" ", MenuMath.NewTypes(new[] { ".LNK", ".docx", "Folder", ".library-ms", ".DOCX", ".txt" })), ".txt .docx", "types") ?? Eq(MenuMath.NewTypes(Array.Empty<string>()).Count, 1, "texte toujours là")
            ?? Eq(FileRules.SafeName("Feuille A/B : essai"), "Feuille A B   essai", "nom permis"));
        yield return Check("Menu_WindowsReader", () =>
        {
            // Le vrai petit programme à part, sur un dossier créé pour l'essai
            var root = Path.Combine(Path.GetTempPath(), "nacre-essai-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(root);
            try
            {
                var file = Path.Combine(root, "é_1.txt");
                File.WriteAllText(file, "a");
                var read = Task.Run(() => ShellMenu.ReadAsync(root, new[] { file })).Result;
                if (read is not var (menu, items)) return "pas de réponse";
                menu.Dispose();
                if (!items.Any(n => n.Verb == "properties" && n.Id > 0)) return "« Propriétés » absent";
                return MenuMath.Others(items).Any(n => MenuMath.IsOurs(n.Verb)) ? "ligne en double" : null;
            }
            finally { Directory.Delete(root, true); }
        });
    }

    /// <summary>
    /// Les vraies opérations de Windows, dans un dossier créé pour l'essai et effacé ensuite : créer, renommer, copier,
    /// déplacer, corbeille, et tout défaire. Ne touche à aucun autre fichier.
    /// </summary>
    private static string? ZipTest()
    {
        var root = Path.Combine(Path.GetTempPath(), "nacre-essai-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            string zip = Path.Combine(root, "essai.zip");
            using (var a = new System.IO.Compression.ZipArchive(File.Create(zip), System.IO.Compression.ZipArchiveMode.Create))
            {
                void Put(string name, string text) { using var w = new StreamWriter(a.CreateEntry(name).Open()); w.Write(text); }
                Put("lisez.txt", "bonjour"); Put("été/a.txt", "a"); Put("été/sous/b.txt", "bb"); a.CreateEntry("vide/"); Put("../dehors.txt", "non");
            }
            File.WriteAllText(zip + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3");
            string Names(string path) => string.Join(" ", FileSort.Sort(FileReader.Read(path, false).Items, FileSort.Name, false).Select(e => e.Name));
            if (Eq(Names(zip), "été vide lisez.txt", "racine") is { } e1) return e1;
            if (Eq(Names(zip + @"\été"), "sous a.txt", "dossier") is { } e2) return e2;
            if (!FileReader.Read(zip + @"\rien", false).Gone) return "un dossier qui n'y est pas";
            if (FileReader.Read(zip, false).Items.Any(i => !i.InZip)) return "marqué : dans un zip";
            var found = new List<FileEntry>();
            FileReader.Search(zip, "b.txt", false, found.AddRange, default);
            if (found is not [{ Size: 2 }]) return "recherche";
            string to = Zips.ExtractAll(zip), again = Zips.ExtractAll(zip);
            if (Path.GetFileName(to) != "essai" || again == to) return "un dossier neuf à chaque fois";
            if (File.ReadAllText(Path.Combine(to, @"été\sous\b.txt")) != "bb" || !Directory.Exists(Path.Combine(to, "vide"))) return "contenu extrait";
            if (Directory.EnumerateFiles(root, "dehors.txt", SearchOption.AllDirectories).Any() || File.Exists(Path.Combine(Path.GetTempPath(), "dehors.txt"))) return "un fichier est sorti du dossier";
            if (!File.ReadAllText(Path.Combine(to, "lisez.txt") + ":Zone.Identifier").Contains("ZoneId=3")) return "marque d'Internet perdue";
            string part = Path.Combine(root, "part");
            var tops = Zips.Extract(zip, new[] { @"été\sous" }, part);
            if (tops is not [var top] || top != Path.Combine(part, "sous") || !File.Exists(Path.Combine(top, "b.txt"))) return "un seul dossier";
            var temp = Zips.ToTemp(new[] { zip + @"\lisez.txt", zip + @"\été" });
            if (temp.Count != 2 || !temp.Any(t => File.Exists(t) && File.ReadAllText(t) == "bonjour") || !temp.Any(t => File.Exists(Path.Combine(t, "a.txt")))) return "copie hors du zip";
            Directory.Delete(Path.GetDirectoryName(temp[0])!, true);
            File.WriteAllText(Path.Combine(root, "faux.zip"), "pas un zip");
            return FileReader.Read(Path.Combine(root, "faux.zip"), false).Problem == null ? "zip abîmé" : null;
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private static string? FileOpsTest()
    {
        var root = Path.Combine(Path.GetTempPath(), "nacre-essai-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            FileOps.Result Go(Task<FileOps.Result> t)
            {
                // L'opération finit sur le fil de l'interface : on le laisse tourner en l'attendant
                var frame = new System.Windows.Threading.DispatcherFrame();
                t.ContinueWith(_ => frame.Continue = false);
                System.Windows.Threading.Dispatcher.PushFrame(frame);
                return t.Result;
            }
            string P(string name) => Path.Combine(root, name);
            File.WriteAllText(P("a.txt"), "contenu");
            if (!Go(FileOps.NewFolder(IntPtr.Zero, root, "sous")).Ok || !Directory.Exists(P("sous"))) return "nouveau dossier";
            var made = Go(FileOps.NewFile(IntPtr.Zero, root, "neuf.rtf", new NewFileType(".rtf", "", null, new byte[] { 1, 2 }, null)));
            if (!made.Ok || !File.Exists(P("neuf.rtf")) || File.ReadAllBytes(P("neuf.rtf")).Length != 2) return "nouveau fichier : " + made.Error;
            File.Delete(P("neuf.rtf"));
            var r = Go(FileOps.Rename(IntPtr.Zero, P("a.txt"), "b.txt"));
            if (!r.Ok || !File.Exists(P("b.txt"))) return "renommer : " + r.Error;
            Go(FileOps.Undo(IntPtr.Zero));
            if (!File.Exists(P("a.txt")) || File.Exists(P("b.txt"))) return "annuler renommer";
            r = Go(FileOps.Copy(IntPtr.Zero, new[] { P("a.txt") }, root));
            if (!r.Ok || Directory.GetFiles(root).Length != 2) return "copie à côté de l'original : " + r.Error;
            foreach (var bin0 in Go(FileOps.Undo(IntPtr.Zero)).Created.Where(b => b.Contains(@"\$Recycle.Bin\", StringComparison.OrdinalIgnoreCase)))
            {
                File.Delete(bin0); // la copie d'essai ne reste pas dans la corbeille de l'utilisateur
                File.Delete(Path.Combine(Path.GetDirectoryName(bin0)!, "$I" + Path.GetFileName(bin0)[2..]));
            }
            if (Directory.GetFiles(root).Length != 1) return "annuler la copie";
            r = Go(FileOps.Move(IntPtr.Zero, new[] { P("a.txt") }, P("sous")));
            if (!r.Ok || !File.Exists(P(@"sous\a.txt"))) return "déplacer : " + r.Error;
            Go(FileOps.Undo(IntPtr.Zero));
            if (!File.Exists(P("a.txt")) || File.Exists(P(@"sous\a.txt"))) return "annuler déplacer";
            r = Go(FileOps.Delete(IntPtr.Zero, new[] { P("a.txt"), P("sous") }));
            if (!r.Ok || File.Exists(P("a.txt")) || Directory.Exists(P("sous"))) return "corbeille : " + r.Error;
            if (r.Step is not { Items.Count: 2 } || !r.Step.Items.All(i => i.To.Contains("$R", StringComparison.OrdinalIgnoreCase))) return "pas retrouvé dans la corbeille";
            var bin = r.Step.Items.Select(i => i.To).ToList();
            r = Go(FileOps.Undo(IntPtr.Zero));
            if (!File.Exists(P("a.txt")) || !Directory.Exists(P("sous"))) return "reprendre de la corbeille : " + r.Error;
            if (File.ReadAllText(P("a.txt")) != "contenu") return "contenu changé";
            return bin.Any(b => File.Exists(b) || File.Exists(b.Replace("$R", "$I"))) ? "reste dans la corbeille" : null;
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    /// <summary>Lance un test avec un fichier temporaire (effacé ensuite).</summary>
    private static string? WithTemp(Func<string, string?> body)
    {
        var path = Path.Combine(Path.GetTempPath(), "nacre-test-" + Guid.NewGuid().ToString("N")[..8] + Styles.Extension);
        try { return body(path); }
        finally { try { File.Delete(path); } catch { } }
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
}
