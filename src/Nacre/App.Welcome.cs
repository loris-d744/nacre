using System.Windows.Threading;
using Nacre.Services;
using Nacre.Views;

namespace Nacre;

/// <summary>La fenêtre d'accueil (premier lancement) et celle des nouveautés (une fois après une mise à jour).</summary>
public partial class App
{
    /// <summary>Modes qui photographient ou mesurent : jamais de fenêtre par-dessus.</summary>
    private static readonly HashSet<string> TestModes = new() { "--capture", "--vitrine", "--ambiances", "--menus", "--parametres" };

    private void StartWelcome()
    {
        var kind = Welcome.What(Settings.Seen);
        if (kind == Welcome.Kind.None) return;
        // Le bureau d'abord ; jamais par-dessus un jeu ou une vidéo en plein écran : on attend la fin
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        t.Tick += (_, _) =>
        {
            if (FullScreen.Active || SettingsWindow.Current != null) return;
            t.Stop();
            if (!_quitting) WelcomeWindow.Show(kind);
        };
        t.Start();
    }
}
