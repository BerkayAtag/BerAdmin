using System.Net;
using System.Text.RegularExpressions;
using BerAdmin.Core;

internal static class ToolboxChecks
{
    internal static async Task RunAsync(Action<string, bool> check)
    {
        var ids = Toolbox.Commands.Select(c => c.Id).ToArray();
        check("ready command ids unique", ids.Distinct().Count() == ids.Length);
        check("every category has a command",
            Enum.GetValues<CommandCategory>().All(c => Toolbox.Commands.Any(x => x.Category == c)));
        check("programs are bare system executables",
            Toolbox.Commands.All(c => c.IsPortTest || Regex.IsMatch(c.Program, @"\A[a-z0-9-]+\.exe\z")));
        check("target commands are read-only",
            Toolbox.Commands.Where(c => c.NeedsTarget).All(c => !c.ChangesSystem && !c.NeedsElevation &&
                c.Category == CommandCategory.RemoteTarget));
        check("remote category always takes a target",
            Toolbox.Commands.Where(c => c.Category == CommandCategory.RemoteTarget).All(c => c.NeedsTarget));
        foreach (var id in new[] { "FlushDns", "GpUpdate", "KlistPurge", "WinsockReset", "SfcScan", "DismRestore", "DismCleanup",
                                   "RestartSpooler", "RestartIntune", "SccmMachinePolicy",
                                   "ChkdskRepair", "ChkdskSurface", "ChkdskCancel", "PrintQueueClear", "UpdateReset", "TimeResync", "RegisterDns", "DefenderUpdate", "DefenderScan", "Restart", "RestartCancel" })
            check("asks before changing " + id, Toolbox.Command(id).ChangesSystem);

        check("a command that changes something says so", Toolbox.Commands.Where(c => c.IsPowerShell && !c.ChangesSystem).All(c =>
            !Regex.IsMatch(c.TargetBody, @"\b(Set|Remove|Rename|Clear|New|Stop|Start|Restart|Update|Invoke)-(?!Object\b)[A-Z]")));

        check("plan keeps fixed arguments", Toolbox.Command("IpConfig").Plan().Display == "ipconfig /all");
        var names = new FakeTransport { Answers = [IPAddress.Parse("10.4.5.6")] };
        async Task<CommandPlan?> Remote(string id, string input) =>
            (await Toolbox.Command(id).PlanAsync(input, true, default, names)).Plan;

        check("ping goes to the validated address",
            (await Remote("Ping", " PC-07.corp.example. "))!.Arguments.SequenceEqual(["-n", "4", "10.4.5.6"]));
        check("target name is resolved once, fully qualified", names.Names.SequenceEqual(["pc-07.corp.example."]));
        check("port test goes to the validated address",
            (await Remote("Ports", "pc-07"))!.Display == "TCP 10.4.5.6 135 445 3389 5985 5986");
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var open = ((IPEndPoint)listener.LocalEndpoint).Port;
        var closed = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        closed.Start();
        var free = ((IPEndPoint)closed.LocalEndpoint).Port;
        closed.Stop();
        var ports = (await PortTest.RunAsync(["127.0.0.1", $"{open}", $"{free}"], default)).Split(Environment.NewLine);
        listener.Stop();
        check("the port test tells open from closed", ports is [var first, var second] && first == $"TCP {open,-5} open" && second == $"TCP {free,-5} closed/filtered");
        using (var given = new CancellationTokenSource())
        {
            given.Cancel();
            await ResolverChecks.Expect<OperationCanceledException>("a port test can be given up", check, () => PortTest.RunAsync(["127.0.0.1", "9"], given.Token));
        }
        check("nothing that asks a target needs this computer's PowerShell", Toolbox.Commands.Where(c => c.NeedsTarget).All(c => !c.IsPowerShell));
        check("name stays for DNS lookup", (await Remote("NsLookup", "pc-07"))!.Arguments.SequenceEqual(["pc-07"]));
        check("private address used as typed", (await Remote("Tracert", "10.1.2.3"))!.Arguments[^1] == "10.1.2.3");

        check("every command that needs no target runs on a connected one",
            Toolbox.Commands.Where(c => !c.NeedsTarget).All(c => c.TargetBody.Length > 0 && c.TargetPlan().Display.Length > 0));
        check("a target's own policies and tickets", Toolbox.Command("GpResult").TargetPlan().Display == "gpresult /r /scope computer" &&
            Toolbox.Command("GpUpdate").TargetPlan().Display == "gpupdate /target:computer /force" &&
            Toolbox.Command("KlistPurge").TargetPlan().Display == "klist -li 0x3e7 purge" && Toolbox.Command("Klist").Plan().Display == "klist");
        check("only the machine's own tickets may be asked as SYSTEM", Toolbox.Commands.Where(c => c.ReadsSystemsOwn).Select(c => c.Id).SequenceEqual(["Klist", "KlistPurge"]));
        check("what is shown is what runs", Toolbox.Commands.Where(c => c.IsPowerShell && !c.NeedsTarget).All(c => c.TargetBody == c.TargetPlan().Display));

        foreach (var (answers, expected) in new (string[], ProbeState)[] {
            (["8.8.8.8"], ProbeState.OutsideLab), (["10.0.0.1", "8.8.8.8"], ProbeState.Ambiguous), ([], ProbeState.DnsFailed) })
            foreach (var command in Toolbox.Commands.Where(c => c.NeedsTarget))
            {
                var dns = new FakeTransport { Answers = answers.Select(IPAddress.Parse).ToArray() };
                var (plan, refusal) = await command.PlanAsync("intranet.example", true, default, dns);
                check($"no {command.Id} when the name is {expected}", plan is null && refusal == expected);
            }

        foreach (var (input, authorized) in new[] { ("pc-07", false), ("", true), ("8.8.8.8", true),
            ("pc'; calc; '", true), ("pc 07", true), ("pc&calc", true), ("$(calc)", true), ("-n", true),
            ("pc\u2019;calc", true), ("pc`ncalc", true) })
            foreach (var id in new[] { "Ping", "Ports" })
            {
                var dns = new FakeTransport();
                bool rejected = false;
                try { await Toolbox.Command(id).PlanAsync(input, authorized, default, dns); }
                catch (ArgumentException) { rejected = true; }
                check($"reject {id} target [{input}] {authorized}", rejected && dns.Names.Count == 0);
            }

        bool unplanned = false;
        try { Toolbox.Command("Ping").Plan(); }
        catch (InvalidOperationException) { unplanned = true; }
        check("remote commands cannot skip the address check", unplanned);

        check("scenarios reference known commands",
            Toolbox.Scenarios.All(s => s.CommandIds.Length > 0 && s.CommandIds.All(ids.Contains)));
        check("scenarios need no target",
            Toolbox.Scenarios.All(s => s.CommandIds.All(i => !Toolbox.Command(i).NeedsTarget)));
        check("tool ids unique", Toolbox.Tools.Select(t => t.Id).Distinct().Count() == Toolbox.Tools.Count &&
            Toolbox.TargetTools.Select(t => t.Id).Distinct().Count() == Toolbox.TargetTools.Count);
        check("every Windows tool works on a connected target", Toolbox.Tools.All(t => Toolbox.TargetTools.Any(r => r.Id == t.Id)));
        check("every tool but one opens inside the app", Toolbox.TargetTools.Where(t => t.Views.Length == 0).Select(t => t.Id).SequenceEqual(["RemoteAssistance"]));
        check("every window knows what it shows", Toolbox.TargetTools.All(t => t.Views.All(v => (v.Panel == ToolPanel.List) == (v.List is not null) && (v.List is null || TargetLists.All.Any(l => l.Id == v.List))) &&
            t.Views.Any(v => v.Panel == ToolPanel.Command) == (t.Command is not null) && (t.Command is null || ids.Contains(t.Command)) && t.Views.Select(v => v.Name).Distinct().Count() == t.Views.Length));
        check("every panel is offered", Enum.GetValues<ToolPanel>().All(p => Toolbox.TargetTools.Any(t => t.Views.Any(v => v.Panel == p))));
        // The window with the events asks for these itself.
        check("every list is offered", TargetLists.All.All(l => l == TargetLists.EventLogs || Toolbox.TargetTools.Any(t => t.Views.Any(v => v.List == l.Id))));
        check("Windows' own window stays within reach", Enum.GetValues<HandoffKind>().All(k => k == HandoffKind.Rdp || Handoff.IsShell(k) || Toolbox.TargetTools.Any(t => t.Console == k)));

        var disk = new DiskVolume("C:", 1000, 500);
        var healthy = new HealthSnapshot("pc", "Windows", TimeSpan.FromDays(1), 100, 50, [disk], false);
        check("healthy machine", HealthRules.Assess(healthy) is [{ Severity: Severity.Good, Key: "FindingGood" }]);
        check("disk warning below 15 percent",
            HealthRules.Assess(healthy with { Disks = [disk with { FreeBytes = 149 }] }) is [{ Severity: Severity.Warning, Argument: "C:" }]);
        check("disk critical below 5 percent",
            HealthRules.Assess(healthy with { Disks = [disk with { FreeBytes = 49 }] })[0].Severity == Severity.Critical);
        check("disk at 15 percent is fine",
            HealthRules.Assess(healthy with { Disks = [disk with { FreeBytes = 150 }] })[0].Severity == Severity.Good);
        check("empty disk size ignored",
            HealthRules.Assess(healthy with { Disks = [new("D:", 0, 0)] })[0].Severity == Severity.Good);
        var poor = HealthRules.Assess(healthy with { MemoryFree = 5, RebootPending = true, Uptime = TimeSpan.FromDays(20),
            Disks = [disk with { FreeBytes = 1 }] });
        check("all findings, worst first", poor.Select(f => f.Key).SequenceEqual(
            ["FindingDisk", "FindingMemory", "FindingReboot", "FindingUptime"]) && poor[0].Severity == Severity.Critical);
        check("uptime argument is whole days", poor[3].Argument == "20");

        var log = new SessionLog();
        int changes = 0;
        log.Changed += () => changes++;
        var at = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(3));
        for (int i = 0; i < SessionLog.MaxEntries + 3; i++)
            log.Add(new(at, "item " + i, "cmd", "OK", "line\r\n"));
        check("log keeps newest entries", log.Entries.Count == SessionLog.MaxEntries && log.Entries[0].Title == "item 3");
        var report = log.ToReport("Support report", at);
        check("report lists command and output", report.StartsWith("Support report") &&
            report.Contains("03:04:05  item 3  [OK]") && report.Contains("> cmd") && report.Contains("line"));
        log.Add(new(at, "big", "", "OK", new string('x', SessionLog.MaxOutput + 10)));
        check("log output bounded", log.Entries[^1].Output.Length < SessionLog.MaxOutput + 10 && log.Entries[^1].Output.EndsWith("[…]"));
        log.Clear();
        check("log clears", log.Entries.Count == 0 && changes == SessionLog.MaxEntries + 5);
    }

    private sealed class FakeTransport : ILabTransport
    {
        internal IPAddress[] Answers { get; init; } = [];
        internal List<string> Names { get; } = [];
        public Task<IPAddress[]> ResolveAsync(string name, CancellationToken cancellation)
        {
            Names.Add(name);
            return Task.FromResult(Answers);
        }
        public Task ConnectAsync(IPAddress address, CancellationToken cancellation) =>
            throw new InvalidOperationException("Planning must not connect.");
    }
}
