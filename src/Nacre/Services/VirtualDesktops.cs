using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Nacre.Services;

/// <summary>Un bureau virtuel de Windows : son identifiant, son nom (vide = pas renommé) et sa place (0 = le premier).</summary>
public readonly record struct Desk(Guid Id, string Name, int Index);

/// <summary>
/// <b>Le seul fichier qui parle aux fonctions cachées (non documentées) de Windows pour les bureaux virtuels.</b>
/// Microsoft les change d'une version à l'autre : ici, la forme de Windows 11 24H2 et suivants (26100, Insider 26300).
/// Au premier usage, on vérifie que Windows répond comme prévu (<see cref="Available"/>) ; sinon, ou si un appel échoue
/// plus tard, tout est coupé et Windows garde ses bureaux, ses raccourcis et sa vue des tâches.
/// <para>Seule <see cref="DesktopOf"/> passe par la fonction officielle (IVirtualDesktopManager). Tout s'appelle depuis le fil
/// de l'interface ; <see cref="Changed"/> y arrive aussi.</para>
/// </summary>
internal static class VirtualDesktops
{
    private static IVirtualDesktopManagerInternal? _manager;
    private static IApplicationViewCollection? _views;
    private static IVirtualDesktopManager? _public;
    private static IVirtualDesktopNotificationService? _notifications;
    private static Listener? _listener;
    private static uint _cookie;
    private static bool? _available;

    /// <summary>Windows a ajouté, retiré, renommé ou changé de bureau (aussi par ses propres raccourcis). Fil de l'interface.</summary>
    public static event Action? Changed;

    /// <summary>Les bureaux virtuels de cette version de Windows sont compris par Nacre.</summary>
    public static bool Available => _available ??= Connect();

    private static bool Connect()
    {
        try
        {
            var shell = (IServiceProvider10)Activator.CreateInstance(Type.GetTypeFromCLSID(ImmersiveShell, true)!)!;
            _manager = (IVirtualDesktopManagerInternal)Query(shell, ManagerService, typeof(IVirtualDesktopManagerInternal).GUID);
            _views = (IApplicationViewCollection)Query(shell, typeof(IApplicationViewCollection).GUID, typeof(IApplicationViewCollection).GUID);
            _public = (IVirtualDesktopManager)Activator.CreateInstance(Type.GetTypeFromCLSID(PublicManager, true)!)!;
            // Vérification : si la forme des fonctions avait changé, les nombres seraient absurdes
            int count = _manager.GetCount();
            var list = ReadList();
            var current = _manager.GetCurrentDesktop().GetId();
            if (count < 1 || count > 200 || list.Count != count || list.All(d => d.Id != current) || list.Any(d => d.Id == Guid.Empty))
                throw new InvalidOperationException($"Réponse inattendue : {count} bureaux, {list.Count} lus");
            Listen(shell);
            return true;
        }
        catch (Exception ex)
        {
            App.Log(new InvalidOperationException("Bureaux virtuels : version de Windows non reconnue, Windows garde la main.", ex));
            Reset();
            return false;
        }
    }

    private static object Query(IServiceProvider10 shell, Guid service, Guid iid)
    {
        int hr = shell.QueryService(ref service, ref iid, out var obj);
        if (hr != 0 || obj == null) Marshal.ThrowExceptionForHR(hr != 0 ? hr : unchecked((int)0x80004002));
        return obj!;
    }

    /// <summary>Windows prévient Nacre des changements (sinon Nacre regarde à chaque changement de fenêtre au premier plan).</summary>
    public static bool Listening => _cookie != 0;

    /// <summary>Être prévenu par Windows. Facultatif : si ça échoue, Nacre regarde à chaque changement de fenêtre au premier plan.</summary>
    private static void Listen(IServiceProvider10 shell)
    {
        try
        {
            _notifications = (IVirtualDesktopNotificationService)Query(shell, NotificationService, typeof(IVirtualDesktopNotificationService).GUID);
            _listener = new Listener();
            _cookie = _notifications.Register(_listener);
        }
        catch (Exception ex)
        {
            App.Log(new InvalidOperationException("Bureaux virtuels : pas d'avis de Windows (Nacre regardera lui-même).", ex));
            (_notifications, _listener, _cookie) = (null, null, 0);
        }
    }

    /// <summary>Nacre se ferme : on ne veut plus d'avis.</summary>
    public static void Stop()
    {
        try { if (_notifications != null && _cookie != 0) _notifications.Unregister(_cookie); } catch { }
        Reset();
    }

    private static void Reset() => (_manager, _views, _public, _notifications, _listener, _cookie) = (null, null, null, null, null, 0);

    /// <summary>
    /// Un appel qui échoue : l'Explorateur a peut-être redémarré (les liens avec lui sont rompus). On se reconnecte une fois ;
    /// si ça ne suffit pas, tout est coupé.
    /// </summary>
    private static T Call<T>(Func<T> body, T failed)
    {
        if (!Available) return failed;
        try { return body(); }
        catch (Exception first)
        {
            Reset();
            _available = Connect();
            if (_available == true)
            {
                try { return body(); }
                catch (Exception ex) { App.Log(ex); }
            }
            else App.Log(first);
            return failed;
        }
    }

    // ------------------------------------------------------------ lecture

    private static List<Desk> ReadList()
    {
        var list = new List<Desk>();
        _manager!.GetDesktops(out var array);
        array.GetCount(out uint n);
        var iid = typeof(IVirtualDesktop).GUID;
        for (uint i = 0; i < n; i++)
        {
            array.GetAt(i, ref iid, out var o);
            var d = (IVirtualDesktop)o;
            list.Add(new Desk(d.GetId(), NameOf(d), (int)i));
        }
        return list;
    }

    private static string NameOf(IVirtualDesktop d)
    {
        var h = d.GetName();
        if (h == IntPtr.Zero) return "";
        try { return Marshal.PtrToStringUni(WindowsGetStringRawBuffer(h, out uint len), (int)len) ?? ""; }
        finally { WindowsDeleteString(h); }
    }

    /// <summary>Les bureaux, dans l'ordre (vide si indisponible).</summary>
    public static List<Desk> List() => Call(ReadList, new List<Desk>());

    /// <summary>Le bureau affiché en ce moment (Guid.Empty si indisponible).</summary>
    public static Guid Current() => Call(() => _manager!.GetCurrentDesktop().GetId(), Guid.Empty);

    /// <summary>Le bureau d'une fenêtre (fonction officielle de Windows). Guid.Empty : sur tous les bureaux, ou inconnu.</summary>
    public static Guid DesktopOf(IntPtr hwnd)
    {
        if (!Available || _public == null) return Guid.Empty;
        try { return _public.GetWindowDesktopId(hwnd, out var id) == 0 ? id : Guid.Empty; }
        catch { return Guid.Empty; }
    }

    // ------------------------------------------------------------ actions

    private static IVirtualDesktop Find(Guid id) => _manager!.FindDesktop(ref id);

    /// <summary>Affiche un autre bureau, tout de suite (l'animation est celle de Nacre).</summary>
    public static bool Switch(Guid id) => Call(() => { _manager!.SwitchDesktop(Find(id)); return true; }, false);

    /// <summary>Ajoute un bureau à la fin. Rend son identifiant (Guid.Empty en cas d'échec).</summary>
    public static Guid Create() => Call(() => _manager!.CreateDesktop().GetId(), Guid.Empty);

    /// <summary>Retire un bureau ; ses fenêtres vont sur <paramref name="fallback"/> (Windows s'en charge).</summary>
    public static bool Remove(Guid id, Guid fallback) => Call(() => { _manager!.RemoveDesktop(Find(id), Find(fallback)); return true; }, false);

    /// <summary>Renomme un bureau (vide = nom par défaut).</summary>
    public static bool Rename(Guid id, string name) => Call(() =>
    {
        WindowsCreateString(name, (uint)name.Length, out var h);
        try { _manager!.SetDesktopName(Find(id), h); }
        finally { WindowsDeleteString(h); }
        return true;
    }, false);

    /// <summary>Envoie une fenêtre (de n'importe quelle appli) sur un autre bureau.</summary>
    public static bool Move(IntPtr hwnd, Guid id) => Call(() =>
    {
        if (_views!.GetViewForHwnd(hwnd, out var view) != 0 || view == IntPtr.Zero) return false;
        try { _manager!.MoveViewToDesktop(view, Find(id)); }
        finally { Marshal.Release(view); }
        return true;
    }, false);

    // ------------------------------------------------------------ avis de Windows

    private static int _pinged;

    /// <summary>Plusieurs avis à la suite (un changement de bureau en donne trois ou quatre) : un seul <see cref="Changed"/>.</summary>
    private static void Ping()
    {
        if (Interlocked.Exchange(ref _pinged, 1) == 1) return;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            Interlocked.Exchange(ref _pinged, 0);
            try { Changed?.Invoke(); } catch (Exception ex) { App.Log(ex); }
        });
    }

    [ComVisible(true)]
    private sealed class Listener : IVirtualDesktopNotification
    {
        // Les paramètres ne servent pas : on relit tout. Chaque avis se contente de prévenir.
        public void VirtualDesktopCreated(IntPtr d) => Ping();
        public void VirtualDesktopDestroyBegin(IntPtr d, IntPtr f) { }
        public void VirtualDesktopDestroyFailed(IntPtr d, IntPtr f) => Ping();
        public void VirtualDesktopDestroyed(IntPtr d, IntPtr f) => Ping();
        public void VirtualDesktopMoved(IntPtr d, int from, int to) => Ping();
        public void VirtualDesktopNameChanged(IntPtr d, IntPtr name) => Ping();
        public void ViewVirtualDesktopChanged(IntPtr view) => Ping();
        public void CurrentVirtualDesktopChanged(IntPtr old, IntPtr now) => Ping();
        public void VirtualDesktopWallpaperChanged(IntPtr d, IntPtr path) { }
        public void VirtualDesktopSwitched(IntPtr d) => Ping();
        public void RemoteVirtualDesktopConnected(IntPtr d) { }
    }

    // ------------------------------------------------------------ interfaces de Windows (24H2 et suivants)

    private static readonly Guid ImmersiveShell = new("C2F03A33-21F5-47FA-B4BB-156362A2F239");
    private static readonly Guid ManagerService = new("C5E0CDCA-7B6E-41B2-9FC4-D93975CC467B");
    private static readonly Guid NotificationService = new("A501FDEC-4A09-464C-AE4E-1B9C21B84918");
    private static readonly Guid PublicManager = new("AA509086-5CA9-4C25-8F95-589D3C07B48A");

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider10
    {
        [PreserveSig] int QueryService(ref Guid service, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? obj);
    }

    [ComImport, Guid("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IObjectArray
    {
        void GetCount(out uint count);
        void GetAt(uint index, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object obj);
    }

    [ComImport, Guid("3F07F4BE-B107-441A-AF0F-39D82529072C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVirtualDesktop
    {
        bool IsViewVisible(IntPtr view);
        Guid GetId();
        IntPtr GetName();          // HSTRING
        IntPtr GetWallpaperPath(); // HSTRING
        bool IsRemote();
    }

    [ComImport, Guid("53F5CA0B-158F-4124-900C-057158060B27"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVirtualDesktopManagerInternal
    {
        int GetCount();
        void MoveViewToDesktop(IntPtr view, IVirtualDesktop desktop);
        bool CanViewMoveDesktops(IntPtr view);
        IVirtualDesktop GetCurrentDesktop();
        void GetDesktops(out IObjectArray desktops);
        [PreserveSig] int GetAdjacentDesktop(IVirtualDesktop from, int direction, out IVirtualDesktop desktop);
        void SwitchDesktop(IVirtualDesktop desktop);
        void SwitchDesktopAndMoveForegroundView(IVirtualDesktop desktop);
        IVirtualDesktop CreateDesktop();
        void MoveDesktop(IVirtualDesktop desktop, int index);
        void RemoveDesktop(IVirtualDesktop desktop, IVirtualDesktop fallback);
        IVirtualDesktop FindDesktop(ref Guid id);
        void GetDesktopSwitchIncludeExcludeViews(IVirtualDesktop desktop, out IObjectArray a, out IObjectArray b);
        void SetDesktopName(IVirtualDesktop desktop, IntPtr name); // HSTRING
    }

    [ComImport, Guid("1841C6D7-4F9D-42C0-AF41-8747538F10E5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationViewCollection
    {
        [PreserveSig] int GetViews(out IntPtr array);
        [PreserveSig] int GetViewsByZOrder(out IntPtr array);
        [PreserveSig] int GetViewsByAppUserModelId([MarshalAs(UnmanagedType.LPWStr)] string id, out IntPtr array);
        [PreserveSig] int GetViewForHwnd(IntPtr hwnd, out IntPtr view);
    }

    [ComImport, Guid("0CD45E71-D927-4F15-8B0A-8FEF525337BF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVirtualDesktopNotificationService
    {
        uint Register(IVirtualDesktopNotification notification);
        void Unregister(uint cookie);
    }

    [ComImport, Guid("B9E5E94D-233E-49AB-AF5C-2B4541C3AADE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVirtualDesktopNotification
    {
        void VirtualDesktopCreated(IntPtr desktop);
        void VirtualDesktopDestroyBegin(IntPtr desktop, IntPtr fallback);
        void VirtualDesktopDestroyFailed(IntPtr desktop, IntPtr fallback);
        void VirtualDesktopDestroyed(IntPtr desktop, IntPtr fallback);
        void VirtualDesktopMoved(IntPtr desktop, int from, int to);
        void VirtualDesktopNameChanged(IntPtr desktop, IntPtr name);
        void ViewVirtualDesktopChanged(IntPtr view);
        void CurrentVirtualDesktopChanged(IntPtr old, IntPtr now);
        void VirtualDesktopWallpaperChanged(IntPtr desktop, IntPtr path);
        void VirtualDesktopSwitched(IntPtr desktop);
        void RemoteVirtualDesktopConnected(IntPtr desktop);
    }

    /// <summary>La fonction officielle (documentée) de Windows.</summary>
    [ComImport, Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVirtualDesktopManager
    {
        [PreserveSig] int IsWindowOnCurrentVirtualDesktop(IntPtr hwnd, out int on);
        [PreserveSig] int GetWindowDesktopId(IntPtr hwnd, out Guid id);
        [PreserveSig] int MoveWindowToDesktop(IntPtr hwnd, ref Guid id);
    }

    [DllImport("combase.dll", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string text, uint length, out IntPtr hstring);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(IntPtr hstring);
    [DllImport("combase.dll")] private static extern IntPtr WindowsGetStringRawBuffer(IntPtr hstring, out uint length);
}
