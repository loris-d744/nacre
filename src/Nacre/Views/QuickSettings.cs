using System.Runtime.InteropServices;
using System.Windows;
using Nacre.Services;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.Devices.Radios;

namespace Nacre.Views;

/// <summary>
/// Le volet du bouton réseau du petit dock, comme les réglages rapides de Windows (Windows + A) :
/// la connexion et le débit, des tuiles (Wi-Fi, Bluetooth, mode avion, mode d'alimentation, éclairage nocturne,
/// sous-titres, accessibilité) et le volume.
/// </summary>
internal sealed class QuickSettings
{
    private const double TileWidth = 112, Gap = 10;

    private readonly NetworkWidget _network;
    private readonly SoundWidget _sound;
    private readonly Action _close;
    private readonly List<Action> _refreshers = new();
    private IReadOnlyList<Radio> _radios = Array.Empty<Radio>();
    private readonly WrapPanel _tiles = new() { Width = 3 * TileWidth + 2 * Gap };

    private QuickSettings(NetworkWidget network, SoundWidget sound, Action close) => (_network, _sound, _close) = (network, sound, close);

    /// <summary>Le contenu du volet. <paramref name="close"/> ferme le volet (avant d'ouvrir une page des paramètres).</summary>
    public static FrameworkElement Build(NetworkWidget network, SoundWidget sound, Action close, Func<Widget, FrameworkElement> live)
    {
        var q = new QuickSettings(network, sound, close);
        network.ShowButtons = false;
        sound.Compact = true;

        var root = new StackPanel { Margin = new Thickness(20, 18, 20, 14), Width = 3 * TileWidth + 2 * Gap };
        root.Children.Add(live(network));
        root.Children.Add(new Border { Height = 16 });
        root.Children.Add(q._tiles);
        root.Children.Add(new Border { Height = 6 });
        root.Children.Add(live(sound));
        // Luminosité de l'écran (câble DDC/CI ou écran de portable) ; cachée si l'écran ne se règle pas
        if (Brightness.Available != false) root.Children.Add(BrightRow());
        Brightness.Refresh();
        root.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)), Margin = new Thickness(-20, 12, -20, 10) });

        var bottom = new DockPanel { LastChildFill = false };
        bottom.Children.Add(ShellUi.Docked(ShellUi.Pill("", "Réglages réseau", () => q.Open("ms-settings:network"), "Paramètres réseau et Internet"), Dock.Left));
        var gear = RoundIcon("", "Tous les paramètres", () => q.Open("ms-settings:"));
        bottom.Children.Add(ShellUi.Docked(gear, Dock.Right));
        root.Children.Add(bottom);

        q.MakeTiles();
        // Les états changent aussi en dehors de Nacre (raccourcis, paramètres…) : on les relit de temps en temps
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) => q.Refresh();
        root.Loaded += (_, _) => timer.Start();
        root.Unloaded += (_, _) => { timer.Stop(); network.ShowButtons = true; sound.Compact = false; };
        return root;
    }

    private void Open(string uri) { _close(); ShellUi.Open(uri); }

    /// <summary>Le curseur de luminosité : relu à l'ouverture (les boutons de l'écran ont pu la changer).</summary>
    private static FrameworkElement BrightRow()
    {
        var glyph = new TextBlock { Text = LevelMath.BrightGlyph(Math.Max(0, Brightness.Level)), FontFamily = Icons, FontSize = 16, Foreground = Brushes.White, Width = 42, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var pct = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Width = 48, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var slider = new Slider { Style = (Style)Application.Current.Resources["ThemeSlider"], Minimum = 0, Maximum = 100, Margin = new Thickness(12, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = T("Luminosité de l'écran") };
        bool quiet = false;
        void Show(int level)
        {
            quiet = true;
            slider.IsEnabled = level >= 0;
            slider.Value = Math.Max(0, level);
            pct.Text = level >= 0 ? $"{level} %" : "…";
            glyph.Text = LevelMath.BrightGlyph(Math.Max(0, level));
            quiet = false;
        }
        Show(Brightness.Level);
        slider.ValueChanged += (_, e) =>
        {
            if (quiet) return;
            int v = (int)Math.Round(e.NewValue);
            Brightness.Set(v);
            pct.Text = $"{v} %";
            glyph.Text = LevelMath.BrightGlyph(v);
        };
        // La molette sur la ligne : par crans de 5 %
        slider.PreviewMouseWheel += (_, e) => { e.Handled = true; if (Brightness.Level >= 0) Show(Brightness.Nudge(e.Delta > 0)); };
        Action<int> changed = l => { if (!slider.IsMouseCaptureWithin) Show(l); };
        var row = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(slider, 1);
        Grid.SetColumn(pct, 2);
        row.Children.Add(glyph);
        row.Children.Add(slider);
        row.Children.Add(pct);
        row.Loaded += (_, _) => Brightness.Changed += changed;
        row.Unloaded += (_, _) => Brightness.Changed -= changed;
        return row;
    }

    /// <summary>
    /// Sur les Windows récents, l'éclairage nocturne passe par la page des Paramètres (cachée) : elle prend la main
    /// un instant, ce qui fermerait le volet. On le garde ouvert le temps de l'opération.
    /// </summary>
    private void ToggleNightLight()
    {
        DependencyObject? d = _tiles;
        while (d != null && d is not System.Windows.Controls.Primitives.Popup) d = LogicalTreeHelper.GetParent(d) ?? VisualTreeHelper.GetParent(d);
        var popup = d as System.Windows.Controls.Primitives.Popup;
        bool held = popup is { StaysOpen: false };
        if (held) popup!.StaysOpen = true;
        void Release() => Application.Current.Dispatcher.BeginInvoke(() => { if (held) popup!.StaysOpen = false; Refresh(); });
        if (!NightLight.Toggle(Release)) { Release(); Open("ms-settings:nightlight"); }
    }

    // ------------------------------------------------------------ tuiles

    private async void MakeTiles()
    {
        try
        {
            if (await Radio.RequestAccessAsync() == RadioAccessStatus.Allowed) _radios = await Radio.GetRadiosAsync();
        }
        catch (Exception ex) { App.Log(ex); }

        var wifi = _radios.FirstOrDefault(r => r.Kind == RadioKind.WiFi);
        var bt = _radios.FirstOrDefault(r => r.Kind == RadioKind.Bluetooth);
        if (wifi != null)
            Add("", () => "Wi-Fi", () => wifi.State == RadioState.On, () => _ = SetRadio(wifi, wifi.State != RadioState.On), () => Open("ms-availablenetworks:"));
        if (bt != null)
            Add("", () => "Bluetooth", () => bt.State == RadioState.On, () => _ = SetRadio(bt, bt.State != RadioState.On), () => Open("ms-settings:bluetooth"));
        Add("", () => "Mode avion", Airplane, () => _ = ToggleAirplane(), () => Open("ms-settings:network-airplanemode"));
        Add("", PlanName, () => ActivePlan() != BalancedPlan, NextPlan, () => Open("ms-settings:powersleep"));
        Add("", () => "Éclairage nocturne", () => NightLight.IsOn == true, () => ToggleNightLight(), () => Open("ms-settings:nightlight"));
        Add("", () => "Sous-titres en direct", () => false, LiveCaptions, null);
        Add("", () => "Accessibilité", () => false, () => Open("ms-settings:easeofaccess"), null);
        Refresh();
    }

    private void Refresh() { foreach (var r in _refreshers) r(); }

    /// <summary>Une tuile : un bouton (allumé à la couleur du thème) et, au besoin, une flèche vers ses réglages.</summary>
    private void Add(string glyph, Func<string> label, Func<bool> isOn, Action toggle, Action? more)
    {
        var accent = (Brush)Application.Current.Resources["Accent"];
        var off = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255));
        var face = new Border { Height = 50, CornerRadius = new CornerRadius(10) };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        if (more != null) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        var main = Flat(new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 17, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        main.Click += (_, _) => { try { toggle(); } catch (Exception ex) { App.Log(ex); } Later(Refresh); };
        grid.Children.Add(main);
        if (more != null)
        {
            var arrow = Flat(new TextBlock { Text = "", FontFamily = Icons, FontSize = 12, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            arrow.Click += (_, _) => more();
            arrow.ToolTip = T("Plus de réglages");
            Grid.SetColumn(arrow, 1);
            grid.Children.Add(new Border { Width = 1, Margin = new Thickness(0, 12, 0, 12), HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), IsHitTestVisible = false, Tag = "sep" });
            Grid.SetColumn(grid.Children[^1], 1);
            grid.Children.Add(arrow);
        }
        face.Child = grid;
        var name = new TextBlock { FontSize = 12, Foreground = Brushes.White, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Height = 32 };
        _tiles.Children.Add(new StackPanel { Width = TileWidth, Margin = new Thickness(0, 0, _tiles.Children.Count % 3 == 2 ? 0 : Gap, 6), Children = { face, name } });
        _refreshers.Add(() =>
        {
            bool on;
            try { on = isOn(); } catch { on = false; }
            face.Background = on ? accent : off;
            name.Text = label();
        });
    }

    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private static Button Flat(UIElement content) => new()
    {
        Style = (Style)Application.Current.Resources["Flat"], Content = new Border { Background = Brushes.Transparent, Child = content },
        HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, Focusable = false,
    };

    private static Button RoundIcon(string glyph, string tip, Action onClick)
    {
        var b = new Button
        {
            Style = (Style)Application.Current.Resources["Flat"], Width = 32, Height = 32, ToolTip = tip,
            Content = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)), Child = new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 14, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } },
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private static void Later(Action a) =>
        new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Normal, (s, _) => { ((DispatcherTimer)s!).Stop(); a(); }, Application.Current.Dispatcher).Start();

    // ------------------------------------------------------------ Wi-Fi, Bluetooth, mode avion

    private async Task SetRadio(Radio r, bool on)
    {
        try { await r.SetStateAsync(on ? RadioState.On : RadioState.Off); }
        catch (Exception ex) { App.Log(ex); }
        Refresh();
    }

    /// <summary>Le mode avion de Windows, ou toutes les radios coupées.</summary>
    private bool Airplane()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\RadioManagement\SystemRadioState");
            if (k?.GetValue(null) is int v && v == 1) return true;
        }
        catch { }
        // Radios coupées par notre tuile (pas seulement le Bluetooth éteint tout seul)
        return _airplaneByUs && _radios.All(r => r.State != RadioState.On);
    }

    private readonly Dictionary<Radio, bool> _beforeAirplane = new();
    private static bool _airplaneByUs;

    /// <summary>Mode avion : coupe toutes les radios (et les rallume comme elles étaient en sortant).</summary>
    private async Task ToggleAirplane()
    {
        if (_radios.Count == 0) { Open("ms-settings:network-airplanemode"); return; }
        bool turnOn = !Airplane();
        _airplaneByUs = turnOn;
        foreach (var r in _radios)
        {
            bool target = turnOn ? false : (_beforeAirplane.TryGetValue(r, out var was) ? was : true);
            if (turnOn) _beforeAirplane[r] = r.State == RadioState.On;
            try { await r.SetStateAsync(target ? RadioState.On : RadioState.Off); }
            catch (Exception ex) { App.Log(ex); }
        }
        Refresh();
    }

    // ------------------------------------------------------------ mode d'alimentation (les modes installés : Utilisation normale, Haute performance…)

    [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
    [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(IntPtr root, ref Guid scheme);
    [DllImport("powrprof.dll")] private static extern uint PowerEnumerate(IntPtr root, IntPtr scheme, IntPtr sub, uint access, uint index, byte[]? buffer, ref uint size);
    [DllImport("powrprof.dll")] private static extern uint PowerReadFriendlyName(IntPtr root, ref Guid scheme, IntPtr sub, IntPtr setting, byte[]? buffer, ref uint size);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr p);

    private static readonly Guid BalancedPlan = new("381B4222-F694-41F0-9685-FF5BB260DF2E");

    private static Guid ActivePlan()
    {
        if (PowerGetActiveScheme(IntPtr.Zero, out var p) != 0) return BalancedPlan;
        try { return Marshal.PtrToStructure<Guid>(p); }
        finally { LocalFree(p); }
    }

    private static List<Guid> Plans()
    {
        var list = new List<Guid>();
        for (uint i = 0; ; i++)
        {
            uint size = 16;
            var buf = new byte[16];
            if (PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16 /* ACCESS_SCHEME */, i, buf, ref size) != 0) break;
            list.Add(new Guid(buf));
        }
        return list;
    }

    private static string PlanName()
    {
        var g = ActivePlan();
        uint size = 0;
        PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, null, ref size);
        if (size == 0) return "Alimentation";
        var buf = new byte[size];
        if (PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, buf, ref size) != 0) return "Alimentation";
        return System.Text.Encoding.Unicode.GetString(buf).TrimEnd('\0');
    }

    /// <summary>Passe au mode d'alimentation suivant (dans l'ordre de Windows).</summary>
    private void NextPlan()
    {
        var plans = Plans();
        if (plans.Count < 2) { Open("ms-settings:powersleep"); return; }
        var next = plans[(plans.IndexOf(ActivePlan()) + 1) % plans.Count];
        if (PowerSetActiveScheme(IntPtr.Zero, ref next) != 0) Open("ms-settings:powersleep");
    }

    // ------------------------------------------------------------ sous-titres en direct (Windows + Ctrl + L)

    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    private void LiveCaptions()
    {
        _close();
        const byte win = 0x5B, ctrl = 0x11, l = 0x4C;
        const uint up = 2;
        keybd_event(win, 0, 0, UIntPtr.Zero);
        keybd_event(ctrl, 0, 0, UIntPtr.Zero);
        keybd_event(l, 0, 0, UIntPtr.Zero);
        keybd_event(l, 0, up, UIntPtr.Zero);
        keybd_event(ctrl, 0, up, UIntPtr.Zero);
        keybd_event(win, 0, up, UIntPtr.Zero);
    }
}

/// <summary>
/// L'éclairage nocturne de Windows. Son état est rangé dans un petit bloc binaire du registre :
/// l'octet 18 vaut 0x15 quand il est allumé (avec deux octets « 10 00 » ajoutés en position 23), 0x13 sinon.
/// Windows applique le changement dès qu'on réécrit ce bloc.
/// </summary>
internal static class NightLight
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreduction.bluelightreductionstate";

    /// <summary>
    /// Les Windows récents gèrent l'éclairage nocturne écran par écran (clés « …perdevice ») et ne lisent plus
    /// ce bloc : le modifier ne change rien. On ouvre alors la page des Paramètres.
    /// </summary>
    private static bool PerDevice()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current");
            return k?.GetSubKeyNames().Any(n => n.EndsWith("bluelightreductionstateperdevice", StringComparison.OrdinalIgnoreCase)) == true;
        }
        catch { return false; }
    }

    private static byte[]? Read()
    {
        if (PerDevice()) return null;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            return k?.GetValue("Data") as byte[];
        }
        catch { return null; }
    }

    /// <summary>null si le format n'est pas celui qu'on connaît (on ouvre alors les paramètres).</summary>
    public static bool? IsOn
    {
        get
        {
            if (PerDevice()) return ModernNightLight.IsOn;
            var d = Read();
            if (d == null || d.Length < 26 || d[0] != 0x43 || d[1] != 0x42) return null;
            if (d[18] == 0x15 && d[23] == 0x10 && d[24] == 0x00) return true;
            if (d[18] == 0x13) return false;
            return null;
        }
    }

    /// <summary>Allume ou éteint. false si le format est inconnu (rien n'est modifié).</summary>
    /// <summary><paramref name="done"/> est appelé une fois l'opération finie.</summary>
    public static bool Toggle(Action? done = null)
    {
        if (PerDevice()) return ModernNightLight.Toggle(done);
        try { return ToggleRegistry(); } finally { done?.Invoke(); }
    }

    private static bool ToggleRegistry()
    {
        var on = IsOn;
        var d = Read();
        if (on == null || d == null) return false;
        var list = new List<byte>(d);
        if (on == true) { list.RemoveRange(23, 2); list[18] = 0x13; }
        else { list.InsertRange(23, new byte[] { 0x10, 0x00 }); list[18] = 0x15; }
        // Horodatage (secondes, sur 5 octets) : Windows voit que l'état a changé
        if (list[8] == 0x2A && list[9] == 0x06)
        {
            ulong now = (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            for (int i = 0; i < 5; i++) { list[10 + i] = (byte)((now & 0x7F) | (i < 4 ? 0x80u : 0)); now >>= 7; }
        }
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key, writable: true);
            if (k == null) return false;
            k.SetValue("Data", list.ToArray(), RegistryValueKind.Binary);
            return true;
        }
        catch (Exception ex) { App.Log(ex); return false; }
    }
}

/// <summary>
/// Éclairage nocturne des Windows récents : son état n'est plus rangé nulle part où on peut l'écrire, seule la page
/// des Paramètres sait l'allumer. On ouvre donc cette page hors de l'écran, on appuie sur son bouton
/// « Activer / Désactiver maintenant » (repéré par son identifiant, le même dans toutes les langues) et on la referme
/// si elle n'était pas déjà ouverte. L'état n'est connu qu'après un premier appui : on le garde en mémoire.
/// </summary>
internal static class ModernNightLight
{
    private static volatile bool _on, _busy;

    public static bool IsOn => _on;

    public static bool Toggle(Action? done)
    {
        if (_busy) { done?.Invoke(); return true; }
        _busy = true;
        _on = !_on; // affichage immédiat, corrigé une fois le bouton trouvé
        var t = new Thread(() =>
        {
            try { if (Press() is bool wasOn) _on = !wasOn; }
            catch (Exception ex) { App.Log(ex); }
            finally { _busy = false; done?.Invoke(); }
        }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return true;
    }

    /// <summary>Appuie sur le bouton ; renvoie l'état d'avant (null si la page n'a pas répondu).</summary>
    private static bool? Press()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var before = FindSettings();
        bool wasOpen = before != IntPtr.Zero && IsWindowVisible(before);
        // Fenêtre fermée : on la rend transparente dès sa création, avant qu'elle ait pu se dessiner
        var hidden = new List<IntPtr>();
        WinEventProc? proc = null;
        IntPtr hook = IntPtr.Zero;
        if (!wasOpen)
        {
            // Le cadre de la fenêtre (le contenu, lui, ne doit pas être touché : la page ne répondrait plus)
            proc = (_, _, h, obj, _, _, _) =>
            {
                if (obj != 0 || h == IntPtr.Zero || hidden.Contains(h) || ClassOf(h) != "ApplicationFrameWindow") return;
                // Transparente (rien n'est dessiné) et « fenêtre d'outil » (pas d'icône dans le dock)
                SetWindowLong(h, -20 /* GWL_EXSTYLE */, GetWindowLong(h, -20) | 0x80000 /* WS_EX_LAYERED */ | 0x80 /* WS_EX_TOOLWINDOW */);
                SetLayeredWindowAttributes(h, 0, 0, 2 /* LWA_ALPHA */);
                hidden.Add(h);
                Nacre.Services.WindowTracker.Ignore(h, true);
            };
            Thread.CurrentThread.Priority = ThreadPriority.Highest;
            hook = SetWinEventHook(0x8000 /* OBJECT_CREATE */, 0x8002 /* OBJECT_SHOW */, IntPtr.Zero, proc, 0, 0, 0);
        }
        LockSetForegroundWindow(1); // le volet de Nacre garde la main
        Nacre.Services.WindowTracker.OpeningSecretly = !wasOpen; // sinon les animations de fenêtres lui rendraient son opacité
        try { return PressIn(before, wasOpen, sw); }
        finally
        {
            LockSetForegroundWindow(2);
            Nacre.Services.WindowTracker.OpeningSecretly = false;
            if (hook != IntPtr.Zero) UnhookWinEvent(hook);
            GC.KeepAlive(proc);
            // Une autre appli ouverte au même moment : on lui rend son apparence
            var settings = FindSettings();
            // Sécurité : jamais de fenêtre invisible laissée ouverte
            if (settings == IntPtr.Zero && hidden.Count == 1) PostMessage(hidden[0], 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
            foreach (var h in hidden)
                if (h != settings) SetWindowLong(h, -20, GetWindowLong(h, -20) & ~(0x80000 | 0x80));
            // Le dock ignore ces fenêtres encore un instant, le temps qu'elles disparaissent
            if (hidden.Count > 0)
                new Timer(_ => { foreach (var h in hidden) Nacre.Services.WindowTracker.Ignore(h, false); }, null, 3000, Timeout.Infinite);
        }
    }

    private static bool? PressIn(IntPtr before, bool wasOpen, System.Diagnostics.Stopwatch sw)
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:nightlight") { UseShellExecute = true })?.Dispose();
        var frame = before;
        while (sw.ElapsedMilliseconds < 6000 && (frame == IntPtr.Zero || !IsWindowVisible(frame)))
        {
            Pump(15);
            frame = FindSettings();
        }
        if (frame == IntPtr.Zero) return null;
        if (!wasOpen) SetWindowPos(frame, IntPtr.Zero, -32000, -32000, 0, 0, 0x0001 | 0x0004 | 0x0010);
        try
        {
            var root = System.Windows.Automation.AutomationElement.FromHandle(frame);
            while (sw.ElapsedMilliseconds < 9000)
            {
                foreach (var (id, on) in new[] { ("Off", true), ("On", false) })
                {
                    var b = root.FindFirst(System.Windows.Automation.TreeScope.Descendants,
                        new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.AutomationIdProperty,
                            $"SystemSettings_Display_BlueLight_ManualToggle{id}_Button"));
                    if (b == null) continue;
                    ((System.Windows.Automation.InvokePattern)b.GetCurrentPattern(System.Windows.Automation.InvokePattern.Pattern)).Invoke();
                    Pump(200);
                    return on;
                }
                Pump(40);
            }
            return null;
        }
        finally
        {
            if (!wasOpen) PostMessage(frame, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
        }
    }

    /// <summary>Attend en traitant les messages (le crochet de création des fenêtres en a besoin).</summary>
    private static void Pump(int ms)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        do
        {
            while (PeekMessage(out var m, IntPtr.Zero, 0, 0, 1 /* PM_REMOVE */)) { TranslateMessage(ref m); DispatchMessage(ref m); }
            // Réveil immédiat dès qu'un message arrive (création d'une fenêtre à cacher)
            long left = ms - sw.ElapsedMilliseconds;
            if (left > 0) MsgWaitForMultipleObjectsEx(0, IntPtr.Zero, (uint)left, 0x04FF /* QS_ALLINPUT */, 0x0004 /* MWMO_INPUTAVAILABLE */);
        } while (sw.ElapsedMilliseconds < ms);
    }

    private static string ClassOf(IntPtr h)
    {
        var sb = new System.Text.StringBuilder(32);
        GetClassName(h, sb, sb.Capacity);
        return sb.ToString();
    }

    private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time);
    [StructLayout(LayoutKind.Sequential)] private struct Msg { public IntPtr H; public uint M; public IntPtr W, L; public uint T; public int X, Y; }
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc f, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr h);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool LockSetForegroundWindow(uint code);
    [DllImport("user32.dll")] private static extern uint MsgWaitForMultipleObjectsEx(uint count, IntPtr handles, uint ms, uint wake, uint flags);
    [DllImport("user32.dll")] private static extern bool PeekMessage(out Msg m, IntPtr h, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref Msg m);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref Msg m);

    /// <summary>La fenêtre des Paramètres : un cadre « ApplicationFrameWindow » qui contient l'appli SystemSettings.</summary>
    private static IntPtr FindSettings()
    {
        var pids = System.Diagnostics.Process.GetProcessesByName("SystemSettings").Select(p => { using (p) return p.Id; }).ToArray();
        if (pids.Length == 0) return IntPtr.Zero;
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            if (ClassOf(h) != "ApplicationFrameWindow") return true;
            try
            {
                var el = System.Windows.Automation.AutomationElement.FromHandle(h);
                foreach (var pid in pids)
                    if (el.FindFirst(System.Windows.Automation.TreeScope.Children,
                        new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ProcessIdProperty, pid)) != null)
                    { found = h; return false; }
            }
            catch { }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
}
