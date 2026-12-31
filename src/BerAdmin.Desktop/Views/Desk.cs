using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

/// <summary>
/// What BerAdmin has open for one computer. A pane opens in the main window, which listens to <see cref="Shown"/>, and stands
/// in a window of its own once the user takes it out; several of those stay side by side.
/// </summary>
/// <param name="target">The connected computer, or this one as a chosen account; null for this one as the user who sits here.</param>
internal sealed class Desk(IConnectedComputer? target) : IDisposable
{
    private static readonly List<Pane> all = [];
    private readonly List<Pane> panes = [];
    private bool gone;

    public IConnectedComputer? Target => target;
    /// <summary>What the panes work on, which can be this computer.</summary>
    public IConnectedComputer Computer { get; } = target ?? new LocalComputer();
    public IReadOnlyList<Pane> Panes => panes;
    public IEnumerable<ToolPane> Tools => panes.OfType<ToolPane>();
    public IEnumerable<CommandPane> Commands => panes.OfType<CommandPane>();

    /// <summary>A pane belongs in the main window now, in front of what is there.</summary>
    public event Action<Pane>? Shown;
    /// <summary>A pane has left the main window: it was closed or taken out.</summary>
    public event Action<Pane>? Left;
    /// <summary>What is open has changed, or whether something goes on in it.</summary>
    public event Action? Changed;

    /// <summary>Opens a tool, or brings it back.</summary>
    public ToolPane? Open(TargetTool tool) => gone ? null : Bring(Tools.FirstOrDefault(t => t.Tool.Id == tool.Id) ?? Add(new ToolPane(Computer, tool)));

    /// <summary>Runs a ready command. What changes something asks first.</summary>
    /// <param name="own">Windows' own tool for the same work on this computer.</param>
    public CommandPane? Run(ReadyCommand command, LocalTool? own = null) => Run(Target is null ? command.Plan() : command.TargetPlan(), own);

    public CommandPane? Run(CommandPlan plan, LocalTool? own = null)
    {
        if (gone) return null;
        var those = Commands.Where(c => c.Command.Id == plan.Command.Id).ToArray();
        // It is still at it: that is what the user wants to see, not a second start.
        if (those.FirstOrDefault(c => c.IsLive && c.Does(plan)) is { } same) return Bring(same);
        if (!OutputPanel.Allowed(plan, Target, Application.Current.MainWindow)) return null;
        // One that is at another computer ends here, unless it has been taken out to be watched.
        var open = Bring(those.FirstOrDefault(c => !c.IsLive || c.Own is null) ?? Add(new CommandPane(plan.Command, Computer, own)));
        open.Run(plan);
        return open;
    }

    /// <summary>PowerShell or CMD. The one in the main window comes back; those that were taken out are left alone.</summary>
    public TerminalPane? OpenTerminal(HandoffKind kind) => gone ? null
        : Bring(panes.OfType<TerminalPane>().FirstOrDefault(t => t.Shell == kind && t.Own is null) ?? Add(new TerminalPane(Computer, kind)));

    /// <summary>The target's desktop.</summary>
    public RemoteDesktopPane? OpenDesktop() => gone || Target is null or { IsHere: true } ? null
        : Bring(panes.OfType<RemoteDesktopPane>().FirstOrDefault() ?? Add(new RemoteDesktopPane(Target)));

    private T Add<T>(T pane) where T : Pane
    {
        all.Add(pane);
        panes.Add(pane);
        pane.Changed += () => Changed?.Invoke();
        pane.MoveAsked += () => { if (pane.Own is null) TakeOut(pane); else PutBack(pane); };
        pane.Closed += () =>
        {
            all.Remove(pane);
            panes.Remove(pane);
            Left?.Invoke(pane);
            Changed?.Invoke();
        };
        return pane;
    }

    private T Bring<T>(T pane) where T : Pane
    {
        if (pane.Own is { } window) Front(window);
        // Without a main window around it there is only one place.
        else if (Shown is null) TakeOut(pane);
        else Shown(pane);
        Changed?.Invoke();
        return pane;
    }

    /// <summary>Gives a pane a window of its own.</summary>
    public PaneWindow TakeOut(Pane pane)
    {
        if (pane.Own is { } there) return there;
        Left?.Invoke(pane);
        var window = new PaneWindow(pane);
        Show(window);
        Changed?.Invoke();
        return window;
    }

    /// <summary>Puts a pane back into the main window.</summary>
    public void PutBack(Pane pane)
    {
        if (gone || Shown is null || pane.Own is not { } window) return;
        window.Empty();
        window.Close();
        Shown(pane);
        if (Application.Current.MainWindow is { } main) Front(main);
        Changed?.Invoke();
    }

    private static void Front(Window window)
    {
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    /// <summary>Each new window a little lower and further right than the last one, where no other begins; also on a small screen.</summary>
    private static void Show(Window window)
    {
        const double spare = 112;
        var area = SystemParameters.WorkArea;
        var main = Application.Current.MainWindow;
        var (left, top) = main is { WindowState: WindowState.Normal, IsVisible: true } ? (main.Left, main.Top) : (area.Left + 40, area.Top + 20);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Width = Math.Min(window.Width, Math.Max(window.MinWidth, area.Width - spare));
        window.Height = Math.Min(window.Height, Math.Max(window.MinHeight, area.Height - spare));
        var taken = Application.Current.Windows.OfType<Window>().Where(w => w != window && w.IsVisible).Select(w => new Point(w.Left, w.Top)).ToArray();
        var place = Places(new(left + 70 - area.Left, top + 40 - area.Top), new(Math.Max(0, area.Width - window.Width), Math.Max(0, area.Height - window.Height)))
            .Select(p => p + (Vector)area.TopLeft).Take(200);
        var free = place.Where(p => !taken.Any(t => Math.Abs(t.X - p.X) < 8 && Math.Abs(t.Y - p.Y) < 8)).DefaultIfEmpty(area.TopLeft).First();
        (window.Left, window.Top) = (free.X, free.Y);
        window.Show();
    }

    /// <summary>One place after the other. What does not fit any more starts again at the edge, a little beside the last round.</summary>
    /// <param name="room">How far a window can move without leaving the screen.</param>
    internal static IEnumerable<Point> Places(Point first, Size room)
    {
        static double Within(double wanted, double room) => room < 1 ? 0 : (wanted % room + room) % room;
        for (var step = 0; ; step++)
        {
            var (x, y) = (first.X + 32 * step, first.Y + 32 * step);
            yield return new(Within(x + (room.Height < 1 ? 0 : 20 * Math.Floor(y / room.Height)), room.Width), Within(y, room.Height));
        }
    }

    /// <summary>
    /// The connection ends, and what works through it. Command lines and Remote Desktop hold connections of their own, in
    /// which something may still be going on; those in a window of their own stay until somebody closes them.
    /// </summary>
    public void Dispose()
    {
        gone = true;
        foreach (var pane in panes.ToArray())
            if (pane.IsSession && pane.Own is not null) pane.Release(); else pane.Close();
        Computer.Dispose();
    }

    /// <summary>Everything that is open, for all computers.</summary>
    internal static IReadOnlyList<Pane> Everything => all;
    /// <summary>Sessions that are still open, and scripts that are still running.</summary>
    public static Pane[] Live => all.Where(p => p.AsksFirst && p.IsLive).ToArray();
}
