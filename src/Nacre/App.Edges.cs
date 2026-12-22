using System.Windows.Threading;
using Nacre.Services;
using Nacre.Views;
using static Nacre.Native.NativeMethods;

namespace Nacre;

/// <summary>
/// Les bords actifs du haut de l'écran : la souris tout en haut au milieu fait sortir la Dynamic Island,
/// la souris dans le coin en haut à droite fait sortir le volet des notifications.
/// Une seule petite vérification de la position de la souris toutes les 120 ms (rien d'autre).
/// </summary>
public partial class App
{
    private readonly DispatcherTimer _edges = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
    private IslandWindow? _island;
    private NotificationWindow? _notifs;
    private int _islandDwell;

    private void StartEdges()
    {
        _edges.Tick += (_, _) => WatchTopEdge();
        _edges.Start();
    }

    private void WatchTopEdge()
    {
        if (!GetCursorPos(out var c)) return;
        var t = Theme.Current;
        // Pas pendant un jeu ou une vidéo en plein écran
        bool quiet = FullScreen.OnPrimary;
        var iv = TimeSpan.FromMilliseconds(quiet ? 600 : 120);
        if (_edges.Interval != iv) _edges.Interval = iv;
        if (quiet || _desktop?.IsExpanded == true) { _islandDwell = 0; return; }
        int sw = GetSystemMetrics(SM_CXSCREEN);
        double dpi = _bar != null ? System.Windows.Media.VisualTreeHelper.GetDpi(_bar).DpiScaleX : 1;

        bool top = Screens.MouseAtTop(c.X, c.Y);
        // Il faut rester un court instant au bord (évite les sorties quand la souris passe juste par là)
        bool middle = top && Math.Abs(c.X - sw / 2.0) <= Math.Max(80, t.IslandZone) * dpi / 2;
        _islandDwell = t.IslandEnabled && middle ? _islandDwell + 1 : 0;
        if (_islandDwell == 2 && _island?.IsOpen != true)
        {
            _island ??= new IslandWindow();
            _island.Open();
        }

    }

    public void OpenNotifications()
    {
        _notifs ??= new NotificationWindow();
        _notifs.Open();
    }

    /// <summary>La cloche du petit dock : ouvre ou range le volet des notifications.</summary>
    public void ToggleNotifications()
    {
        _notifs ??= new NotificationWindow();
        _notifs.Toggle();
    }
}
