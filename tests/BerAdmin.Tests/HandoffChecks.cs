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
            (HandoffKind.EventViewer, "/computer:qa.example.test"), (HandoffKind.RemoteAssistance, "qa.example.test"),
            (HandoffKind.PowerShell, "qa.example.test"), (HandoffKind.CommandPrompt, "qa.example.test") })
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

        foreach (var (kind, client) in new[] { (HandoffKind.PowerShell, "Enter-PSSession -ComputerName $name"), (HandoffKind.CommandPrompt, "winrs.exe") })
        {
            var script = RemoteShell.Script(kind, "pc-07", "Enter'a basın");
            check("remote window names its target and quotes its text " + kind, script.StartsWith("$name = 'pc-07'; ") && script.Contains(client) &&
                script.Contains("· pc-07'") && script.Contains("'Enter''a basın'"));
            check("remote window never leaves a local prompt " + kind,
                script.IndexOf("function prompt { ", StringComparison.Ordinal) is > 0 and var guard && guard < script.IndexOf(client, StringComparison.Ordinal) &&
                script.Contains("[Environment]::Exit(0) }"));
        }
        foreach (var (kind, command) in new[] { (HandoffKind.PowerShell, "powershell.exe -NoLogo -NoProfile -NoExit"), (HandoffKind.CommandPrompt, "cmd.exe /k 'prompt [%COMPUTERNAME%] $P$G'") })
        {
            var script = RemoteShell.Script(kind, "pc-07", "closed", @"C:\Users\O'Neil\PsExec64.exe");
            check("remote window through PsExec " + kind, script.Contains(@"& 'C:\Users\O''Neil\PsExec64.exe' -accepteula -nobanner ""\\$name"" " + command) &&
                !script.Contains("5986") && !script.Contains(" -s ") && !script.Contains(" -i ") &&
                script.IndexOf("function prompt { [Console]", StringComparison.Ordinal) is > 0 and var guard && guard < script.IndexOf("PsExec64", StringComparison.Ordinal));
        }
        await Expect<ArgumentOutOfRangeException>("only the two shells have a script", check, () => Task.FromResult(RemoteShell.Script(HandoffKind.Rdp, "pc-07", "")));

        // Consoles take what an administrator types on site: a short name, or an address without a reverse record.
        foreach (var (input, ptr, name, share) in new[] {
            ("PC-07", null, "pc-07", @"\\pc-07\C$"),
            ("10.5.2.8", null, "10.5.2.8", @"\\10.5.2.8\C$"),
            ("10.5.2.8", "other.example.test", "10.5.2.8", @"\\10.5.2.8\C$"),
            ("10.5.2.8", "pc-07.example.test", "pc-07.example.test", @"\\pc-07.example.test\C$") })
        {
            var launcher = new FakeLauncher();
            var shown = new List<InventoryEndpoint>();
            bool accepted = await Handoff.RunAsync(input, true, HandoffKind.ShareC, e => { shown.Add(e); return true; },
                launcher, default, new SiteDns { Ptr = ptr });
            check($"handoff opens {input} as {name} (PTR {ptr ?? "none"})", accepted &&
                shown.SequenceEqual([new InventoryEndpoint(name, Ip)]) && launcher.Calls.SequenceEqual([(HandoffKind.ShareC, share)]));
        }
        foreach (var answers in new[] { new[] { "8.8.8.8" }, ["10.5.2.8", "10.5.2.9"], [] })
            await Expect<InventoryNameException>($"short name refused for [{string.Join(",", answers)}]", check,
                () => Handoff.RunAsync("pc-07", true, HandoffKind.Rdp, _ => throw new Exception("Unexpected prompt"), new FakeLauncher(),
                    default, new SiteDns { Answers = answers }));
        var local = new FakeLauncher();
        await Handoff.RunAsync("pc-07", true, HandoffKind.Rdp, _ => true, local, default, new SiteDns { Answers = ["fe80::1", "10.5.2.8"] });
        check("link-local answer beside one private address is ignored", local.Calls.SequenceEqual([(HandoffKind.Rdp, "/v:pc-07")]));
        await Expect<InventoryNameException>("IPv6 without a reverse record is refused", check,
            () => Handoff.RunAsync("fd12::8", true, HandoffKind.Rdp, _ => true, new FakeLauncher(), default, new SiteDns()));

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
    /// <summary>A site network: one computer, with or without a reverse record.</summary>
    private sealed class SiteDns : IInventoryDns
    {
        internal string[] Answers { get; init; } = ["10.5.2.8"];
        internal string? Ptr { get; init; }
        public Task<IPAddress[]> ForwardAsync(string name, CancellationToken cancellation) =>
            Task.FromResult(name == "other.example.test." ? [IPAddress.Parse("10.5.2.9")] : Answers.Select(IPAddress.Parse).ToArray());
        public Task<string[]> ReverseAsync(IPAddress address, CancellationToken cancellation) =>
            Ptr is null ? throw new InventoryNameException("PtrInvalid") : Task.FromResult<string[]>([Ptr]);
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
