using System.Text.RegularExpressions;
using BerAdmin.Core;

internal static class ToolboxChecks
{
    internal static void Run(Action<string, bool> check)
    {
        var ids = Toolbox.Commands.Select(c => c.Id).ToArray();
        check("ready command ids unique", ids.Distinct().Count() == ids.Length);
        check("every category has a command",
            Enum.GetValues<CommandCategory>().All(c => Toolbox.Commands.Any(x => x.Category == c)));
        check("programs are bare system executables",
            Toolbox.Commands.All(c => Regex.IsMatch(c.Program, @"\A[a-z0-9-]+\.exe\z")));
        check("elevated commands are not captured", Toolbox.Commands.All(c => c.CapturesOutput == !c.NeedsElevation));
        check("target commands are read-only",
            Toolbox.Commands.Where(c => c.NeedsTarget).All(c => !c.ChangesSystem && !c.NeedsElevation &&
                c.Category == CommandCategory.RemoteTarget));
        check("remote category always takes a target",
            Toolbox.Commands.Where(c => c.Category == CommandCategory.RemoteTarget).All(c => c.NeedsTarget));
        foreach (var id in new[] { "FlushDns", "GpUpdate", "KlistPurge", "WinsockReset", "SfcScan", "DismRestore",
                                   "RestartSpooler", "RestartIntune", "SccmMachinePolicy" })
            check("asks before changing " + id, Toolbox.Command(id).ChangesSystem);

        check("plan keeps fixed arguments", Toolbox.Command("IpConfig").Plan().Display == "ipconfig /all");
        check("plan inserts validated target",
            Toolbox.Command("Ping").Plan(" PC-07.corp.example. ", true).Arguments.SequenceEqual(["-n", "4", "pc-07.corp.example"]));
        check("plan inserts private address",
            Toolbox.Command("RemoteUsers").Plan("10.1.2.3", true).Arguments.SequenceEqual(["/server:10.1.2.3"]));
        check("script target stays quoted",
            Toolbox.Command("Ports").Plan("pc-07", true).Display.Contains("ConnectAsync('pc-07', $port)"));

        foreach (var (input, authorized) in new[] { ("pc-07", false), ("", true), ("8.8.8.8", true),
            ("pc'; calc; '", true), ("pc 07", true), ("pc&calc", true), ("$(calc)", true), ("-n", true),
            ("pc\u2019;calc", true), ("pc`ncalc", true) })
            foreach (var id in new[] { "Ping", "Ports" })
            {
                bool rejected = false;
                try { Toolbox.Command(id).Plan(input, authorized); }
                catch (ArgumentException) { rejected = true; }
                check($"reject {id} target [{input}] {authorized}", rejected);
            }

        check("scenarios reference known commands",
            Toolbox.Scenarios.All(s => s.CommandIds.Length > 0 && s.CommandIds.All(ids.Contains)));
        check("scenarios need no target",
            Toolbox.Scenarios.All(s => s.CommandIds.All(i => !Toolbox.Command(i).NeedsTarget)));
        check("tool ids unique", Toolbox.Tools.Select(t => t.Id).Distinct().Count() == Toolbox.Tools.Count);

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
}
