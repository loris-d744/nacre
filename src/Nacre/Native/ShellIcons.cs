using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nacre.Native;

/// <summary>Récupère les icônes Windows (applis du menu Démarrer, exécutables, fenêtres).</summary>
internal static class ShellIcons
{
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, int flags, out IntPtr phbm);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int cx, cy; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(
        string pszPath, IntPtr pbc, [In] ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType, bmWidth, bmHeight, bmWidthBytes;
        public ushort bmPlanes, bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth, biHeight;
        public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage;
        public int biXPelsPerMeter, biYPelsPerMeter;
        public uint biClrUsed, biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DIBSECTION
    {
        public BITMAP dsBm;
        public BITMAPINFOHEADER dsBmih;
        public uint dsBitfields0, dsBitfields1, dsBitfields2;
        public IntPtr dshSection;
        public uint dsOffset;
    }

    [DllImport("gdi32.dll")]
    private static extern int GetObject(IntPtr h, int c, out DIBSECTION pv);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr ho);

    private const int SIIGBF_BIGGERSIZEOK = 0x1;
    private const int SIIGBF_ICONONLY = 0x4;

    /// <summary>
    /// Taille gardée en mémoire. Windows fournit les icônes en 256 px ; on les réduit nous-mêmes
    /// (moyenne de zone, sans flou) à 128 px : de quoi rester net au survol du dock, même sur un écran à 175 %.
    /// </summary>
    public const int KeepSize = 128;

    /// <summary>Icône d'un élément du dossier « Toutes les applis » (shell:AppsFolder).</summary>
    public static ImageSource? FromAppsFolder(string appPath)
        => FromParsingName(@"shell:AppsFolder\" + appPath);

    /// <summary>La plus grande icône (256 px), réduite proprement à <see cref="KeepSize"/>.</summary>
    public static ImageSource? FromParsingName(string parsingName)
        => WithImage(parsingName, 256, hbm => ShrinkBits(hbm, KeepSize) ?? Shrink(HBitmapToSource(hbm) as BitmapSource, KeepSize));

    public static ImageSource? FromParsingName(string parsingName, int size) => WithImage(parsingName, size, HBitmapToSource);

    // ------------------------------------------------------------ explorateur de fichiers

    private const int SIIGBF_THUMBNAILONLY = 0x8, SIIGBF_INCACHEONLY = 0x10;

    /// <summary>La miniature d'un fichier (image, vidéo, PDF…), ou null s'il n'en a pas. <paramref name="cacheOnly"/> : ne pas ouvrir le fichier.</summary>
    public static ImageSource? Thumbnail(string path, int size, bool cacheOnly = false) =>
        WithImage(path, size, h => Opaque(Upright(h)), SIIGBF_THUMBNAILONLY | (cacheOnly ? SIIGBF_INCACHEONLY : 0));

    /// <summary>L'icône d'un fichier ou d'un dossier à la taille voulue.</summary>
    public static ImageSource? Icon(string path, int size) => WithImage(path, size, HBitmapToSource, SIIGBF_ICONONLY);

    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER bi, uint usage);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);

    /// <summary>
    /// Les miniatures sont rangées tantôt de haut en bas, tantôt de bas en haut, et Windows annonce la même chose dans les deux
    /// cas : on lui demande de les recopier lui-même dans le bon sens (la transparence est gardée).
    /// </summary>
    private static BitmapSource? Upright(IntPtr hbm)
    {
        if (GetObject(hbm, Marshal.SizeOf<DIBSECTION>(), out var ds) == 0) return null;
        int w = ds.dsBm.bmWidth, h = ds.dsBm.bmHeight;
        if (w <= 0 || h <= 0) return null;
        var bi = new BITMAPINFOHEADER { biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        var px = new byte[w * h * 4];
        var dc = GetDC(IntPtr.Zero);
        try { if (GetDIBits(dc, hbm, 0, (uint)h, px, ref bi, 0) == 0) return null; }
        finally { ReleaseDC(IntPtr.Zero, dc); }
        var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, w * 4);
        b.Freeze();
        return b;
    }

    /// <summary>Certaines miniatures n'ont pas de transparence mais la déclarent nulle partout : elles seraient invisibles.</summary>
    private static ImageSource? Opaque(BitmapSource? src)
    {
        if (src == null || src.Format != PixelFormats.Pbgra32) return src;
        int stride = src.PixelWidth * 4;
        var px = new byte[stride * src.PixelHeight];
        src.CopyPixels(px, stride, 0);
        for (int i = 3; i < px.Length; i += 4) if (px[i] != 0) return src;
        var b = BitmapSource.Create(src.PixelWidth, src.PixelHeight, 96, 96, PixelFormats.Bgr32, null, px, stride);
        b.Freeze();
        return b;
    }

    private static ImageSource? WithImage(string parsingName, int size, Func<IntPtr, ImageSource?> convert, int flags = SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK)
    {
        try
        {
            Guid iid = typeof(IShellItemImageFactory).GUID;
            SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iid, out var factory);
            try
            {
                int hr = factory.GetImage(new SIZE { cx = size, cy = size }, flags, out IntPtr hbm);
                if (hr != 0 || hbm == IntPtr.Zero) return null;
                try { return convert(hbm); }
                finally { DeleteObject(hbm); }
            }
            finally { Marshal.ReleaseComObject(factory); }
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Une grande icône carrée 32 bits réduite directement à <paramref name="size"/> px, sans copie intermédiaire
    /// en pleine taille (un seul espace de travail réutilisé) : beaucoup moins de mémoire au chargement des applis.
    /// Null si l'image n'est pas de ce type (on passe alors par le chemin habituel).
    /// </summary>
    private static ImageSource? ShrinkBits(IntPtr hbm, int size)
    {
        if (GetObject(hbm, Marshal.SizeOf<DIBSECTION>(), out var ds) == 0) return null;
        var bm = ds.dsBm;
        if (bm.bmBits == IntPtr.Zero || bm.bmBitsPixel != 32 || bm.bmWidth != bm.bmHeight || bm.bmWidthBytes != bm.bmWidth * 4) return null;
        int w = bm.bmWidth, stride = bm.bmWidthBytes;
        if (w <= size) return null;
        var buf = System.Buffers.ArrayPool<byte>.Shared.Rent(stride * w);
        try
        {
            // Image stockée de bas en haut : on la remet à l'endroit en copiant
            bool flip = ds.dsBmih.biHeight > 0;
            for (int y = 0; y < w; y++)
                Marshal.Copy(bm.bmBits + y * stride, buf, (flip ? w - 1 - y : y) * stride, stride);
            var small = Services.IconScale.Resize(buf, w, size);
            var bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, small, size * 4);
            bmp.Freeze();
            return bmp;
        }
        finally { System.Buffers.ArrayPool<byte>.Shared.Return(buf); }
    }

    /// <summary>Convertit un HBITMAP 32 bits en gardant la transparence.</summary>
    private static ImageSource? HBitmapToSource(IntPtr hbm)
    {
        if (GetObject(hbm, Marshal.SizeOf<DIBSECTION>(), out var ds) == 0) return null;
        var bm = ds.dsBm;
        if (bm.bmBits == IntPtr.Zero || bm.bmBitsPixel != 32)
        {
            var src = Imaging.CreateBitmapSourceFromHBitmap(hbm, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }

        int stride = bm.bmWidthBytes;
        int height = bm.bmHeight;
        var pixels = new byte[stride * height];
        Marshal.Copy(bm.bmBits, pixels, 0, pixels.Length);

        // biHeight > 0 : image stockée de bas en haut → on la retourne.
        if (ds.dsBmih.biHeight > 0)
        {
            var flipped = new byte[pixels.Length];
            for (int y = 0; y < height; y++)
                Buffer.BlockCopy(pixels, y * stride, flipped, (height - 1 - y) * stride, stride);
            pixels = flipped;
        }

        var bmp = BitmapSource.Create(bm.bmWidth, height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>L'icône d'un type de fichier, sans fichier.</summary>
    public static ImageSource? TypeIcon(string ext)
    {
        var info = new NativeMethods.SHFILEINFO();
        IntPtr res = NativeMethods.SHGetFileInfo("x" + ext, 0x80, ref info, (uint)Marshal.SizeOf(info), NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_LARGEICON | 0x10 /* le fichier n'existe pas */);
        if (res == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;
        try { return FromHIcon(info.hIcon); }
        finally { NativeMethods.DestroyIcon(info.hIcon); }
    }

    /// <summary>Icône associée à un fichier (exe).</summary>
    public static ImageSource? FromFile(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        var img = FromParsingName(path);
        if (img != null) return img;
        var info = new NativeMethods.SHFILEINFO();
        IntPtr res = NativeMethods.SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf(info), NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_LARGEICON);
        if (res == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;
        try { return FromHIcon(info.hIcon); }
        finally { NativeMethods.DestroyIcon(info.hIcon); }
    }

    /// <summary>Réduit une icône carrée à <paramref name="size"/> px par moyenne de zone (net, sans crénelage).</summary>
    public static ImageSource? Shrink(BitmapSource? src, int size)
    {
        if (src == null || src.PixelWidth <= size || src.PixelWidth != src.PixelHeight) return src;
        var (px, w, _) = Services.IconScale.Pixels(src);
        var small = Services.IconScale.Resize(px, w, size);
        var bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, small, size * 4);
        bmp.Freeze();
        return bmp;
    }

    public static ImageSource? FromHIcon(IntPtr hIcon)
    {
        try
        {
            var src = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch { return null; }
    }
}
