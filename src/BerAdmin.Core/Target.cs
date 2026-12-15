using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
namespace BerAdmin.Core;

public enum TargetKind { Hostname, Fqdn, IPv4, IPv6 }

public sealed class Target
{
    private static readonly Regex Label = new(@"\A[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?\z", RegexOptions.CultureInvariant);
    public string Host { get; }
    public IPAddress? Address { get; }
    public bool IsIp => Address is not null;
    public TargetKind Kind => Address?.AddressFamily switch
    {
        AddressFamily.InterNetwork => TargetKind.IPv4,
        AddressFamily.InterNetworkV6 => TargetKind.IPv6,
        _ => Host.Contains('.') ? TargetKind.Fqdn : TargetKind.Hostname
    };
    private Target(string host, IPAddress? address = null) => (Host, Address) = (host, address);

    public static Target? Parse(string? input)
    {
        var source = input?.Trim() ?? "";
        if (source.Length is 0 or > 254) return null;
        var bracket = source.StartsWith('[') && source.EndsWith(']');
        if (bracket) source = source[1..^1];
        if (source.Contains('%')) return null;
        if (IPAddress.TryParse(source, out var ip))
        {
            if (ip.IsIPv4MappedToIPv6) return null;
            if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) ||
                ip.Equals(IPAddress.Broadcast) || ip.IsIPv6Multicast ||
                (ip.AddressFamily == AddressFamily.InterNetwork && (bracket || ip.ToString()!=source || ip.GetAddressBytes()[0] >= 224)))
                return null;
            return new Target(ip.ToString(), ip);
        }
        if (bracket || source.Contains(':')) return null;
        var host = source.EndsWith('.') ? source[..^1] : source;
        var parts = host.Split('.');
        if (host.Length > 253 || host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ||
            parts.Any(x=>!Label.IsMatch(x)) || parts[^1].All(char.IsAsciiDigit)) return null;
        return new Target(host.ToLowerInvariant());
    }

    public string SharePath => @"\\" + (Address?.AddressFamily == AddressFamily.InterNetworkV6
        ? Host.Replace(':','-')+".ipv6-literal.net" : Host) + @"\C$";

    public string? WinRmHost(string? ptr, IEnumerable<IPAddress> forward)
    {
        if (!IsIp) return Host;
        var dns = Parse(ptr);
        var destinations = forward.Distinct().ToArray();
        return dns is { IsIp: false } && destinations.Length == 1 && destinations[0].Equals(Address) ? dns.Host : null;
    }
}
