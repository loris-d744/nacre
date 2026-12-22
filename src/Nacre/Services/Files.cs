using System.Diagnostics;
using System.Windows.Interop;
using Nacre.Views;

namespace Nacre.Services;

/// <summary>
/// La porte d'entrée de l'explorateur de fichiers. Tout Nacre ouvre ses dossiers par <see cref="Open"/> et
/// <see cref="Reveal"/> : interrupteur coupé (Paramètres › Outils), c'est l'Explorateur de Windows qui s'ouvre.
/// L'association des dossiers dans Windows n'est jamais modifiée.
/// </summary>
public static class Files
{
    private static readonly List<FilesWindow> _windows = new(); // la dernière utilisée à la fin

    public static bool On => Theme.Current.FileExplorer;
    public static FilesSettings Options => App.Current.Settings.Files;
    /// <summary>Est-ce l'Explorateur de Windows ? (identifiant d'appli ou programme)</summary>
    public static bool IsExplorer(string? app) => app != null && (app.Equals("Microsoft.Windows.Explorer", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(app).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase));
    internal static IReadOnlyList<FilesWindow> Windows => _windows;

    /// <summary>
    /// Montre un dossier (« » : l'accueil). Une fenêtre déjà ouverte sur ce bureau le prend dans un nouvel onglet, sauf
    /// <paramref name="newWindow"/>. <paramref name="select"/> : les fichiers à montrer sélectionnés.
    /// </summary>
    public static void Open(string? path = "", IReadOnlyList<string>? select = null, bool newWindow = false)
    {
        path = string.IsNullOrWhiteSpace(path) ? "" : FileRules.Clean(Environment.ExpandEnvironmentVariables(path));
        if (!On) { OpenInWindows(path, select?.FirstOrDefault()); return; }
        var w = newWindow ? null : _windows.LastOrDefault(x => x.IsHere);
        if (w == null) w = new FilesWindow(path, select);
        else w.OpenTab(path, select);
        w.BringUp();
    }

    /// <summary>Ouvre le dossier d'un fichier, le fichier sélectionné.</summary>
    public static void Reveal(string file) => Open(FileRules.Parent(file), new[] { file });

    /// <summary>Choisit des fichiers dans le dossier déjà ouvert (l'autre appli les a désignés après coup).</summary>
    internal static void Select(string folder, IReadOnlyList<string> files) => _windows.LastOrDefault(w => FileRules.Same(w.Folder, folder))?.Pick(files);

    /// <summary>L'Explorateur de Windows, quoi qu'il arrive.</summary>
    public static void OpenInWindows(string path, string? select = null)
    {
        ExplorerTakeover.LetNext();
        string args = select != null ? $"/select,\"{select}\"" : path.Length > 0 ? $"\"{path}\"" : "";
        try { Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true }); }
        catch (Exception ex) { App.Log(new InvalidOperationException("Explorateur de Windows : " + ex.GetType().Name)); }
    }

    // ------------------------------------------------------------ fenêtres ouvertes

    internal static void Opened(FilesWindow w)
    {
        _windows.Add(w);
        WindowTracker.SetOwn(new WindowInteropHelper(w).Handle, true);
    }

    internal static void Used(FilesWindow w) { if (_windows.Remove(w)) _windows.Add(w); }

    internal static void Closed(FilesWindow w, IntPtr handle)
    {
        _windows.Remove(w);
        WindowTracker.SetOwn(handle, false);
        if (_windows.Count > 0) return;
        FileThumbs.Clear();
        Memory.TrimSoon();
    }

    /// <summary>Interrupteur coupé ou Nacre qui se ferme.</summary>
    internal static void CloseAll() { foreach (var w in _windows.ToList()) w.Close(); }
}
