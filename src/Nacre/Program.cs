using System.Runtime.CompilerServices;
using Nacre.Native;
using Nacre.Services;

namespace Nacre;

/// <summary>
/// Le point d'entrée. Deux petits Nacre à part, sans interface : le menu de Windows (voir <see cref="ShellMenuHost"/>) et le
/// gardien (voir <see cref="Guardian"/>). WPF n'est pas chargé pour eux : ils restent légers.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == ShellMenuHost.Switch) return MenuHost();
        if (args.Length > 1 && args[0] == Guardian.Switch) return Guard(args[1]);
        return Interface();
    }

    // Chacun dans sa méthode : .NET ne charge les bibliothèques d'une méthode qu'au moment de l'appeler
    [MethodImpl(MethodImplOptions.NoInlining)] private static int MenuHost() => ShellMenuHost.Run();
    [MethodImpl(MethodImplOptions.NoInlining)] private static int Guard(string pid) => Guardian.Run(pid);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Interface()
    {
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
