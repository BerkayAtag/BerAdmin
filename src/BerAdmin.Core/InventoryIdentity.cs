using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace BerAdmin.Core;

public sealed record InventoryEndpoint(string Fqdn, IPAddress Address);
public sealed class InventoryNameException(string key) : Exception(key)
{
    public string Key { get; } = key;
}
public interface IInventoryDns
{
    Task<IPAddress[]> ForwardAsync(string absoluteName, CancellationToken token);
    Task<string[]> ReverseAsync(IPAddress address, CancellationToken token);
}

internal sealed class WindowsInventoryDns : IInventoryDns
{
    public Task<IPAddress[]> ForwardAsync(string name, CancellationToken token) =>
        Dns.GetHostAddressesAsync(name, token);

    // GetHostEntry returns a primary name; the policy needs every PTR in the answer.
    public Task<string[]> ReverseAsync(IPAddress address, CancellationToken token) => Task.Run(() =>
    {
        var bytes = address.GetAddressBytes().Reverse().ToArray();
        string key = address.AddressFamily == AddressFamily.InterNetwork
            ? string.Join(".", bytes) + ".in-addr.arpa."
            : string.Join(".", bytes.SelectMany(b => new[] { (b & 15).ToString("x"), (b >> 4).ToString("x") })) + ".ip6.arpa.";
        const ushort ptr = 12;
        int result = DnsQuery(key, ptr, 0, IntPtr.Zero, out var records, IntPtr.Zero);
        try
        {
            if (result != 0) throw new InventoryNameException("PtrInvalid");
            var names = new List<string>();
            for (var node = records; node != IntPtr.Zero;)
            {
                token.ThrowIfCancellationRequested();
                var row = Marshal.PtrToStructure<DnsRecord>(node);
                if (row.Type == ptr && (row.Flags & 3) == 1)
                    names.Add(Marshal.PtrToStringUni(row.Data) ?? "");
                node = row.Next;
            }
            return names.ToArray();
        }
        finally { if (records != IntPtr.Zero) DnsFree(records, 1); }
    }, token).WaitAsync(token);

    [StructLayout(LayoutKind.Sequential)]
    private struct DnsRecord
    {
        public IntPtr Next, Name;
        public ushort Type, Length;
        public uint Flags, Ttl, Reserved;
        public IntPtr Data;
    }
    [DllImport("dnsapi.dll", EntryPoint = "DnsQuery_W", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int DnsQuery(string name, ushort type, uint options, IntPtr extra, out IntPtr records, IntPtr reserved);
    [DllImport("dnsapi.dll")]
    private static extern void DnsFree(IntPtr records, int freeType);
}

internal static class InventoryIdentity
{
    internal static async Task<InventoryEndpoint> Resolve(Target target, IInventoryDns dns, CancellationToken token)
    {
        string name = target.Host;
        if (target.Address is {} ip)
        {
            var ptr = await dns.ReverseAsync(ip, token);
            var names = ptr.Select(n => Target.Parse(n)).ToArray();
            if (names.Length == 0 || names.Any(n => n?.Kind != TargetKind.Fqdn) ||
                names.Select(n => n!.Host).Distinct().Count() != 1)
                throw new InventoryNameException("PtrInvalid");
            name = names[0]!.Host;
        }
        token.ThrowIfCancellationRequested();
        var actual = await Forward(name + ".", dns, token);
        if (target.Address is {} expected && !expected.Equals(actual)) throw new InventoryNameException("PtrMismatch");
        return new(name, actual);
    }

    /// <summary>
    /// For the built-in consoles, which also accept a short name or a bare IPv4 address. A name must still lead to
    /// exactly one private address, and an address keeps its name when the reverse record can be confirmed.
    /// </summary>
    internal static async Task<InventoryEndpoint> ResolveForConsole(Target target, IInventoryDns dns, CancellationToken token)
    {
        if (target.Kind == TargetKind.Hostname) return new(target.Host, await Forward(target.Host, dns, token));
        if (target.Kind != TargetKind.IPv4) return await Resolve(target, dns, token);

        // Many sites have no reverse zone, and asking for one can take longer than the whole budget.
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(token);
        wait.CancelAfter(TimeSpan.FromSeconds(3));
        try { return await Resolve(target, dns, wait.Token).WaitAsync(wait.Token); }
        catch (Exception e) when (!token.IsCancellationRequested &&
            e is InventoryNameException or SocketException or OperationCanceledException)
        {
            return new(target.Host, target.Address!);
        }
    }

    internal static Task<IPAddress> ForwardAsync(Target target, IInventoryDns dns, CancellationToken token) =>
        Forward(target.Kind == TargetKind.Hostname ? target.Host : target.Host + ".", dns, token);

    private static async Task<IPAddress> Forward(string name, IInventoryDns dns, CancellationToken token)
    {
        var answers = LabAccess.Distinct(await dns.ForwardAsync(name, token));
        if (answers.Length != 1) throw new InventoryNameException("InventoryDns");
        if (LabAccess.Select(answers[0].ToString())?.Address is null) throw new InventoryNameException("InvOutside");
        return answers[0];
    }
}
