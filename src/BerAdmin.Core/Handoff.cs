namespace BerAdmin.Core;

/// <summary>What opens a window of its own for a connected target.</summary>
public enum HandoffKind
{
    ShareC, ShareD, Rdp, ComputerManagement, ServiceConsole, EventViewer, LocalUsers, GroupPolicy, SystemInformation, RemoteAssistance,
    PowerShell, CommandPrompt, Registry
}

public interface IClientLauncher
{
    void Start(HandoffKind kind, InventoryEndpoint target);
}

public static class Handoff
{
    public static async Task RunAsync(InventoryEndpoint selected, HandoffKind kind, IClientLauncher launcher,
        CancellationToken cancellation, IInventoryDns? dns = null)
    {
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        await TargetResolver.VerifyAsync(selected, cancellation, dns);
        cancellation.ThrowIfCancellationRequested();
        launcher.Start(kind, selected);
    }

    /// <summary>
    /// How each Windows client is told which computer to open. Task Scheduler, Device Manager, Disk Management, the
    /// firewall console and Certificates are not here: they ignore a computer name and show this computer instead.
    /// </summary>
    public static string[] Arguments(HandoffKind kind, string name) => kind switch
    {
        HandoffKind.ShareC => [@"\\" + name + @"\C$"],
        HandoffKind.ShareD => [@"\\" + name + @"\D$"],
        HandoffKind.Rdp => ["/v:" + name],
        HandoffKind.ComputerManagement or HandoffKind.ServiceConsole or HandoffKind.LocalUsers => ["/computer=" + name],
        // Event Viewer reads the colon form only. It ignores "=" without a word and shows this computer's own logs.
        HandoffKind.EventViewer => ["/computer:" + name],
        // Without the space the first letter of the name is lost.
        HandoffKind.GroupPolicy => ["/gpcomputer:", name],
        HandoffKind.SystemInformation => ["/computer", name],
        HandoffKind.RemoteAssistance => ["/offerra", name],
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    /// <summary>Opens a command window on the target instead of a Windows client.</summary>
    public static bool IsShell(HandoffKind kind) => kind is HandoffKind.PowerShell or HandoffKind.CommandPrompt or HandoffKind.Registry;
}
