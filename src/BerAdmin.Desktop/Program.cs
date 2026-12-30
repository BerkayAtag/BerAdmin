using System;

namespace BerAdmin.Desktop;

/// <summary>The app, or a hidden second BerAdmin that works for it. See <see cref="TerminalHost"/> and <see cref="ElevatedHost"/>.</summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] arguments)
    {
        if (arguments is [TerminalHost.Argument, ..]) return TerminalHost.Run(arguments);
        if (arguments is [ElevatedHost.Argument, ..]) return ElevatedHost.Run(arguments);
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
