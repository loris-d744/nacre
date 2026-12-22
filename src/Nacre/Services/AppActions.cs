using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Nacre.Models;

namespace Nacre.Services;

/// <summary>
/// Menu du clic droit sur une appli ou un jeu (recherche de la touche Windows) : ouvrir, en administrateur,
/// emplacement du fichier, dock, désinstaller…
/// </summary>
public static class AppActions
{
    private static Library Lib => App.Current.Library;

    /// <summary>Le menu d'une appli ou d'un jeu. done : ce qu'il faut faire après une action (ranger la recherche).</summary>
    public static ContextMenu Menu(object item, Action done)
    {
        var menu = new ContextMenu();
        MenuItem Add(string header, Action act, bool enabled = true)
        {
            var mi = new MenuItem { Header = header, IsEnabled = enabled };
            mi.Click += (_, _) => { try { act(); } catch (Exception ex) { App.Log(ex); } };
            menu.Items.Add(mi);
            return mi;
        }

        if (item is AppItem a)
        {
            string? file = FilePath(a);
            bool packaged = IsPackaged(a);
            Add(T("Ouvrir"), () => { done(); Lib.Launch(a); });
            if (file != null && file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                Add(T("Exécuter en tant qu'administrateur"), () => { done(); RunAsAdmin(file); });
            Add(T("Ouvrir l'emplacement du fichier"), () => { done(); ShowInFolder(file!); }, file != null);
            menu.Items.Add(new Separator());
            Add(Lib.InDock(a) ? T("Retirer du dock") : T("Ajouter au dock"), () => Lib.SetInDock(a, !Lib.InDock(a)));
            Add(a.IsHome ? T("Retirer de Mes applis") : T("Ajouter à Mes applis"), () => Lib.SetHome(a, !a.IsHome));
            Add(T("Copier le chemin"), () => Clipboard.SetText(file ?? a.AppPath));
            menu.Items.Add(new Separator());
            Add(T("Désinstaller…"), () => { done(); Uninstall(a, file, packaged); });
        }
        else if (item is GameItem g)
        {
            Add(g.Installed ? T("Jouer") : T("Installer"), () => { done(); Lib.Launch(g); });
            Add(T("Ouvrir le dossier du jeu"), () => { done(); Library.OpenFolder(g.InstallDir); }, g.InstallDir != null && Directory.Exists(g.InstallDir));
        }
        return menu;
    }

    /// <summary>Appli du Microsoft Store (identifiant « Paquet!Appli », sans chemin).</summary>
    private static bool IsPackaged(AppItem a) => a.AppPath.Contains('!') && !a.AppPath.Contains('\\');

    /// <summary>
    /// Le fichier de l'appli sur le disque, quand il y en a un. Windows écrit parfois le début du chemin
    /// sous forme de numéro de dossier ({6D809377-…}\Google\Chrome\…) : on le remplace par le vrai dossier.
    /// </summary>
    public static string? FilePath(AppItem a)
    {
        string p = a.AppPath;
        if (p.Length > 38 && p[0] == '{' && p[37] == '}' && Guid.TryParse(p[..38], out var id)
            && SHGetKnownFolderPath(id, 0, IntPtr.Zero, out var dirPtr) == 0)
        {
            string dir = Marshal.PtrToStringUni(dirPtr) ?? "";
            Marshal.FreeCoTaskMem(dirPtr);
            p = Path.Combine(dir, p[39..]);
        }
        return File.Exists(p) ? p : null;
    }

    private static void ShowInFolder(string file) => Files.Reveal(file);

    private static void RunAsAdmin(string file)
    {
        try { Process.Start(new ProcessStartInfo(file) { UseShellExecute = true, Verb = "runas", WorkingDirectory = Path.GetDirectoryName(file) }); }
        catch (System.ComponentModel.Win32Exception) { } // « Non » dans la fenêtre de Windows
    }

    /// <summary>
    /// Désinstalle après confirmation : le programme de désinstallation de l'appli quand on le trouve,
    /// le Microsoft Store pour ses applis, sinon la page Applications installées de Windows.
    /// </summary>
    private static void Uninstall(AppItem a, string? file, bool packaged)
    {
        if (MessageBox.Show(T("Désinstaller « {0} » de ce PC ?", a.Name), "Nacre", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        if (packaged)
        {
            string family = a.AppPath.Split('!')[0];
            _ = RemovePackageAsync(family, a.Name);
            return;
        }
        if (FindUninstaller(a.Name, file) is string cmd)
        {
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{cmd}\"") { UseShellExecute = false, CreateNoWindow = true });
            return;
        }
        Process.Start(new ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute = true });
    }

    private static async Task RemovePackageAsync(string family, string name)
    {
        try
        {
            var pm = new Windows.Management.Deployment.PackageManager();
            var pkg = pm.FindPackagesForUser("", family).FirstOrDefault();
            if (pkg == null) { Process.Start(new ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute = true }); return; }
            await pm.RemovePackageAsync(pkg.Id.FullName);
            Notifications.Post(T("Appli désinstallée"), T("« {0} » a été retirée de ce PC.", name), "");
            _ = Lib.LoadAsync();
        }
        catch (Exception ex)
        {
            App.Log(ex);
            // Appli de Windows qu'on ne peut pas retirer ainsi : la page de Windows s'en charge
            Process.Start(new ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute = true });
        }
    }

    /// <summary>Cherche la ligne de l'appli dans la liste des programmes installés (par son nom ou son dossier).</summary>
    private static string? FindUninstaller(string name, string? file)
    {
        string? dir = file != null ? Path.GetDirectoryName(file) : null;
        string? best = null;
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                using var root = RegistryKey.OpenBaseKey(hive == Registry.CurrentUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, view)
                    .OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
                if (root == null) continue;
                foreach (var sub in root.GetSubKeyNames())
                {
                    using var k = root.OpenSubKey(sub);
                    if (k?.GetValue("UninstallString") is not string cmd || string.IsNullOrWhiteSpace(cmd)) continue;
                    string display = k.GetValue("DisplayName") as string ?? "";
                    string loc = (k.GetValue("InstallLocation") as string ?? "").Trim('"').TrimEnd('\\');
                    if (dir != null && loc.Length > 3 && dir.StartsWith(loc, StringComparison.OrdinalIgnoreCase)) return cmd;
                    if (display.Equals(name, StringComparison.OrdinalIgnoreCase)) return cmd;
                    if (best == null && display.Length > 2 && name.StartsWith(display, StringComparison.OrdinalIgnoreCase)) best = cmd;
                }
            }
        return best;
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
}
