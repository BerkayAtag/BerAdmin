using System.Net;
using System.Net.Sockets;

namespace BerAdmin.Core;

public enum ProbeState
{
    Connected, Refused, TimedOut, Unreachable, Failed,
    DnsFailed, DnsTimedOut, Ambiguous, OutsideLab, Canceled,
    TcpBlocked, AuthenticationFailed, PermissionDenied, ProviderFailed
}

public interface ILabTransport
{
    Task<IPAddress[]> ResolveAsync(string name, CancellationToken cancellation);
    Task ConnectAsync(IPAddress address, CancellationToken cancellation);
}

internal sealed class LabTransport : ILabTransport
{
    public Task<IPAddress[]> ResolveAsync(string name, CancellationToken cancellation) =>
        Dns.GetHostAddressesAsync(name, cancellation);

    public async Task ConnectAsync(IPAddress address, CancellationToken cancellation)
    {
        using var client = new TcpClient(address.AddressFamily);
        await client.ConnectAsync(address, 445, cancellation);
    }
}

public static class LabAccess
{
    private static bool InLab(IPAddress address)
    {
        var b = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
            return (b[0] & 0xfe) == 0xfc && address.ScopeId == 0;
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) ||
            (b[0] == 192 && b[1] == 168);
    }

    /// <summary>
    /// Local name discovery adds a link-local IPv6 answer beside the real address; it is no second destination.
    /// </summary>
    internal static IPAddress[] Distinct(IPAddress[] answers)
    {
        var routable = answers.Where(a => !a.IsIPv6LinkLocal).ToArray();
        return (routable.Length > 0 ? routable : answers).Distinct().Take(2).ToArray();
    }

    public static Target? Select(string input)
    {
        var target = Target.Parse(input);
        return target?.Address is {} ip && !InLab(ip) ? null : target;
    }

    /// <summary>Whether this computer itself is meant, under one of its own names or addresses.</summary>
    public static bool IsThisComputer(string input)
    {
        var name = input.Trim().Trim('\\').TrimEnd('.');
        if (IPAddress.TryParse(name, out var address))
            return IPAddress.IsLoopback(address) || System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .SelectMany(i => i.GetIPProperties().UnicastAddresses).Any(own => own.Address.Equals(address));
        var host = Dns.GetHostName();
        return new[] { "localhost", Environment.MachineName, host, host + "." + System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().DomainName }
            .Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The private address behind a target, for tools that are given a destination. Nothing is connected here.
    /// </summary>
    public static async Task<(IPAddress? Address, ProbeState State)> ResolveAsync(string input, bool authorized,
        CancellationToken cancellation, ILabTransport? transport = null)
    {
        if (!authorized || Select(input) is not {} target)
            throw new ArgumentException("An authorized lab target is required.");
        if (target.Address is {} literal) return (literal, ProbeState.Connected);

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        budget.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            budget.Token.ThrowIfCancellationRequested();
            var (address, refusal) = await LookupAsync(input, target, transport ?? new LabTransport(), budget.Token)
                .WaitAsync(budget.Token);
            return (address, refusal ?? ProbeState.Connected);
        }
        catch (OperationCanceledException)
        {
            return (null, cancellation.IsCancellationRequested ? ProbeState.Canceled : ProbeState.DnsTimedOut);
        }
        catch (SocketException error)
        {
            return (null, error.SocketErrorCode == SocketError.TimedOut ? ProbeState.DnsTimedOut : ProbeState.DnsFailed);
        }
    }

    private static async Task<(IPAddress? Address, ProbeState? Refusal)> LookupAsync(string input, Target target,
        ILabTransport transport, CancellationToken token)
    {
        // Qualify dotted names to avoid appending a DNS search suffix.
        var name = target.Kind == TargetKind.Fqdn || input.TrimEnd().EndsWith('.')
            ? target.Host + "." : target.Host;
        var answers = await transport.ResolveAsync(name, token);
        token.ThrowIfCancellationRequested();
        var distinct = Distinct(answers);
        if (distinct.Length == 0) return (null, ProbeState.DnsFailed);
        if (distinct.Length > 1) return (null, ProbeState.Ambiguous);
        return InLab(distinct[0]) ? (distinct[0], null) : (null, ProbeState.OutsideLab);
    }

    public static async Task<ProbeState> CheckAsync(string input, bool authorized,
        CancellationToken cancellation, ILabTransport? transport = null)
    {
        if (!authorized || Select(input) is not {} target)
            throw new ArgumentException("An authorized lab target is required.");

        transport ??= new LabTransport();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        budget.CancelAfter(TimeSpan.FromSeconds(3));
        var address = target.Address;
        bool resolving = address is null;
        try
        {
            budget.Token.ThrowIfCancellationRequested();
            if (resolving)
            {
                var (found, refusal) = await LookupAsync(input, target, transport, budget.Token);
                if (refusal is {} state) return state;
                address = found;
            }

            resolving = false;
            await transport.ConnectAsync(address!, budget.Token);
            budget.Token.ThrowIfCancellationRequested();
            return ProbeState.Connected;
        }
        catch (OperationCanceledException)
        {
            if (cancellation.IsCancellationRequested) return ProbeState.Canceled;
            return resolving ? ProbeState.DnsTimedOut : ProbeState.TimedOut;
        }
        catch (SocketException error)
        {
            if (cancellation.IsCancellationRequested) return ProbeState.Canceled;
            if (budget.IsCancellationRequested || error.SocketErrorCode == SocketError.TimedOut)
                return resolving ? ProbeState.DnsTimedOut : ProbeState.TimedOut;
            if (resolving) return ProbeState.DnsFailed;
            return error.SocketErrorCode switch
            {
                SocketError.AccessDenied => ProbeState.TcpBlocked,
                SocketError.ConnectionRefused => ProbeState.Refused,
                SocketError.NetworkUnreachable or SocketError.HostUnreachable => ProbeState.Unreachable,
                _ => ProbeState.Failed
            };
        }
    }
}
