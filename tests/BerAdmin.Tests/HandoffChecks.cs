using System.Net;
using BerAdmin.Core;

internal static class HandoffChecks
{
    private const string Host = "qa.example.test";
    private static readonly IPAddress Ip = IPAddress.Parse("10.5.2.8");

    internal static async Task RunAsync(Action<string, bool> check)
    {
        foreach (var (kind, argument) in new[] {
            (HandoffKind.ShareC, @"\\qa.example.test\C$"), (HandoffKind.ShareD, @"\\qa.example.test\D$"),
            (HandoffKind.Rdp, "/v:qa.example.test"), (HandoffKind.ComputerManagement, "/computer=qa.example.test"), (HandoffKind.ServiceConsole, "/computer=qa.example.test"),
            (HandoffKind.EventViewer, "/computer=qa.example.test"), (HandoffKind.RemoteAssistance, "qa.example.test") })
        {
            var dns = new FakeDns();
            var launcher = new FakeLauncher();
            int prompts = 0;
            bool accepted = await Handoff.RunAsync(Host, true, kind, e => {
                prompts++;
                return dns.Count == 1 && launcher.Calls.Count == 0 && e == new InventoryEndpoint(Host, Ip);
            }, launcher, default, dns);
            check("handoff verified fixed argument " + kind, accepted && prompts == 1 && dns.Count == 2 &&
                launcher.Calls.SequenceEqual([(kind, argument)]));
        }

        var blocked = new FakeLauncher();
        var refused = new FakeDns();
        bool opened = await Handoff.RunAsync(Host, true, HandoffKind.Rdp, _ => false, blocked, default, refused);
        check("declined handoff", !opened && blocked.Calls.Count == 0 && refused.Count == 1);

        foreach (var (input, authorized) in new[] {
            (Host, false), ("host.example /admin", true), (@"host.example\C$", true),
            ("host.example;calc", true), ("rdp://host.example", true), ("-v:host.example", true) })
        {
            var dns = new FakeDns();
            await Expect<ArgumentException>("reject handoff " + input, check,
                () => Handoff.RunAsync(input, authorized, HandoffKind.Rdp, _ => throw new Exception("Unexpected prompt"), blocked, default, dns));
            check("invalid handoff avoids I/O", dns.Count == 0 && blocked.Calls.Count == 0);
        }

        var changed = new FakeDns { Next = IPAddress.Parse("10.5.2.9") };
        await Expect<InventoryNameException>("reject DNS change after consent", check,
            () => Handoff.RunAsync(Host, true, HandoffKind.ShareD, _ => true, blocked, default, changed));
        check("changed endpoint never launches", changed.Count == 2 && blocked.Calls.Count == 0);

        using var canceled = new CancellationTokenSource();
        var cancelDns = new FakeDns();
        await Expect<OperationCanceledException>("cancel during handoff confirmation", check,
            () => Handoff.RunAsync(Host, true, HandoffKind.ShareC, _ => { canceled.Cancel(); return true; },
                blocked, canceled.Token, cancelDns));
        check("canceled handoff never launches", blocked.Calls.Count == 0);

        var failing = new FakeLauncher { Fail = true };
        await Expect<InvalidOperationException>("propagate launcher failure", check,
            () => Handoff.RunAsync(Host, true, HandoffKind.Rdp, _ => true, failing, default, new FakeDns()));
        check("launcher failure attempts once", failing.Calls.Count == 1);
    }

    private static async Task Expect<T>(string name, Action<string, bool> check, Func<Task> test) where T : Exception
    {
        try { await test(); }
        catch (T) { check(name, true); return; }
        check(name, false);
    }
    private sealed class FakeLauncher : IClientLauncher
    {
        internal bool Fail { get; init; }
        internal List<(HandoffKind, string)> Calls { get; } = [];
        public void Start(HandoffKind kind, string argument)
        {
            Calls.Add((kind, argument));
            if (Fail) throw new InvalidOperationException("fixture");
        }
    }
    private sealed class FakeDns : IInventoryDns
    {
        internal int Count { get; private set; }
        internal IPAddress Next { get; init; } = Ip;
        public Task<IPAddress[]> ForwardAsync(string name, CancellationToken cancellation)
        {
            if (name != Host + ".") throw new InvalidOperationException("Unexpected DNS query");
            return Task.FromResult<IPAddress[]>([++Count == 1 ? Ip : Next]);
        }
        public Task<string[]> ReverseAsync(IPAddress address, CancellationToken cancellation) =>
            throw new InvalidOperationException("Unexpected reverse DNS query");
    }
}
