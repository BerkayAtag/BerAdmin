using System;

namespace BerAdmin.Desktop;

/// <summary>The app, or a hidden second BerAdmin that works for it. See <see cref="TerminalHost"/>, <see cref="ElevatedHost"/> and <see cref="AccountHost"/>.</summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] arguments)
    {
        if (arguments is [TerminalHost.Argument, ..]) return TerminalHost.Run(arguments);
        if (arguments is [ElevatedHost.Argument, ..]) return ElevatedHost.Run(arguments);
        if (arguments is [AccountHost.Door, ..]) return AccountHost.RunDoor(arguments);
        if (arguments is [AccountHost.Argument, ..]) return AccountHost.Run(arguments);
        var app = new App();
        app.InitializeComponent();
        var code = app.Run();
        Unfinished.Wait();
        return code;
    }
}
