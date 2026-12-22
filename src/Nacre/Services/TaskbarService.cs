using System.Text;
using System.Windows.Threading;
using static Nacre.Native.NativeMethods;

namespace Nacre.Services;

/// <summary>
/// Masque la barre des tâches Windows de l'écran principal tant que Nacre tourne (les autres écrans gardent la leur), et la remet exactement
/// comme avant à la fermeture (même après un plantage, au lancement suivant ou via --restaurer-barre).
/// </summary>
public sealed class TaskbarService
{
    private readonly Settings _settings;
    private readonly DispatcherTimer _timer;
    public bool Hidden { get; private set; }

    public TaskbarService(Settings settings)
    {
        _settings = settings;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _timer.Tick += (_, _) => { if (Hidden) HideWindows(); };
    }

    /// <summary>La barre de Windows (celle d'Explorer), jamais la zone de notification que Nacre crée lui-même.</summary>
    public static IntPtr Tray => AllTaskbars().FirstOrDefault(h => ClassOf(h) == "Shell_TrayWnd");

    private static readonly uint OwnPid = (uint)Environment.ProcessId;

    private static string ClassOf(IntPtr h)
    {
        var sb = new StringBuilder(64);
        GetClassName(h, sb, sb.Capacity);
        return sb.ToString();
    }

    /// <summary>Les barres de Windows, cherchées directement par leur nom de classe (bien moins coûteux que de passer toutes les fenêtres en revue).</summary>
    /// <param name="others">Aussi celles des autres écrans.</param>
    private static List<IntPtr> AllTaskbars(bool others = false)
    {
        var list = new List<IntPtr>();
        foreach (var cls in others ? new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" } : new[] { "Shell_TrayWnd" })
        {
            IntPtr h = IntPtr.Zero;
            while ((h = FindWindowEx(IntPtr.Zero, h, cls, null)) != IntPtr.Zero)
            {
                GetWindowThreadProcessId(h, out uint pid);
                if (pid != OwnPid) list.Add(h);
            }
        }
        return list;
    }

    private static int GetState()
    {
        var abd = new APPBARDATA { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<APPBARDATA>(), hWnd = Tray };
        return (int)SHAppBarMessage(ABM_GETSTATE, ref abd);
    }

    private static void SetState(int state)
    {
        var abd = new APPBARDATA
        {
            cbSize = System.Runtime.InteropServices.Marshal.SizeOf<APPBARDATA>(),
            hWnd = Tray,
            lParam = new IntPtr(state),
        };
        SHAppBarMessage(ABM_SETSTATE, ref abd);
    }

    public void Hide()
    {
        if (Tray == IntPtr.Zero) return;
        if (_settings.SavedTaskbarState == null)
        {
            _settings.SavedTaskbarState = GetState();
            _settings.Save();
        }
        // Le mode « masquer automatiquement » libère la place en bas de l'écran.
        SetState(ABS_AUTOHIDE);
        Hidden = true;
        HideWindows();
        _timer.Start();
    }

    private static void HideWindows()
    {
        foreach (var h in AllTaskbars())
            if (IsWindowVisible(h)) ShowWindow(h, SW_HIDE);
    }

    public void Restore()
    {
        _timer.Stop();
        Hidden = false;
        RestoreFromSettings(_settings);
    }

    /// <summary>Remet la barre Windows (utilisable sans instance en cours).</summary>
    public static void RestoreFromSettings(Settings settings)
    {
        SetState(settings.SavedTaskbarState ?? ABS_ALWAYSONTOP);
        foreach (var h in AllTaskbars(others: true)) ShowWindow(h, SW_SHOW); // les autres écrans : cachées par les versions d'avant la 1.4
        LiveWallpaper.RestoreDesktopIcons(); // masquées pendant un fond animé
        settings.SavedTaskbarState = null;
        settings.Save();
    }
}
