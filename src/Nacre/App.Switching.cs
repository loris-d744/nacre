using System.Windows.Media;
using Nacre.Services;
using Nacre.Views;

namespace Nacre;

/// <summary>Passer d'une fenêtre à l'autre : le clavier, le sélecteur Alt+Tab et la vue d'ensemble.</summary>
public partial class App
{
    private readonly KeyHook _keys = new();
    private SwitcherWindow? _switcher;

    private void StartSwitching()
    {
        FullScreen.Foreground += h =>
        {
            WindowOrder.Touch(h);
            _switcher?.ForegroundChanged(h);
        };
        WindowOrder.Touch(Native.NativeMethods.GetForegroundWindow());
        _keys.Command += OnKeyCommand;
        Desks.Start();
        WindowSnap.Start();
        WindowFrames.Start();
        // Animations des fenêtres : l'icône vers laquelle une fenêtre se réduit, Alt + F4 (photo avant la fermeture)
        WindowAnimations.IconOf = h => _bar?.IconRectOf(h);
        if (_bar != null) WindowAnimations.Bar = new System.Windows.Interop.WindowInteropHelper(_bar).Handle; // elles passent dessous
        KeyHook.CloseKey = () => WindowAnimations.Closing(Native.NativeMethods.GetForegroundWindow());
        Theme.Changed += WindowAnimations.Refresh;
        FullScreen.Changed += WindowAnimations.Refresh;
        Theme.Changed += ApplySwitching;
        ApplySwitching();
        _keys.Start();
    }

    /// <summary>Les interrupteurs des Paramètres : coupés, Windows reprend Alt+Tab, Windows+Tab et ses bureaux tout de suite.</summary>
    private void ApplySwitching()
    {
        var t = Theme.Current;
        _keys.Configure(t.AltTab, t.Overview, Desks.Enabled, t.SnapKeys);
        if (!t.AltTab) _switcher?.Stop();
        if (!t.Overview) OverviewWindow.Dismiss();
    }

    private void OnKeyCommand(KeyCommand command)
    {
        if (command is >= KeyCommand.DeskLeft and <= KeyCommand.DeskClose) Desks.Trace("Clavier : " + command);
        if (_quitting) return;
        switch (command)
        {
            case >= KeyCommand.SnapLeft and <= KeyCommand.SnapDown: WindowSnap.Key(command); return;
            case KeyCommand.WinAlone: ToggleSearch(); return;
            case KeyCommand.Overview: ToggleOverview(); return;
            case KeyCommand.DeskLeft: Desks.Go(-1); return;
            case KeyCommand.DeskRight: Desks.Go(+1); return;
            case KeyCommand.DeskNew: Desks.New(go: true); return;
            case KeyCommand.DeskClose: Desks.Close(Desks.CurrentIndex); return;
            case >= KeyCommand.VolumeUp and <= KeyCommand.Clipboard: OnToolKey(command); return;
            case KeyCommand.Files: OverviewWindow.Dismiss(); Files.Open(newWindow: true); return;
            case KeyCommand.Begin or KeyCommand.BeginBack: OverviewWindow.Dismiss(); break;
        }
        (_switcher ??= new SwitcherWindow(_keys.StopChoosing)).Run(command);
    }

    /// <summary>Ouvre ou referme la vue d'ensemble (Windows+Tab, bouton du dock ou de la barre).</summary>
    public void ToggleOverview()
    {
        if (!Theme.Current.Overview) return;
        if (_desktop?.IsExpanded == true) _desktop.Collapse();
        OverviewWindow.Toggle();
    }

    /// <summary>Le nom et l'icône de l'appli d'une fenêtre, comme dans le dock.</summary>
    internal (string name, ImageSource? icon) FaceOf(IntPtr hwnd, string title) =>
        _bar?.FaceOf(hwnd) ?? (title, WindowTracker.GetIcon(hwnd));
}
