using System.Text.RegularExpressions;
using BerAdmin.Core;

/// <summary>What can be done with a row of a list, and what is sent to the target for it.</summary>
internal static class ActionChecks
{
    /// <summary>A name with everything in it that could end a text or a line early.</summary>
    private const string Nasty = "O'Neil’s \"x\"; calc | $(calc) `ışık";

    private static ListRow Row(TargetList list, params (string Column, object Value)[] cells) =>
        new(list.Columns.Select(c => cells.FirstOrDefault(x => x.Column == c.Key).Value ?? (c.Number ? 1m : "1")).ToArray());
    private static RowAction Find(TargetList list, string key) => RowActions.For(list).Single(a => a.Key == key);
    private static string Offered(TargetList list, ListRow row) => string.Join(" ", RowActions.For(list).Where(a => !a.ForAll && a.Fits(row)).Select(a => a.Key));

    internal static void Run(Action<string, bool> check)
    {
        check("plain text stays readable", RemoteScript.Literal("Print Spooler (x64)") == "'Print Spooler (x64)'" && RemoteScript.Literal("O'Neil") == "'O''Neil'");
        check("other letters travel as numbers", RemoteScript.Literal("a’b\"ı") == "('' + 'a' + [char]8217 + 'b' + [char]34 + [char]305)" && RemoteScript.Literal("") == "''");
        check("an event log's name cannot break out", TargetLists.Events(Nasty, EventKind.All, 1).Body is var log && !log.Contains('"') && log.All(char.IsAscii));
        check("the kind and the age of the events are asked for", TargetLists.Events("System", EventKind.Errors, 24).Body is var errors && errors.Contains("Level = 1, 2 }") && errors.Contains("AddHours(-24)") &&
            TargetLists.Events("System", EventKind.All, 0).Body is var all && !all.Contains("Level = 1") && !all.Contains("AddHours"));

        foreach (var list in TargetLists.All)
            foreach (var action in RowActions.For(list).Where(a => a.Input != ActionInput.Password))
            {
                var row = Row(list, list.Columns.Where(c => !c.Number && c.Key is not ("SessionNumber" or "FileNumber")).Select(c => (c.Key, (object)Nasty)).ToArray());
                var script = RemoteScript.ToFile(action.Script(row, Nasty), "BerAdmin-" + new string('0', 32) + ".txt");
                check($"{list.Id}: {action.Key} fits into one quoted argument ({script.Length})", !script.Contains('"') && !script.Contains('\n') && script.All(char.IsAscii) && script.Length < 7000 && !Regex.IsMatch(script, @"[^']; calc"));
            }
        check("keys are unique", RowActions.All.GroupBy(a => a.Key).All(g => g.Count() == 1));
        check("whatever ends or removes something asks first", RowActions.All.Where(a => Regex.IsMatch(a.Key, "Stop|Restart|End|Disable|Remove|Close")).All(a => a.Asks));
        check("a list without actions has none", RowActions.For(TargetLists.Applications).Count == 0);

        var services = TargetLists.Services;
        ListRow Service(string state, string mode, string delayed = "False", string name = "Spooler") => Row(services, ("ItemName", name), ("ServiceState", state), ("StartMode", mode), ("DelayedStart", delayed));
        check("a running service", Offered(services, Service("Running", "Auto")) == "ServiceStop ServiceRestart ServiceDelayed ServiceManual ServiceDisabled");
        check("a stopped service", Offered(services, Service("Stopped", "Manual")) == "ServiceStart ServiceAutomatic ServiceDelayed ServiceDisabled");
        check("a disabled service cannot be started", Offered(services, Service("Stopped", "Disabled")) == "ServiceAutomatic ServiceDelayed ServiceManual");
        check("a delayed service", Offered(services, Service("Running", "Auto", "True")) == "ServiceStop ServiceRestart ServiceAutomatic ServiceManual ServiceDisabled");
        check("the services that carry the connection are known", Find(services, "ServiceStop").CutsOff(Service("Running", "Auto", name: "LanmanServer")) && !Find(services, "ServiceStop").CutsOff(Service("Running", "Auto")) &&
            Find(services, "ServiceDisabled").CutsOff(Service("Running", "Auto", name: "WinRM")) && !Find(services, "ServiceManual").CutsOff(Service("Running", "Auto", name: "WinRM")));
        check("a service with a fixed place in the order is left alone", Find(services, "ServiceDelayed") is { Refusal: 87 } late && late.Script(Service("Running", "Auto"), "") is var waits &&
            waits.IndexOf("'Group'", StringComparison.Ordinal) is > 0 and var asked && asked < waits.IndexOf("sc.exe", StringComparison.Ordinal) && RowActions.All.Count(a => a.Refusal != 0) == 1);
        check("the start mode goes through Windows' own program", Find(services, "ServiceDelayed").Script(Service("Running", "Auto"), "").Contains(@"'\sc.exe') config 'Spooler' start= delayed-auto"));

        var tasks = TargetLists.Tasks;
        ListRow Task(string state) => Row(tasks, ("ItemName", "Defrag"), ("TaskPath", @"\Microsoft\Windows"), ("ServiceState", state));
        check("tasks by their state", Offered(tasks, Task("Ready")) == "TaskRun TaskDisable" && Offered(tasks, Task("Running")) == "TaskEnd TaskDisable" && Offered(tasks, Task("Disabled")) == "TaskEnable");
        check("a task is found by its folder and name", Find(tasks, "TaskRun").Script(Task("Ready"), "").Contains(@"GetFolder('\Microsoft\Windows').GetTask('Defrag')"));

        var devices = TargetLists.Devices;
        check("devices by their state", Offered(devices, Row(devices, ("DeviceProblem", 22m))) == "DeviceEnable" && Offered(devices, Row(devices, ("DeviceProblem", 0m))) == "DeviceDisable" &&
            Find(devices, "DeviceDisable").CutsOff(Row(devices, ("DeviceClass", "Net"))) && Find(devices, "DeviceScan").ForAll);

        var firewall = TargetLists.Firewall;
        check("rules by their state", Offered(firewall, Row(firewall, ("Enabled", "True"))) == "RuleDisable" && Offered(firewall, Row(firewall, ("Enabled", "False"))) == "RuleEnable");
        check("Windows' own shares stay", Offered(TargetLists.Shares, Row(TargetLists.Shares, ("ItemName", "C$"))) == "" && Offered(TargetLists.Shares, Row(TargetLists.Shares, ("ItemName", "Depo"))) == "ShareRemove");

        var users = TargetLists.Users;
        check("accounts by their state", Offered(users, Row(users, ("Enabled", "True"), ("LockedOut", "True"))) == "UserPassword UserDisable UserUnlock" && Offered(users, Row(users, ("Enabled", "False"), ("LockedOut", "False"))) == "UserPassword UserEnable");
        var refused = false;
        try { Find(users, "UserPassword").Script(Row(users), "secret"); } catch (InvalidOperationException) { refused = true; }
        check("a password never becomes part of a script", refused);
        var group = Row(TargetLists.Groups, ("GroupMembers", @"PC-07\Administrator, CORP\Domain Admins, S-1-5-21-1"), ("SecurityId", "S-1-5-32-544"));
        check("members of a group", Find(TargetLists.Groups, "GroupRemove").Choices(group) is [@"PC-07\Administrator", @"CORP\Domain Admins", "S-1-5-21-1"] &&
            Offered(TargetLists.Groups, Row(TargetLists.Groups, ("GroupMembers", ""))) == "GroupAdd" && Find(TargetLists.Groups, "GroupAdd").Script(group, @"CORP\ayse").Contains(@"-SID 'S-1-5-32-544' -Member 'CORP\ayse'"));
        foreach (var (list, column) in new[] { (TargetLists.ShareSessions, "SessionNumber"), (TargetLists.OpenFiles, "FileNumber") })
        {
            refused = false;
            try { RowActions.For(list)[0].Script(Row(list, (column, "1; calc")), ""); } catch (FormatException) { refused = true; }
            check($"{list.Id} takes numbers only", refused);
        }
    }
}
