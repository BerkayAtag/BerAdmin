namespace BerAdmin.Core;

public enum HandoffKind { ShareC, ShareD, Rdp, ComputerManagement, ServiceConsole, EventViewer, RemoteAssistance }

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
        var argument = kind switch
        {
            HandoffKind.ShareC => @"\\" + current.Fqdn + @"\C$",
            HandoffKind.ShareD => @"\\" + current.Fqdn + @"\D$",
            HandoffKind.Rdp => "/v:" + current.Fqdn,
            HandoffKind.ComputerManagement or HandoffKind.ServiceConsole or HandoffKind.EventViewer => "/computer=" + current.Fqdn,
            HandoffKind.RemoteAssistance => current.Fqdn,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        cancellation.ThrowIfCancellationRequested();
        launcher.Start(kind, argument);
        return true;
    }
}
