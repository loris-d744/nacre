using Nacre.Native;

namespace Nacre;

/// <summary>Le point d'entrée. Le menu de Windows est lu dans un petit Nacre à part, sans interface ni réglages (voir <see cref="ShellMenuHost"/>).</summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == ShellMenuHost.Switch) return ShellMenuHost.Run();
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
