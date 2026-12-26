using System.Globalization;
using System.Net;
using System.Text.Json;

namespace BerAdmin.Core;

public sealed record DiskVolume(string Name, ulong SizeBytes, ulong FreeBytes);
public sealed record MachineInventory(string Windows, string Version, string LastBootUtc,
    string[] Cpu, ulong RamBytes, DiskVolume[] Disks)
{
    public static MachineInventory Parse(string json)
    {
        MachineInventory? item;
        try { item = JsonSerializer.Deserialize<MachineInventory>(json, JsonSerializerOptions.Strict); }
        catch (JsonException e) { throw new FormatException("Invalid inventory JSON.", e); }
        if (item is null || string.IsNullOrWhiteSpace(item.Windows) || string.IsNullOrWhiteSpace(item.Version)
            || string.IsNullOrWhiteSpace(item.LastBootUtc) || !item.LastBootUtc.EndsWith('Z')
            || !DateTimeOffset.TryParse(item.LastBootUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _)
            || item.Cpu is not {Length: > 0} || item.Cpu.Any(string.IsNullOrWhiteSpace)
            || item.RamBytes == 0 || item.Disks is null
            || item.Disks.Any(d => d is null || string.IsNullOrWhiteSpace(d.Name) || d.FreeBytes > d.SizeBytes))
            throw new FormatException("Incomplete inventory.");
        return item;
    }
}

public interface IInventoryProvider
{
    Task<MachineInventory> ReadAsync(InventoryEndpoint endpoint, CancellationToken cancellation);
}

public static class InventoryReader
{
    public static Task<MachineInventory> ReadAsync(string input, bool authorized, IInventoryProvider provider,
        CancellationToken cancellation, TimeSpan? timeout = null, IInventoryDns? dns = null)
        => ReadAuthorizedAsync(input, authorized, provider.ReadAsync, cancellation, timeout, dns);

    public static Task<ListPage> ReadListAsync(string input, bool authorized, ListKind kind,
        IListProvider provider, CancellationToken cancellation, TimeSpan? timeout = null, IInventoryDns? dns = null)
    {
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        return ReadAuthorizedAsync(input, authorized, (endpoint, token) => provider.ReadListAsync(endpoint, kind, token),
            cancellation, timeout ?? TimeSpan.FromSeconds(kind == ListKind.Applications ? 120 : 25), dns);
    }

    /// <summary>The complete list, read through the administrative share; like the consoles it also takes a short name.</summary>
    public static Task<InstalledApps> ReadApplicationsAsync(string input, bool authorized,
        Func<string, CancellationToken, Task<InstalledApps>> read, CancellationToken cancellation, IInventoryDns? dns = null)
        => ReadAuthorizedAsync(input, authorized, (endpoint, token) => read(endpoint.Fqdn, token), cancellation,
            TimeSpan.FromSeconds(120), dns, forConsole: true);

    internal static async Task<T> ReadAuthorizedAsync<T>(string input, bool authorized,
        Func<InventoryEndpoint, CancellationToken, Task<T>> read, CancellationToken cancellation,
        TimeSpan? timeout, IInventoryDns? dns, bool forConsole = false)
    {
        if (!authorized || LabAccess.Select(input) is not {} target || (target.Kind == TargetKind.Hostname && !forConsole))
            throw new ArgumentException("An authorized FQDN or private IP is required; only consoles take a short name.");
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        budget.CancelAfter(timeout ?? TimeSpan.FromSeconds(25));
        try
        {
            budget.Token.ThrowIfCancellationRequested();
            InventoryEndpoint endpoint;
            dns ??= new WindowsInventoryDns();
            try
            {
                endpoint = await (forConsole ? InventoryIdentity.ResolveForConsole(target, dns, budget.Token)
                    : InventoryIdentity.Resolve(target, dns, budget.Token)).WaitAsync(budget.Token);
            }
            catch (System.Net.Sockets.SocketException) { throw new InventoryNameException("InventoryDns"); }
            budget.Token.ThrowIfCancellationRequested();
            var result = await read(endpoint, budget.Token).WaitAsync(budget.Token);
            budget.Token.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested && budget.IsCancellationRequested)
        { throw new TimeoutException(); }
    }
}
