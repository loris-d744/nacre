using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Nacre.Services;

/// <summary>
/// L'historique du presse-papiers (Windows + V). Windows prévient à chaque copie (<c>AddClipboardFormatListener</c>) : rien
/// n'est relu en boucle. <b>Vie privée</b> : tout reste dans la mémoire de Nacre et s'efface quand il s'arrête, sauf les
/// épingles, gardées dans <c>%APPDATA%\Nacre\presse-papiers.bin</c>, chiffré pour le seul compte Windows de l'utilisateur.
/// Jamais rien dans les journaux. Ce qu'un gestionnaire de mots de passe marque « à exclure » n'est jamais gardé.
/// </summary>
public static class ClipboardHistory
{
    private const int WM_CLIPBOARDUPDATE = 0x031D;
    private static readonly uint FormatExclude = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    private static readonly uint FormatCanInclude = RegisterClipboardFormat("CanIncludeInClipboardHistory");
    private static readonly uint FormatIgnore = RegisterClipboardFormat("Clipboard Viewer Ignore");

    private static HwndSource? _window;
    private static DispatcherTimer? _later;
    private static int _tries;
    private static string? _selfKey;
    private static long _selfAt, _ownImageAt = -10_000;
    private static long _generation; // une image encore en préparation quand l'historique est vidé est oubliée

    public static ClipList List { get; } = new();
    public static bool Running => _window != null;
    /// <summary>L'historique a changé. Toujours sur le fil de l'interface.</summary>
    public static event Action? Changed;

    private static string PinFile => Path.Combine(Settings.Folder, "presse-papiers.bin");

    public static void Start()
    {
        if (_window != null) return;
        var p = new HwndSourceParameters("Nacre — presse-papiers") { ParentWindow = new IntPtr(-3) /* HWND_MESSAGE */, Width = 0, Height = 0, WindowStyle = 0 };
        _window = new HwndSource(p);
        _window.AddHook(Hook);
        if (!AddClipboardFormatListener(_window.Handle)) App.Log(new InvalidOperationException("Presse-papiers : écoute refusée " + Marshal.GetLastWin32Error()));
        List.Restore(LoadPins());
        Changed?.Invoke();
    }

    /// <summary>Coupé : Windows + V redevient celui de Windows, et tout ce qui n'est pas épinglé est effacé.</summary>
    public static void Stop()
    {
        if (_window == null) return;
        RemoveClipboardFormatListener(_window.Handle);
        _window.Dispose();
        _window = null;
        _later?.Stop();
        Interlocked.Increment(ref _generation);
        List.ClearUnpinned();
        Changed?.Invoke();
        Memory.TrimSoon();
    }

    private static IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE)
        {
            // L'appli qui copie écrit souvent plusieurs formats d'affilée : on lit un instant après
            _tries = 0;
            Later(60);
        }
        return IntPtr.Zero;
    }

    private static void Later(int ms)
    {
        if (_later == null) { _later = new DispatcherTimer(DispatcherPriority.Background); _later.Tick += (_, _) => { _later!.Stop(); Read(); }; }
        _later.Interval = TimeSpan.FromMilliseconds(ms);
        _later.Stop();
        _later.Start();
    }

    private static void Read()
    {
        if (_window == null) return;
        // Une capture de Nacre : son PNG arrive tout prêt (AddOwnImage)
        if (Environment.TickCount64 - _ownImageAt < 2000) { _ownImageAt = -10_000; return; }
        // Ce que Nacre vient lui-même de remettre (coller depuis l'historique) remonte seulement en haut
        if (_selfKey != null && Environment.TickCount64 - _selfAt < 2000)
        {
            var mine = List.Items.FirstOrDefault(x => x.Key == _selfKey);
            _selfKey = null;
            if (mine != null) { List.Add(mine); Changed?.Invoke(); return; }
        }
        try
        {
            if (!ClipRules.Keep(IsClipboardFormatAvailable(FormatExclude), IsClipboardFormatAvailable(FormatIgnore), CanInclude())) return;
            if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList().Cast<string>().Where(f => !string.IsNullOrEmpty(f)).ToArray();
                if (files.Length > 0) Add(new ClipItem { Kind = ClipKind.Files, Files = files, Key = "f:" + Hash(string.Join("\n", files)) });
            }
            else if (Clipboard.ContainsText())
            {
                string text = Clipboard.GetText();
                if (ClipRules.KeepText(text)) Add(new ClipItem { Kind = ClipKind.Text, Text = text, Key = "t:" + Hash(text) });
            }
            else if (Clipboard.ContainsImage() && Clipboard.GetImage() is BitmapSource img && ClipRules.KeepImage(img.PixelWidth, img.PixelHeight))
                AddImage(img);
        }
        catch (COMException)
        {
            // Une autre appli tient le presse-papiers : on réessaie un peu plus tard (3 fois au plus)
            if (++_tries <= 3) Later(120 * _tries);
        }
        catch (Exception ex) { App.Log(ex); }
    }

    private static void Add(ClipItem item)
    {
        List.Add(item);
        Changed?.Invoke();
    }

    /// <summary>L'image est copiée en pixels (rapide), puis compressée en PNG sur un autre fil.</summary>
    private static void AddImage(BitmapSource img)
    {
        var bgra = img.Format == PixelFormats.Bgra32 ? img : new FormatConvertedBitmap(img, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
        var pixels = Pixels(bgra);
        double dpiX = img.DpiX > 0 ? img.DpiX : 96, dpiY = img.DpiY > 0 ? img.DpiY : 96;
        long gen = Interlocked.Read(ref _generation);
        var ui = Dispatcher.CurrentDispatcher;
        Task.Run(() =>
        {
            var png = ScreenGrab.Png(BitmapSource.Create(w, h, dpiX, dpiY, PixelFormats.Bgra32, null, pixels, stride));
            AddPng(ui, gen, ImageKey(pixels), png, w, h);
        });
    }

    private static byte[] Pixels(BitmapSource bgra)
    {
        int stride = bgra.PixelWidth * 4;
        var pixels = new byte[stride * bgra.PixelHeight];
        bgra.CopyPixels(pixels, stride, 0);
        return pixels;
    }

    private static string ImageKey(byte[] pixels) => "i:" + Convert.ToHexString(SHA256.HashData(pixels));

    private static void AddPng(Dispatcher ui, long gen, string key, byte[] png, int w, int h) => ui.BeginInvoke(() =>
    {
        if (_window == null || Interlocked.Read(ref _generation) != gen) return;
        Add(new ClipItem { Kind = ClipKind.Image, Key = key, Png = png, PixelWidth = w, PixelHeight = h });
        Memory.TrimSoon();
    });

    /// <summary>À appeler juste avant de copier une capture : elle ne sera pas relue, <see cref="AddOwnImage"/> l'apporte. Faux si l'historique est coupé.</summary>
    public static bool ExpectOwnImage()
    {
        if (_window == null) return false;
        _ownImageAt = Environment.TickCount64;
        return true;
    }

    /// <summary>Range une capture de Nacre dans l'historique, avec son PNG déjà fait. Depuis un autre fil (image figée).</summary>
    public static void AddOwnImage(BitmapSource image, byte[] png)
    {
        if (System.Windows.Application.Current?.Dispatcher is not { } ui) return;
        long gen = Interlocked.Read(ref _generation);
        var bgra = image.Format == PixelFormats.Bgra32 ? image : new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        AddPng(ui, gen, ImageKey(Pixels(bgra)), png, image.PixelWidth, image.PixelHeight);
    }

    /// <summary>La valeur de « CanIncludeInClipboardHistory » (0 = ne pas garder), null si l'appli ne l'a pas mise.</summary>
    private static int? CanInclude()
    {
        if (!IsClipboardFormatAvailable(FormatCanInclude)) return null;
        if (!OpenClipboard(_window!.Handle)) return 0; // illisible : dans le doute, on ne garde pas
        try
        {
            var data = GetClipboardData(FormatCanInclude);
            if (data == IntPtr.Zero || (ulong)GlobalSize(data) < 4) return 0;
            var p = GlobalLock(data);
            if (p == IntPtr.Zero) return 0;
            try { return Marshal.ReadInt32(p); }
            finally { GlobalUnlock(data); }
        }
        finally { CloseClipboard(); }
    }

    private static string Hash(string s) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(s)));

    // ------------------------------------------------------------ actions

    /// <summary>Remet l'élément dans le presse-papiers, puis le colle dans la fenêtre <paramref name="target"/> (Ctrl + V).</summary>
    public static void Paste(ClipItem item, IntPtr target)
    {
        if (!Put(item)) return;
        if (target == IntPtr.Zero) return;
        WindowOrder.Activate(target);
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            keybd_event(0x11, 0, 0, UIntPtr.Zero);  // Ctrl
            keybd_event(0x56, 0, 0, UIntPtr.Zero);  // V
            keybd_event(0x56, 0, 2, UIntPtr.Zero);
            keybd_event(0x11, 0, 2, UIntPtr.Zero);
        };
        t.Start();
    }

    /// <summary>Remet l'élément dans le presse-papiers (sans coller).</summary>
    public static bool Put(ClipItem item)
    {
        _selfKey = item.Key;
        _selfAt = Environment.TickCount64;
        for (int i = 0; i < 5; i++)
        {
            try
            {
                switch (item.Kind)
                {
                    case ClipKind.Text: Clipboard.SetText(item.Text ?? ""); break;
                    case ClipKind.Files:
                        var list = new System.Collections.Specialized.StringCollection();
                        list.AddRange(item.Files ?? Array.Empty<string>());
                        Clipboard.SetFileDropList(list);
                        break;
                    case ClipKind.Image when item.Png != null:
                        Clipboard.SetImage(Decode(item.Png, 0));
                        break;
                }
                return true;
            }
            catch (COMException) { Thread.Sleep(40); }
            catch (Exception ex) { App.Log(ex); return false; }
        }
        return false;
    }

    public static void Pin(ClipItem item, bool pinned)
    {
        if (!List.Pin(item, pinned)) return;
        SavePins();
        Changed?.Invoke();
    }

    public static void Remove(ClipItem item)
    {
        List.Remove(item);
        if (item.Pinned) SavePins();
        Changed?.Invoke();
        Memory.TrimSoon();
    }

    public static void ClearUnpinned()
    {
        Interlocked.Increment(ref _generation);
        List.ClearUnpinned();
        Changed?.Invoke();
        Memory.TrimSoon();
    }

    /// <summary>L'image d'un élément ; <paramref name="width"/> &gt; 0 : réduite à cette largeur (vignette légère).</summary>
    public static BitmapSource Decode(byte[] png, int width)
    {
        var b = new BitmapImage();
        b.BeginInit();
        b.CacheOption = BitmapCacheOption.OnLoad;
        if (width > 0) b.DecodePixelWidth = width;
        b.StreamSource = new MemoryStream(png);
        b.EndInit();
        b.Freeze();
        return b;
    }

    // ------------------------------------------------------------ épingles (chiffrées pour l'utilisateur)

    private sealed record PinData(string Kind, string? Text, string[]? Files, string? Png, int W, int H, DateTime At, string? Key = null);

    private static void SavePins()
    {
        try
        {
            var pins = List.Items.Where(x => x.Pinned).Select(x => new PinData(x.Kind.ToString(), x.Text, x.Files,
                x.Png != null ? Convert.ToBase64String(x.Png) : null, x.PixelWidth, x.PixelHeight, x.When, x.Key)).ToList();
            if (pins.Count == 0) { if (File.Exists(PinFile)) File.Delete(PinFile); return; }
            var data = Protect(JsonSerializer.SerializeToUtf8Bytes(pins));
            Directory.CreateDirectory(Settings.Folder);
            File.WriteAllBytes(PinFile + ".tmp", data);
            File.Move(PinFile + ".tmp", PinFile, overwrite: true);
        }
        catch (Exception ex) { App.Log(new IOException("Épingles du presse-papiers non enregistrées : " + ex.GetType().Name)); }
    }

    private static List<ClipItem> LoadPins()
    {
        var list = new List<ClipItem>();
        try
        {
            if (!File.Exists(PinFile)) return list;
            var pins = JsonSerializer.Deserialize<List<PinData>>(Unprotect(File.ReadAllBytes(PinFile))) ?? new();
            foreach (var p in pins)
            {
                if (!Enum.TryParse<ClipKind>(p.Kind, out var kind)) continue;
                byte[]? png = p.Png != null ? Convert.FromBase64String(p.Png) : null;
                string key = p.Key ?? kind switch
                {
                    ClipKind.Text => "t:" + Hash(p.Text ?? ""),
                    ClipKind.Files => "f:" + Hash(string.Join("\n", p.Files ?? Array.Empty<string>())),
                    _ => "p:" + Convert.ToHexString(SHA256.HashData(png ?? Array.Empty<byte>())),
                };
                list.Add(new ClipItem { Kind = kind, Key = key, Text = p.Text, Files = p.Files, Png = png, PixelWidth = p.W, PixelHeight = p.H, Pinned = true, When = p.At });
            }
        }
        catch (Exception ex) { App.Log(new IOException("Épingles du presse-papiers illisibles : " + ex.GetType().Name)); }
        return list;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Blob { public int Size; public IntPtr Data; }

    private static byte[] Protect(byte[] data) => Crypt(data, protect: true);
    private static byte[] Unprotect(byte[] data) => Crypt(data, protect: false);

    private static byte[] Crypt(byte[] data, bool protect)
    {
        var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            var input = new Blob { Size = data.Length, Data = handle.AddrOfPinnedObject() };
            bool ok = protect
                ? CryptProtectData(ref input, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0x1 /* UI_FORBIDDEN */, out var output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0x1, out output);
            if (!ok) throw new CryptographicException(Marshal.GetLastWin32Error());
            try
            {
                var result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                return result;
            }
            finally { LocalFree(output.Data); }
        }
        finally { handle.Free(); }
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool AddClipboardFormatListener(IntPtr h);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr h);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr h);
    [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr h);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr p);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref Blob input, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
}
