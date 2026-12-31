using System.Net;
using System.Net.Sockets;
using BerAdmin.Core;

internal static class LabAccessChecks
{
    public static async Task RunAsync(Action<string, bool> check)
    {
        foreach (var (input, kind) in new[]
        {
            ("Lab-PC", TargetKind.Hostname), ("host.example.", TargetKind.Fqdn),
            ("10.0.0.1", TargetKind.IPv4), ("[fd12:3456::9]", TargetKind.IPv6)
        })
            check("classify " + input, LabAccess.Select(input)?.Kind == kind);

        foreach (var input in new[] { "172.16.0.1", "172.31.255.254", "192.168.0.1", "fc00::1", "fdff::1" })
            check("allow lab literal " + input, LabAccess.Select(input) is not null);

        foreach (var input in new[] { "localhost", "172.15.0.1", "172.32.0.1", "192.0.2.1", "2001:db8::1",
                     "fe80::1", "10.0.0.1/24", "10.0.0.1,10.0.0.2", "host & cmd", "https://host.example" })
            check("reject lab target " + input, LabAccess.Select(input) is null);

        var own = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().SelectMany(i => i.GetIPProperties().UnicastAddresses).Select(a => a.Address.ToString()).ToArray();
        foreach (var input in new[] { "localhost", " " + Environment.MachineName.ToLowerInvariant() + " ", @"\\" + Environment.MachineName, Dns.GetHostName() + ".", "127.0.0.1", "127.0.0.2", "[::1]" }.Concat(own))
            check("this computer: " + input, LabAccess.IsThisComputer(input));
        foreach (var input in new[] { "", "another-" + Environment.MachineName, Environment.MachineName + ".example", "192.0.2.1", "2001:db8::1" })
            check($"another computer: [{input}]", !LabAccess.IsThisComputer(input));

        var denied = new FakeTransport();
        try { await LabAccess.CheckAsync("host.example", false, default, denied); }
        catch (ArgumentException) { }
        check("consent prevents DNS and TCP", denied.Names.Count == 0 && denied.Addresses.Count == 0);

        var canceled = new FakeTransport();
        var state = await LabAccess.CheckAsync("host.example", true, new CancellationToken(true), canceled);
        check("cancel before DNS or TCP", state == ProbeState.Canceled && canceled.Names.Count == 0 && canceled.Addresses.Count == 0);

        foreach (var (input, query) in new[] { ("LAB-PC", "lab-pc"), ("Lab.Example.", "lab.example."), ("Lab.Example", "lab.example.") })
        {
            var fake = new FakeTransport { Answers = [LabIp, LabIp] };
            state = await LabAccess.CheckAsync(input, true, default, fake);
            check("pin resolved address " + input, state == ProbeState.Connected && fake.Names.SequenceEqual([query])
                && fake.Addresses.SequenceEqual([LabIp]));
        }

        foreach (var input in new[] { "192.168.1.9", "fd12::a" })
        {
            var fake = new FakeTransport();
            state = await LabAccess.CheckAsync(input, true, default, fake);
            check("literal skips DNS " + input, state == ProbeState.Connected && fake.Names.Count == 0
                && fake.Addresses.SequenceEqual([IPAddress.Parse(input)]));
        }

        foreach (var (answers, expected) in new (IPAddress[], ProbeState)[]
        {
            ([], ProbeState.DnsFailed), ([IPAddress.Parse("192.0.2.1")], ProbeState.OutsideLab),
            ([LabIp, IPAddress.Parse("10.0.0.2")], ProbeState.Ambiguous)
        })
        {
            var fake = new FakeTransport { Answers = answers };
            state = await LabAccess.CheckAsync("lab.example", true, default, fake);
            check("resolution " + expected, state == expected && fake.Addresses.Count == 0);
        }

        foreach (var (code, expected) in new[] {
            (SocketError.HostNotFound, ProbeState.DnsFailed), (SocketError.TimedOut, ProbeState.DnsTimedOut) })
        {
            var fake = new FakeTransport { DnsError = new SocketException((int)code) };
            state = await LabAccess.CheckAsync("lab.example", true, default, fake);
            check("DNS " + code, state == expected && fake.Addresses.Count == 0);
        }

        foreach (var (code, expected) in new[] {
            (SocketError.ConnectionRefused, ProbeState.Refused), (SocketError.TimedOut, ProbeState.TimedOut),
            (SocketError.AccessDenied, ProbeState.TcpBlocked), (SocketError.HostUnreachable, ProbeState.Unreachable) })
        {
            var fake = new FakeTransport { ConnectError = new SocketException((int)code) };
            state = await LabAccess.CheckAsync("10.0.0.1", true, default, fake);
            check("TCP " + code, state == expected && fake.Addresses.Count == 1);
        }
    }

    private static readonly IPAddress LabIp = IPAddress.Parse("10.0.0.1");

    private sealed class FakeTransport : ILabTransport
    {
        public IPAddress[] Answers { get; init; } = [LabIp];
        public Exception? DnsError { get; init; }
        public Exception? ConnectError { get; init; }
        public List<string> Names { get; } = [];
        public List<IPAddress> Addresses { get; } = [];

        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellation)
        {
            Names.Add(host);
            return DnsError is null ? Task.FromResult(Answers) : Task.FromException<IPAddress[]>(DnsError);
        }

        public Task ConnectAsync(IPAddress ip, CancellationToken cancellation)
        {
            Addresses.Add(ip);
            return ConnectError is null ? Task.CompletedTask : Task.FromException(ConnectError);
        }
    }
}
