#if DEBUG
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nacre.Views;

namespace Nacre.Services;

/// <summary>
/// Copie de debug : <c>NACRE_TEST_FICHIERS=fichier</c> avec <c>NACRE_TEST_FICHIERS_DOSSIER=dossier d'essai</c> (qui contient un zip)
/// photographie l'explorateur seul (jamais le reste de l'écran) : tri par date, zip, extraction, zip ouvert par Windows ; puis règle
/// la luminosité au clavier (avec <c>NACRE_TEST_TOUCHES=1</c>) et la remet.
/// </summary>
internal static class FilesTest
{
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetProp(IntPtr h, string name);
    // Par la table de fonctions : .NET rendrait directement l'objet de WPF
    private delegate int Enter(IntPtr self, IntPtr data, int keys, long point, ref int effect);
    private delegate int Over(IntPtr self, int keys, long point, ref int effect);

    /// <summary>Dépose sur la fenêtre, par la porte que Windows emprunte, ce que l'Explorateur donne pour l'intérieur d'un zip.</summary>
    private static async Task Drops(string dir, string zip, Action<string> note)
    {
        async Task Try(string name, IntPtr data)
        {
            string to = Directory.CreateDirectory(Path.Combine(dir, "arrivée " + name.Replace('\\', '-'))).FullName;
            Files.Open(to, newWindow: true);
            await Task.Delay(1200);
            var w = Files.Windows[^1];
            var id = new Guid("00000122-0000-0000-C000-000000000046");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(GetProp(new System.Windows.Interop.WindowInteropHelper(w).Handle, "OleDropTargetInterface"), in id, out var self));
            T F<T>(int slot) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(self), slot * IntPtr.Size));
            var p = w.PointToScreen(new System.Windows.Point(w.ActualWidth * 0.5, w.ActualHeight * 0.7));
            long at = (uint)(int)p.X | (long)(int)p.Y << 32;
            int over = 7, drop = 7;
            F<Enter>(3)(self, data, 1, at, ref over);
            over = 7;
            F<Over>(4)(self, 1, at, ref over);
            if (over != 0) F<Enter>(6)(self, data, 0, at, ref drop);
            await Task.Delay(1800);
            note($"« {name} » : effet {over}, arrivé : {string.Join(" | ", Directory.EnumerateFileSystemEntries(to, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(to, f) + (File.Exists(f) ? "=" + File.ReadAllText(f) + (File.Exists(f + ":Zone.Identifier") ? " (marqué Internet)" : "") : "")))} ; annulable {FileOps.CanUndo}");
            Files.CloseAll();
            await Task.Delay(300);
        }
        foreach (var inside in new[] { "lisez-moi.txt", "photos", "photos\\été.txt" })
        {
            Native.ShellFiles.Item(zip + "\\" + inside).BindToHandler(IntPtr.Zero, new Guid("b8c0bd9f-ed24-455c-83e6-d5390c4fe8c4") /* BHID_DataObject */, new Guid("0000010e-0000-0000-C000-000000000046"), out var data);
            note("formats : " + string.Join(", ", new System.Windows.DataObject((System.Runtime.InteropServices.ComTypes.IDataObject)Marshal.GetObjectForIUnknown(data)).GetFormats(false)));
            await Try(inside, data);
        }
        await RealDrag(dir, zip, note);
        // Une pièce jointe de mail : un nom et un contenu, rien sur le disque
        var b = new byte[4 + 592];
        b[0] = 1;
        System.Text.Encoding.Unicode.GetBytes("pièce jointe.txt").CopyTo(b, 76);
        var mail = new System.Windows.DataObject();
        mail.SetData("FileGroupDescriptorW", new MemoryStream(b));
        mail.SetData("FileContents", new MemoryStream(System.Text.Encoding.UTF8.GetBytes("contenu du mail")));
        await Try("mail", Marshal.GetComInterfaceForObject(mail, typeof(System.Runtime.InteropServices.ComTypes.IDataObject)));
    }

    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out System.Drawing.Point p);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int x, int y, uint data, IntPtr extra);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);

    /// <summary>Le vrai geste : le zip ouvert dans l'Explorateur de Windows, un fichier glissé à la souris vers Nacre.</summary>
    private static async Task RealDrag(string dir, string zip, Action<string> note)
    {
        string to = Directory.CreateDirectory(Path.Combine(dir, "arrivée souris")).FullName;
        var root = System.Windows.Automation.AutomationElement.RootElement;
        var kind = new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ClassNameProperty, "CabinetWClass");
        HashSet<int> All() => root.FindAll(System.Windows.Automation.TreeScope.Children, kind).Cast<System.Windows.Automation.AutomationElement>().Select(e => e.Current.NativeWindowHandle).ToHashSet();
        var before = await Task.Run(All);
        using (Process.Start(new ProcessStartInfo("explorer.exe", $"\"{zip}\"") { UseShellExecute = true })) { }
        int win = 0;
        for (int i = 0; i < 30 && win == 0; i++) { await Task.Delay(200); win = (await Task.Run(All)).Except(before).FirstOrDefault(); }
        if (win == 0) { note("souris : fenêtre de Windows introuvable"); return; }
        try
        {
            SetWindowPos(win, IntPtr.Zero, 100, 150, 900, 700, 0x14);
            Files.Open(to, newWindow: true);
            await Task.Delay(1200);
            var w = Files.Windows[^1];
            SetWindowPos(new System.Windows.Interop.WindowInteropHelper(w).Handle, IntPtr.Zero, 1100, 150, 900, 700, 0x14);
            await Task.Delay(700);
            var spot = await Task.Run(() => System.Windows.Automation.AutomationElement.FromHandle(win).FindFirst(System.Windows.Automation.TreeScope.Descendants, new System.Windows.Automation.AndCondition(
                new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ControlTypeProperty, System.Windows.Automation.ControlType.ListItem),
                new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.NameProperty, "photos")))?.Current.BoundingRectangle);
            if (spot is not { } box) { note("souris : élément introuvable"); return; }
            GetCursorPos(out var home);
            int x = (int)box.X + 30, y = (int)(box.Y + box.Height / 2);
            SetCursorPos(x, y); await Task.Delay(120);
            mouse_event(2, 0, 0, 0, IntPtr.Zero);
            try
            {
                for (int i = 1; i <= 30; i++) { SetCursorPos(x + (1550 - x) * i / 30, y + (600 - y) * i / 30); mouse_event(1, 0, 0, 0, IntPtr.Zero); await Task.Delay(20); }
                await Task.Delay(300);
            }
            finally { mouse_event(4, 0, 0, 0, IntPtr.Zero); }
            await Task.Delay(2500);
            SetCursorPos(home.X, home.Y);
            note($"vraie souris, dossier « photos » : {string.Join(" | ", Directory.EnumerateFileSystemEntries(to, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(to, f) + (File.Exists(f + ":Zone.Identifier") ? " (marqué Internet)" : "")))}");
        }
        finally { PostMessage(win, 0x10, IntPtr.Zero, IntPtr.Zero); Files.CloseAll(); await Task.Delay(400); }
    }
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);

    public static async void Start()
    {
        if (Environment.GetEnvironmentVariable("NACRE_TEST_FICHIERS") is not { Length: > 0 } log || Environment.GetEnvironmentVariable("NACRE_TEST_FICHIERS_DOSSIER") is not { Length: > 0 } dir) return;
        string outDir = Path.GetDirectoryName(log)!;
        void Note(string s) => File.AppendAllText(log, s + "\n");
        await Task.Delay(4000);
        try
        {
            if (Environment.GetEnvironmentVariable("NACRE_TEST_FICHIERS_DEPOTS") == "1") { await Drops(dir, Directory.GetFiles(dir, "*.zip")[0], Note); Note("FIN"); return; }
            FilesWindow W() => Files.Windows[^1];
            string Names() => string.Join(" | ", W().TestNames());
            async Task Shot(string name)
            {
                await Task.Delay(900);
                var w = W();
                var b = new RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen()) dc.DrawRectangle(Brushes.Black, null, new System.Windows.Rect(0, 0, w.ActualWidth, w.ActualHeight));
                b.Render(dv);
                b.Render((Visual)w.Content);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(b));
                using var s = File.Create(Path.Combine(outDir, name + ".png"));
                png.Save(s);
                Note($"{name} [{w.Folder}] : {Names()}");
            }
            Files.Open(dir);
            await Shot("f1-nom");
            W().TestSort(FileSort.Date, true); await Shot("f2-date-recent");
            W().TestSort(FileSort.Date, false); await Shot("f3-date-ancien");
            string zip = Directory.GetFiles(dir, "*.zip")[0];
            W().TestOpen(zip); await Shot("f4-zip");
            var sub = W().TestNames().First();
            W().TestOpen(zip + "\\" + sub); await Shot("f5-dans-zip");
            W().ExtractAll(); await Task.Delay(1500); await Shot("f6-extrait");
            Files.CloseAll();
            await Task.Delay(800);
            // Une autre appli ouvre un zip : la fenêtre de Windows doit être reprise
            using (Process.Start(new ProcessStartInfo("explorer.exe", $"\"{zip}\"") { UseShellExecute = true })) { }
            for (int i = 0; i < 40 && Files.Windows.Count == 0; i++) await Task.Delay(150);
            if (Files.Windows.Count == 0) Note("zip ouvert par Windows : PAS REPRIS"); else await Shot("f7-repris");
            Files.CloseAll();
            await Drops(dir, zip, Note);

            int before = Brightness.Level;
            Note($"luminosité au départ : {before}, réglable={Brightness.Available}");
            void Press(byte arrow)
            {
                foreach (byte k in new byte[] { 0x11, 0x5B, arrow }) keybd_event(k, 0, arrow == k ? 1u : 0u, IntPtr.Zero);
                foreach (byte k in new byte[] { arrow, 0x5B, 0x11 }) keybd_event(k, 0, arrow == k ? 3u : 2u, IntPtr.Zero);
            }
            async Task<int> Real() { await Task.Delay(900); Brightness.ScreensChanged(); Brightness.Refresh(); await Task.Delay(1200); return Brightness.Level; } // relu sur l'écran lui-même
            Press(0x28); Note($"après Ctrl+Windows+bas : {await Real()}");
            Press(0x26); Note($"après Ctrl+Windows+haut : {await Real()}");
            if (before >= 0) { Brightness.Set(before); Note($"remise : {await Real()}"); }
        }
        catch (Exception ex) { Note("ERREUR " + ex); }
        Note("FIN");
    }
}
#endif
