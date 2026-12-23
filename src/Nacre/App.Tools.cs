using Nacre.Services;
using Nacre.Views;

namespace Nacre;

/// <summary>
/// Les outils du quotidien (tâche 6) : touches de volume et de luminosité avec l'indicateur dans l'île, outil de capture,
/// historique du presse-papiers. Tout passe par le crochet clavier commun ; coupé (ou Nacre arrêté), Windows reprend ses touches.
/// </summary>
public partial class App
{
    private long _brightKeyAt;

    private void StartTools()
    {
        Brightness.Changed += level =>
        {
            // L'indicateur ne sort que pour les touches (pas pour le curseur des réglages rapides)
            if (Environment.TickCount64 - _brightKeyAt < 1500) ShowLevel(LevelMath.BrightGlyph(level), level / 100.0, $"{level} %");
        };
        Brightness.Silent += () => ShowLevel("\uE706", 0, "—");
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Brightness.ScreensChanged();
        Microsoft.Win32.SystemEvents.PowerModeChanged += (_, e) =>
        {
            if (e.Mode != Microsoft.Win32.PowerModes.Resume) return;
            Brightness.ScreensChanged();
            Dispatcher.BeginInvoke(ApplyLight); // l'heure a pu passer pendant la veille
        };
        _lightTimer.Tick += (_, _) => ApplyLight();
        ApplyLight();
        Brightness.Refresh(); // une seule question à l'écran, sur un fil à part : savoir s'il se règle
        Theme.Changed += ApplyTools;
        ApplyTools();
#if DEBUG
        NightTest.Start();
        FilesTest.Start();
#endif
    }

    /// <summary>Les interrupteurs de l'onglet « Outils » : s'appliquent tout de suite.</summary>
    private void ApplyTools()
    {
        var t = Theme.Current;
        _keys.ConfigureTools(t.VolumeOsd, t.BrightnessKeys, t.CaptureTool, t.ClipboardHistory);
        if (t.ClipboardHistory) ClipboardHistory.Start(); else ClipboardHistory.Stop();
    }

    private readonly System.Windows.Threading.DispatcherTimer _lightTimer = new();

    /// <summary>
    /// Luminosité selon l'heure : met celle du moment, puis dort jusqu'au prochain changement (un seul réveil, pas de surveillance).
    /// Entre deux, la personne règle ce qu'elle veut : rien n'est remis avant l'heure suivante.
    /// </summary>
    internal void ApplyLight()
    {
        _lightTimer.Stop();
        var l = Settings.Light;
        if (!l.Schedule) return;
        var (day, next) = LevelMath.DayPart(DateTime.Now.TimeOfDay, l.DayAt, l.NightAt);
        Brightness.Set(day ? l.Day : l.Night);
        _lightTimer.Interval = next + TimeSpan.FromSeconds(1);
        _lightTimer.Start();
    }

    /// <summary>Une touche des outils (voir <see cref="KeyLogic"/>).</summary>
    private void OnToolKey(KeyCommand command)
    {
        switch (command)
        {
            case KeyCommand.VolumeUp or KeyCommand.VolumeDown:
                if (CoreAudio.Read() is not var (v, _, _)) return;
                float next = LevelMath.VolumeStep(v, command == KeyCommand.VolumeUp);
                CoreAudio.SetVolume(next);
                ShowLevel(LevelMath.VolumeGlyph(next, false), next, $"{Math.Round(next * 100)} %");
                return;
            case KeyCommand.VolumeMute:
                if (CoreAudio.Read() is not var (vol, muted, _)) return;
                CoreAudio.SetMute(!muted);
                ShowLevel(LevelMath.VolumeGlyph(vol, !muted), !muted ? 0 : vol, !muted ? T("Muet") : $"{Math.Round(vol * 100)} %");
                return;
            case KeyCommand.BrightUp or KeyCommand.BrightDown:
                _brightKeyAt = Environment.TickCount64;
                Brightness.Step(command == KeyCommand.BrightUp);
                return;
            case KeyCommand.Capture:
                OverviewWindow.Dismiss();
                CaptureWindow.Start();
                return;
            case KeyCommand.Clipboard:
                Trace("Windows + V, historique " + (ClipboardHistory.Running ? "en marche" : "coupé"));
                if (ClipboardHistory.Running) ClipboardWindow.Toggle();
                return;
        }
    }

    [System.Diagnostics.Conditional("DEBUG")]
    internal static void Trace(string what)
    {
        if (Environment.GetEnvironmentVariable("NACRE_TEST_OUTILS") is { Length: > 0 } file)
            try { File.AppendAllText(file, $"{DateTime.Now:HH:mm:ss.fff} {what}\n"); } catch { }
    }

    private void ShowLevel(string glyph, double value, string text)
    {
        if (_quitting) return;
        _island ??= new IslandWindow();
        _island.ShowLevel(glyph, value, text);
    }
}
