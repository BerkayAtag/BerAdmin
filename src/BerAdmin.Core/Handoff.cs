namespace BerAdmin.Core;

public enum HandoffKind { ShareC, ShareD, Rdp, ComputerManagement, ServiceConsole, EventViewer, RemoteAssistance, PowerShell, CommandPrompt }

public interface IClientLauncher
{
    void Start(HandoffKind kind, string argument);
}

public static class Handoff
{
    public static async Task<bool> RunAsync(string input, bool authorized, HandoffKind kind,
        Func<InventoryEndpoint, bool> confirm, IClientLauncher launcher, CancellationToken cancellation,
        IInventoryDns? dns = null)
    {
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        Task<InventoryEndpoint> Resolve() => InventoryReader.ReadAuthorizedAsync(input, authorized,
            (endpoint, _) => Task.FromResult(endpoint), cancellation, TimeSpan.FromSeconds(10), dns, forConsole: true);

        var selected = await Resolve();
        cancellation.ThrowIfCancellationRequested();
        if (!confirm(selected)) return false;
        cancellation.ThrowIfCancellationRequested();
        var current = await Resolve();
        if (current != selected) throw new InventoryNameException("TargetChanged");
        cancellation.ThrowIfCancellationRequested();
        launcher.Start(kind, Argument(kind, current.Fqdn));
        return true;
    }

    /// <summary>How each Windows client is told which computer to open.</summary>
    public static string Argument(HandoffKind kind, string name) => kind switch
    {
        HandoffKind.ShareC => @"\\" + name + @"\C$",
        HandoffKind.ShareD => @"\\" + name + @"\D$",
        HandoffKind.Rdp => "/v:" + name,
        HandoffKind.ComputerManagement or HandoffKind.ServiceConsole => "/computer=" + name,
        // Event Viewer reads the colon form only. It ignores "=" without a word and shows this computer's own logs.
        HandoffKind.EventViewer => "/computer:" + name,
        HandoffKind.RemoteAssistance or HandoffKind.PowerShell or HandoffKind.CommandPrompt => name,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
