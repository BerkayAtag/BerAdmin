namespace BerAdmin.Core;

/// <summary>Turns what the user typed into one computer: a name and the single private address behind it.</summary>
public static class TargetResolver
{
    /// <exception cref="ArgumentException">Not a computer name or private address.</exception>
    /// <exception cref="InventoryNameException">The name does not lead to exactly one private address.</exception>
    public static Task<InventoryEndpoint> ResolveAsync(string input, CancellationToken cancellation,
        IInventoryDns? dns = null, TimeSpan? timeout = null)
    {
        if (LabAccess.Select(input) is not {} target) throw new ArgumentException("A computer name or private address is required.");
        return Within(timeout, cancellation, token => InventoryIdentity.ResolveForConsole(target, dns ?? new WindowsInventoryDns(), token));
    }

    /// <summary>Before anything is sent to a connected target again: its name must still lead to the same address.</summary>
    public static async Task VerifyAsync(InventoryEndpoint selected, CancellationToken cancellation, IInventoryDns? dns = null)
    {
        if (Target.Parse(selected.Fqdn) is not { IsIp: false } target) return;
        var address = await Within(null, cancellation, token => InventoryIdentity.ForwardAsync(target, dns ?? new WindowsInventoryDns(), token));
        if (!address.Equals(selected.Address)) throw new InventoryNameException("TargetChanged");
    }

    private static async Task<T> Within<T>(TimeSpan? timeout, CancellationToken cancellation, Func<CancellationToken, Task<T>> resolve)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        budget.CancelAfter(timeout ?? TimeSpan.FromSeconds(10));
        try
        {
            budget.Token.ThrowIfCancellationRequested();
            var result = await resolve(budget.Token).WaitAsync(budget.Token);
            budget.Token.ThrowIfCancellationRequested();
            return result;
        }
        catch (System.Net.Sockets.SocketException) { throw new InventoryNameException("InventoryDns"); }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { throw new TimeoutException(); }
    }
}
