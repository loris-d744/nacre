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

    public static async void Start()
    {
        if (Environment.GetEnvironmentVariable("NACRE_TEST_FICHIERS") is not { Length: > 0 } log || Environment.GetEnvironmentVariable("NACRE_TEST_FICHIERS_DOSSIER") is not { Length: > 0 } dir) return;
        string outDir = Path.GetDirectoryName(log)!;
        void Note(string s) => File.AppendAllText(log, s + "\n");
        await Task.Delay(6000);
        try
        {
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
