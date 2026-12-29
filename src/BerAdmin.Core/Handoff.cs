namespace BerAdmin.Core;

/// <summary>What opens a window of its own for a connected target.</summary>
public enum HandoffKind
{
    Rdp, ComputerManagement, ServiceConsole, EventViewer, LocalUsers, GroupPolicy, SystemInformation, RemoteAssistance,
    PowerShell, CommandPrompt, Registry
}

public interface IClientLauncher
{
    /// <param name="later">Hears what happens to a command window after it was opened.</param>
    Task StartAsync(HandoffKind kind, InventoryEndpoint target, Action<string> later, CancellationToken cancellation);
}

public static class Handoff
{
    public static async Task RunAsync(InventoryEndpoint selected, HandoffKind kind, IClientLauncher launcher,
        CancellationToken cancellation, IInventoryDns? dns = null, Action<string>? later = null)
    {
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        await TargetResolver.VerifyAsync(selected, cancellation, dns);
        cancellation.ThrowIfCancellationRequested();
        await launcher.StartAsync(kind, selected, later ?? (_ => { }), cancellation);
    }

    /// <summary>
    /// How each Windows client is told which computer to open. Task Scheduler, Device Manager, Disk Management, the
    /// firewall console and Certificates are not here: they ignore a computer name and show this computer instead.
    /// Registry Editor takes no name either, but its own menu connects it to another computer.
    /// </summary>
    public static string[] Arguments(HandoffKind kind, string name) => kind switch
    {
        HandoffKind.Rdp => ["/v:" + name],
        HandoffKind.ComputerManagement or HandoffKind.ServiceConsole or HandoffKind.LocalUsers => ["/computer=" + name],
        // Event Viewer reads the colon form only. It ignores "=" without a word and shows this computer's own logs.
        HandoffKind.EventViewer => ["/computer:" + name],
        // Without the space the first letter of the name is lost.
        HandoffKind.GroupPolicy => ["/gpcomputer:", name],
        HandoffKind.SystemInformation => ["/computer", name],
        HandoffKind.RemoteAssistance => ["/offerra", name],
        // Without /m a window that is already open would come to the front instead, signed in as somebody else.
        HandoffKind.Registry => ["/m"],
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    /// <summary>Opens a command window on the target instead of a Windows client.</summary>
    public static bool IsShell(HandoffKind kind) => kind is HandoffKind.PowerShell or HandoffKind.CommandPrompt;
}
