using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace Nacre.Services;

/// <summary>Photo de l'écran, place des fenêtres et enregistrement des captures (outil de capture, tâche 6).</summary>
public static class ScreenGrab
{
    /// <summary>L'écran principal en pixels.</summary>
    public static PixRect Screen => new(0, 0, GetSystemMetrics(0), GetSystemMetrics(1));

    /// <summary>Photographie l'écran principal tel qu'on le voit (le verre flouté par Windows compris). Image figée.</summary>
    public static BitmapSource? Shot()
    {
        var s = Screen;
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), bmp = CreateCompatibleBitmap(screen, s.W, s.H);
        try
        {
            var old = SelectObject(mem, bmp);
            bool ok = BitBlt(mem, 0, 0, s.W, s.H, screen, s.X, s.Y, 0x00CC0020 | 0x40000000 /* SRCCOPY | CAPTUREBLT */);
            SelectObject(mem, old);
            if (!ok) return null;
            var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        finally { DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen); }
    }

    /// <summary>Les fenêtres visibles, de la plus haute à la plus basse, à leur place visible (sans bords invisibles). Sans celles de Nacre.</summary>
    public static List<PixRect> Windows()
    {
        var list = new List<PixRect>();
        uint own = (uint)Environment.ProcessId;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || IsIconic(h)) return true;
            if (DwmGetWindowAttribute(h, 14 /* DWMWA_CLOAKED */, out int cloaked, 4) == 0 && cloaked != 0) return true;
            GetWindowThreadProcessId(h, out uint pid);
            if (pid == own && !WindowTracker.IsOwn(h)) return true;
            if (!GetWindowRect(h, out RECT r)) return true;
            if (Screens.VisibleRect(h, out var v)) r = new RECT { Left = v.Left, Top = v.Top, Right = v.Right, Bottom = v.Bottom };
            if (r.Right - r.Left < 40 || r.Bottom - r.Top < 40) return true;
            list.Add(new PixRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>Le dossier des captures de Windows (Images › Captures d'écran), créé s'il le faut.</summary>
    public static string Folder()
    {
        string? dir = null;
        var id = new Guid("b7bede81-df94-4682-a7d8-57a52620b86f"); // FOLDERID_Screenshots
        if (SHGetKnownFolderPath(ref id, 0x00008000 /* KF_FLAG_CREATE */, IntPtr.Zero, out var p) == 0)
        {
            dir = Marshal.PtrToStringUni(p);
            Marshal.FreeCoTaskMem(p);
        }
        dir ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>L'image en PNG. Appelable depuis n'importe quel fil (image figée).</summary>
    public static byte[] Png(BitmapSource image)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(image));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>Enregistre un PNG (en deux temps : jamais de fichier à moitié écrit).</summary>
    public static void Save(byte[] png, string path)
    {
        string tmp = path + ".tmp";
        File.WriteAllBytes(tmp, png);
        File.Move(tmp, path, overwrite: true);
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    private delegate bool EnumProc(IntPtr h, IntPtr p);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc f, IntPtr p);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT v, int size);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("shell32.dll")] private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
}
