using Nacre.Services;

namespace Nacre;

/// <summary>L'explorateur de fichiers (tâche 7) : Windows + E, l'interrupteur, et la fermeture sans couper une copie.</summary>
public partial class App
{
    private void StartFiles()
    {
        Theme.Changed += ApplyFiles;
        ApplyFiles();
        Zips.CleanSoon();
    }

    /// <summary>Coupé dans les Paramètres : Windows + E et les dossiers reviennent tout de suite à l'Explorateur de Windows.</summary>
    private void ApplyFiles()
    {
        _keys.ConfigureFiles(Files.On);
        if (!Files.On) Files.CloseAll();
    }

    private bool _quitWhenDone;
    private EventWaitHandle? _copying;

    /// <summary>
    /// Une copie ou un déplacement est en cours : Nacre se ferme quand c'est fini (vrai). Sa fenêtre d'avancement a un bouton
    /// pour l'arrêter.
    /// </summary>
    private bool WaitForFiles()
    {
        if (!FileOps.Busy) return false;
        if (_quitWhenDone) return true;
        _quitWhenDone = true;
        _copying = new EventWaitHandle(false, EventResetMode.ManualReset, "Nacre.Copie"); // l'installateur attend tant qu'il existe
        Notifications.Post(T("Nacre attend la fin de la copie"), T("Il se fermera tout seul ensuite."), "");
        FileOps.Changed += () => { if (!FileOps.Busy) Dispatcher.BeginInvoke(Quit); };
        return true;
    }
}
