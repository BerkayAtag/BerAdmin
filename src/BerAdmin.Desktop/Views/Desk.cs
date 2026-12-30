using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

/// <summary>A window that holds something alive, so closing BerAdmin asks first.</summary>
internal interface ISession { bool IsLive { get; } }

/// <summary>The windows that BerAdmin opens for one computer, side by side and each with a place on the taskbar.</summary>
/// <param name="target">The connected computer; null for this one.</param>
internal sealed class Desk(IConnectedComputer? target) : IDisposable
{
    private readonly Dictionary<string, ToolWindow> tools = [];
    private readonly Dictionary<string, CommandWindow> commands = [];
    private int placed;
    private bool gone;

    public IConnectedComputer? Target => target;
    /// <summary>What the windows work on, which can be this computer.</summary>
    public IConnectedComputer Computer { get; } = target ?? new LocalComputer();
    public IReadOnlyCollection<ToolWindow> Tools => tools.Values;
    public IReadOnlyCollection<CommandWindow> Commands => commands.Values;

    /// <summary>Opens a tool, or brings its window to the front.</summary>
    public ToolWindow? Open(TargetTool tool)
    {
        if (gone) return null;
        if (tools.TryGetValue(tool.Id, out var open)) { Front(open); return open; }
        var window = new ToolWindow(Computer, tool);
        tools[tool.Id] = window;
        window.Closed += (_, _) => tools.Remove(tool.Id);
        Show(window);
        return window;
    }

    /// <summary>Runs a ready command in its window. What changes something asks first.</summary>
    /// <param name="own">Windows' own tool for the same work on this computer.</param>
    public CommandWindow? Run(ReadyCommand command, LocalTool? own = null)
    {
        if (gone) return null;
        var plan = Target is null ? command.Plan() : command.TargetPlan();
        if (!OutputPanel.Allowed(plan, Target, Application.Current.MainWindow)) return null;
        if (commands.TryGetValue(command.Id, out var open)) Front(open);
        else
        {
            open = commands[command.Id] = new CommandWindow(command, Computer, own);
            open.Closed += (_, _) => commands.Remove(command.Id);
            Show(open);
        }
        open.Run(plan);
        return open;
    }

    /// <summary>PowerShell or CMD on the target. Each click opens another one, as consoles do.</summary>
    public TerminalWindow? OpenTerminal(HandoffKind kind)
    {
        if (gone || Target is null) return null;
        var window = new TerminalWindow(Target, kind);
        Show(window);
        return window;
    }

    /// <summary>The target's desktop.</summary>
    public RemoteDesktopWindow? OpenDesktop()
    {
        if (gone || Target is null) return null;
        var window = new RemoteDesktopWindow(Target);
        Show(window);
        return window;
    }

    private static void Front(Window window)
    {
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    /// <summary>Each new window a little lower and further right, so that none hides another one, also on a small screen.</summary>
    private void Show(Window window)
    {
        const double step = 32, spare = 3.5 * step;
        var area = SystemParameters.WorkArea;
        var main = Application.Current.MainWindow;
        var (left, top) = main is { WindowState: WindowState.Normal, IsVisible: true } ? (main.Left, main.Top) : (area.Left + 40, area.Top + 20);
        var further = step * (placed++ % 8);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Width = Math.Min(window.Width, Math.Max(window.MinWidth, area.Width - spare));
        window.Height = Math.Min(window.Height, Math.Max(window.MinHeight, area.Height - spare));
        window.Left = area.Left + Place(left + 70 + further - area.Left, area.Width - window.Width);
        window.Top = area.Top + Place(top + 40 + further - area.Top, area.Height - window.Height);
        window.Show();
    }

    /// <summary>What does not fit any more starts again at the edge.</summary>
    internal static double Place(double wanted, double room) => room < 1 ? 0 : (wanted % room + room) % room;

    /// <summary>
    /// The connection ends, and what works through it. Command windows and Remote Desktop hold connections of their own, in
    /// which something may still be going on; they stay until somebody closes them.
    /// </summary>
    public void Dispose()
    {
        gone = true;
        foreach (var window in tools.Values.Cast<Window>().Concat(commands.Values).ToArray()) window.Close();
        Computer.Dispose();
    }

    /// <summary>Windows in which a session is still open.</summary>
    public static Window[] Live => Application.Current.Windows.OfType<Window>().Where(w => w is ISession { IsLive: true }).ToArray();
}
