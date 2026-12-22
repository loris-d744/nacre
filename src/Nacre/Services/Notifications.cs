using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Nacre.Services;

/// <summary>Une notification affichée dans le volet : celle d'une appli (via Windows) ou de Nacre.</summary>
public sealed class NotificationItem
{
    public string Key { get; init; } = "";
    public string App { get; init; } = "";
    public string Title { get; init; } = "";
    public string Body { get; init; } = "";
    public DateTime Time { get; init; }
    public string Glyph { get; init; } = "";
    public ImageSource? Icon { get; set; }
    /// <summary>Notification de Windows (son numéro) ; null = notification de Nacre.</summary>
    public uint? WindowsId { get; init; }
}

/// <summary>
/// Le centre de notifications : les notifications de Windows (si Windows nous laisse les lire,
/// Paramètres > Confidentialité > Notifications) et celles de Nacre (nouveau jeu, minuteur…).
/// </summary>
public static class Notifications
{
    public static event Action? Changed;
    /// <summary>Une nouvelle notification vient d'arriver (pour la bulle en haut à droite).</summary>
    public static event Action<NotificationItem>? Arrived;
    private static HashSet<string>? _known;

    private static readonly List<NotificationItem> _windows = new();
    private static readonly Dictionary<string, ImageSource?> _logos = new();
    private static UserNotificationListener? _listener;
    private static readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private static string _lastSignature = "";

    /// <summary>Windows laisse Nacre lire les notifications des applis.</summary>
    public static bool WindowsAccess { get; private set; }

    /// <summary>Moment où le volet a été ouvert pour la dernière fois (le reste est « non lu »).</summary>
    public static DateTime SeenUntil { get; private set; } = DateTime.Now;

    private static Settings S => App.Current.Settings;

    /// <summary>Mode vitrine : notifications de démonstration montrées à la place des vraies.</summary>
    internal static List<NotificationItem>? Demo { get; set; }

    public static IReadOnlyList<NotificationItem> Items
    {
        get
        {
            if (Demo != null) return Demo;
            var own = S.Notifications.Select(n => new NotificationItem
            {
                Key = "mb:" + n.Id, App = n.App, Title = n.Title, Body = n.Body, Time = n.Time, Glyph = n.Glyph,
                Icon = _logos.GetValueOrDefault(n.App),
            });
            return own.Concat(_windows).OrderByDescending(n => n.Time).ToList();
        }
    }

    public static int Unread => Items.Count(n => n.Time > SeenUntil);

    public static void MarkSeen()
    {
        SeenUntil = DateTime.Now;
        Changed?.Invoke();
    }

    /// <summary>Ajoute une notification de Nacre (gardée jusqu'à ce qu'on l'efface, 50 au plus).</summary>
    public static void Post(string title, string body, string glyph = "", string app = "Nacre")
    {
        void Do()
        {
            S.Notifications.Add(new NotificationRecord { Title = title, Body = body, Glyph = glyph, App = app, Time = DateTime.Now });
            if (S.Notifications.Count > 50) S.Notifications.RemoveRange(0, S.Notifications.Count - 50);
            S.Save();
            Changed?.Invoke();
            var r = S.Notifications[^1];
            Arrived?.Invoke(new NotificationItem { Key = "mb:" + r.Id, App = r.App, Title = r.Title, Body = r.Body, Time = r.Time, Glyph = r.Glyph });
        }
        if (App.Current.Dispatcher.CheckAccess()) Do(); else App.Current.Dispatcher.BeginInvoke(Do);
    }

    public static void Dismiss(NotificationItem n)
    {
        if (n.WindowsId is uint id)
        {
            try { _listener?.RemoveNotification(id); } catch (Exception ex) { App.Log(ex); }
            _windows.RemoveAll(w => w.Key == n.Key);
        }
        else if (S.Notifications.RemoveAll(r => "mb:" + r.Id == n.Key) > 0) S.Save();
        Changed?.Invoke();
    }

    public static void ClearAll()
    {
        if (_windows.Count > 0) { try { _listener?.ClearNotifications(); }
            // Windows refuse parfois de tout effacer d'un coup (appli désinstallée…) : une par une
            catch { foreach (var w in _windows) try { _listener?.RemoveNotification(w.WindowsId!.Value); } catch { } } }
        _windows.Clear();
        S.Notifications.Clear();
        S.Save();
        Changed?.Invoke();
    }

    /// <summary>Demande à Windows l'accès aux notifications des applis, puis les relève toutes les 1,5 seconde.</summary>
    public static async Task StartAsync()
    {
        try
        {
            _listener = UserNotificationListener.Current;
            var status = _listener.GetAccessStatus();
            if (status == UserNotificationListenerAccessStatus.Unspecified)
                status = await _listener.RequestAccessAsync();
            WindowsAccess = status == UserNotificationListenerAccessStatus.Allowed;
        }
        catch (Exception ex)
        {
            // Sans identité d'appli, Windows peut refuser : on garde alors les notifications de Nacre
            WindowsAccess = false;
            App.Log(ex);
        }
        Changed?.Invoke();
        if (!WindowsAccess) return;
        _poll.Tick += async (_, _) => await PollAsync();
        _poll.Start();
        await PollAsync();
    }

    private static bool _polling;

    private static async Task PollAsync()
    {
        if (_polling || _listener == null) return;
        _polling = true;
        try
        {
            var list = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
            var sig = string.Join(",", list.Select(n => n.Id));
            if (sig == _lastSignature) return;
            _lastSignature = sig;
            var items = new List<NotificationItem>();
            foreach (var n in list)
            {
                try
                {
                    string app = "", title = "", body = "";
                    try { app = n.AppInfo?.DisplayInfo?.DisplayName ?? ""; } catch { }
                    var binding = n.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
                    if (binding != null)
                    {
                        var texts = binding.GetTextElements().Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
                        title = texts.FirstOrDefault() ?? "";
                        body = string.Join("\n", texts.Skip(1));
                    }
                    var item = new NotificationItem
                    {
                        Key = "win:" + n.Id, WindowsId = n.Id, App = string.IsNullOrEmpty(app) ? "Appli" : app,
                        Title = title, Body = body, Time = n.CreationTime.LocalDateTime, Glyph = "",
                    };
                    item.Icon = await LogoAsync(n, item.App);
                    items.Add(item);
                }
                catch (Exception ex) { App.Log(ex); }
            }
            // Les nouvelles (pas celles déjà là au démarrage) : Nacre les reprend à son compte et les retire
            // de Windows, ce qui ferme aussi la bulle de Windows en bas à droite ; elles sortent en haut à droite.
            var fresh = _known != null && Theme.Current.NotifToasts
                ? items.Where(i => !_known.Contains(i.Key)).OrderBy(i => i.Time).ToList()
                : new List<NotificationItem>();
            _known = items.Select(i => i.Key).ToHashSet();
            foreach (var it in fresh)
            {
                try { _listener.RemoveNotification(it.WindowsId!.Value); } catch (Exception ex) { App.Log(ex); }
                items.Remove(it);
                var rec = new NotificationRecord { App = it.App, Title = it.Title, Body = it.Body, Time = it.Time, Glyph = "\uEA8F" };
                S.Notifications.Add(rec);
                Arrived?.Invoke(new NotificationItem { Key = "mb:" + rec.Id, App = rec.App, Title = rec.Title, Body = rec.Body, Time = rec.Time, Glyph = rec.Glyph, Icon = it.Icon });
            }
            if (fresh.Count > 0)
            {
                if (S.Notifications.Count > 50) S.Notifications.RemoveRange(0, S.Notifications.Count - 50);
                S.Save();
            }
            _windows.Clear();
            _windows.AddRange(items);
            Changed?.Invoke();
        }
        catch (Exception ex) { App.Log(ex); }
        finally { _polling = false; }
    }

    private static async Task<ImageSource?> LogoAsync(UserNotification n, string app)
    {
        if (_logos.TryGetValue(app, out var cached)) return cached;
        ImageSource? img = null;
        try
        {
            var stream = n.AppInfo?.DisplayInfo?.GetLogo(new global::Windows.Foundation.Size(64, 64));
            if (stream != null)
            {
                using var ras = await stream.OpenReadAsync();
                using var s = ras.AsStreamForRead();
                var ms = new MemoryStream();
                await s.CopyToAsync(ms);
                ms.Position = 0;
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.DecodePixelWidth = 64;
                bmp.EndInit();
                bmp.Freeze();
                img = bmp;
            }
        }
        catch { }
        _logos[app] = img;
        return img;
    }

    /// <summary>« à l'instant », « il y a 5 min », « hier à 14:05 »…</summary>
    public static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        if (d.TotalSeconds < 60) return T("à l'instant");
        if (d.TotalMinutes < 60) return T("il y a {0} min", (int)d.TotalMinutes);
        if (t.Date == DateTime.Today) return t.ToString("HH:mm");
        if (t.Date == DateTime.Today.AddDays(-1)) return T("hier, {0}", t.ToString("HH:mm"));
        return t.ToString("d MMM, HH:mm", L.Culture);
    }
}
