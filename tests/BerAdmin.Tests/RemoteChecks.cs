using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using BerAdmin.Core;

/// <summary>What is sent to a connected computer, and how its answers are read.</summary>
internal static class RemoteChecks
{
    internal static void Run(Action<string, bool> check)
    {
        var bodies = TargetLists.All.Select(l => (l.Id, l.Body)).Append(("Overview", HealthSnapshot.TargetBody)).Append(("EndProcess", TargetLists.EndProcess(Enumerable.Range(10_000, 200).ToArray(), "O'Neil")))
            .Append(("RemoteRegistry", RemoteRegistry.Start)).Append(("Resources", ResourceMeter.Body)).Append(("Events", TargetLists.Events("Microsoft-Windows-PowerShell/Operational", EventKind.AuditFailures, 720).Body))
            .Concat(Toolbox.Commands.Where(c => !c.NeedsTarget).Select(c => (c.Id, c.TargetBody)));
        foreach (var (id, body) in bodies)
        {
            // Everything travels inside one quoted argument of a line that cmd.exe limits to 8191 characters.
            var script = RemoteScript.ToFile(body, "BerAdmin-" + new string('0', 32) + ".txt");
            check($"{id} fits into one quoted argument ({script.Length})", !script.Contains('"') && !script.Contains('\n') && !script.Contains('\r') &&
                script.All(char.IsAscii) && script.Length < 7000);
        }
        // Without its module a command is found only after a search through all of them.
        string[] always = ["Where-Object", "ForEach-Object"], words = ["Cleanup-Image", "Microsoft-Windows", "Kernel-Power"];
        foreach (var (id, body) in bodies.Concat(TargetLists.All.SelectMany(l => RowActions.For(l).Where(a => a.Input != ActionInput.Password).Select(a => (a.Key, a.Script(new(l.Columns.Select(c => c.Number ? (object)1m : "1").ToArray()), "1"))))))
            check($"{id} names the modules of its commands", RemoteScript.Commands().Matches(body).Select(m => m.Value).Except(always).Except(words).Where(c => RemoteScript.ModuleOf(c) is null) is var unknown && !unknown.Any());
        check("the modules are named before anything else", RemoteScript.ToFile("Get-CimInstance x; Get-SmbShare; Get-CimInstance y", "f").StartsWith("Import-Module Microsoft.PowerShell.Utility, CimCmdlets, SmbShare -ErrorAction SilentlyContinue; $file") &&
            RemoteScript.Modules("Get-Disk; Get-CimInstance x").StartsWith("Import-Module Microsoft.PowerShell.Utility, Microsoft.PowerShell.Management, CimCmdlets, Storage -"));
        foreach (var (id, body) in TargetLists.All.Append(TargetLists.Events("System", EventKind.All, 0)).Select(l => (l.Id, l.Body)).Append(("Resources", ResourceMeter.Body)))
            check($"{id} only reads", !new[] { "Set-", "Remove-", "Clear-", "Stop-", "New-Item", "SetValue", "DeleteSubKey", "CreateSubKey", "Start-Process", "Invoke-Expression", "Restart-" }.Any(body.Contains));
        check("lists are told apart by what they run", TargetLists.All.Select(l => l.Body).Distinct().Count() == TargetLists.All.Count);

        var wrapped = RemoteScript.ToFile("Get-Date", "BerAdmin-1.txt");
        check("the answer goes to the file that BerAdmin created", wrapped.Contains(@"($env:SystemRoot + '\Temp\BerAdmin-1.txt'), 'Open', 'Write'"));
        check("a UTF-16 program is read as such", RemoteScript.ToFile("x", "f", unicode: true).Contains("[Text.Encoding]::Unicode") && !wrapped.Contains("Unicode"));
        check("programs come from the target's System32", RemoteScript.Program("dism.exe", ["/Online", "it's"]) == "& ([Environment]::SystemDirectory + '\\dism.exe') '/Online' 'it''s'");
        check("a given up command is found by its file only", RemoteScript.Stop("BerAdmin-1.txt") is var stop && stop.Contains("-like '*BerAdmin-1.txt*'") && stop.Contains("-ne $PID") && !stop.Contains('"'));

        check("finished answer", RemoteScript.Read("one\r\ntwo\r\n#BerAdmin-end 0\r\n") == new RemoteAnswer("one" + Environment.NewLine + "two", 0));
        check("exit code of the command", RemoteScript.Read("bad\n#BerAdmin-end 87\n").Exit == 87);
        check("an answer that was cut off has no exit code", RemoteScript.Read("one\r\n#BerAdmin-e") is { Exit: null });
        const string bar = "Start\r\n[==   10.0%   ]\r\n\r\n[====  55.5%   ]\r\n\r\n[=======100.0%=======]\r\nDone\r\n#BerAdmin-end 0";
        check("only the latest progress stays", RemoteScript.Read(bar, progress: true).Text.Split(Environment.NewLine) is ["Start", "[=======100.0%=======]", "Done"]);
        check("other output keeps every line", RemoteScript.Read("a 1%\na 2%\n#BerAdmin-end 0").Text.Contains("a 1%"));

        foreach (var list in TargetLists.All.Append(TargetLists.Events("System", EventKind.Problems, 24)).Where(l => l.Read is null))
        {
            var row = list.Columns.Select(c => c.Number ? "1234.5" : " x ").ToArray();
            var json = JsonSerializer.Serialize(new { Machine = "PC-07", Rows = new[] { row } });
            var read = list.Parse(json);
            check(list.Id + " reads text and numbers", read.Machine == "PC-07" && read.Rows is [var one] &&
                list.Columns.Select((c, i) => Equals(one[i], c.Number ? 1234.5m : (object)"x")).All(ok => ok));
            check(list.Id + " may be empty", list.Parse("""{"Machine":"PC-07","Rows":[]}""").Rows.Length == 0);
            check(list.Id + " calls Row with one value for each heading", Regex.IsMatch(list.Body, @"\bRow ") && list.Columns.Select(c => c.Key).Distinct().Count() == list.Columns.Length);
            foreach (var (name, text) in new[] { ("cut", json[..^4]), ("short row", """{"Machine":"PC-07","Rows":[["x"]]}"""), ("no machine", json.Replace("PC-07", "")), ("empty", "") })
            {
                var refused = false;
                try { list.Parse(text); } catch (FormatException) { refused = true; }
                check($"{list.Id} refused: {name}", refused);
            }
        }
        var wordy = new ListRow(["İstanbul Yazıcı", 12.5m, null]);
        check("search follows the language", TargetList.Matches(wordy, "istanbul 12,5", false, CultureInfo.GetCultureInfo("tr-TR")) &&
            !TargetList.Matches(wordy, "ankara", false, CultureInfo.GetCultureInfo("tr-TR")));
        check("ending processes names them and quotes the name", TargetLists.EndProcess([4711, 12], "O'Neil") is var end && end.Contains("$ids = @(4711, 12); ") && end.Contains("'O''Neil'") && end.Contains("$_.ProcessName -eq $name"));
        check("what Windows needs is known in any spelling", new[] { "lsass", "CSRSS", "System", "winlogon" }.All(TargetLists.IsCritical) && !new[] { "explorer", "svchost", "chrome" }.Any(TargetLists.IsCritical));
        ListRow Process(string name, int id, string account, string path, string session) => new(TargetLists.Processes.Columns.Select((c, i) => i switch
            { 0 => (object)name, 1 => (decimal)id, _ => c.Key switch { "Account" => account, "FilePath" => path, "SessionId" => session, _ => "" } }).ToArray());
        ListRow[] running = [Process("chrome", 10, @"A\b", "c.exe", "2"), Process("chrome", 11, @"A\b", "c.exe", "2"), Process("chrome", 12, @"A\c", "c.exe", "3"), Process("chrome", 13, @"A\b", "other.exe", "2"),
            Process("svchost", 20, "SYSTEM", "s.exe", "0"), Process("svchost", 21, "SYSTEM", "s.exe", "0"), Process("odd", 30, "", "", "")];
        int[] Same(int id) => TargetLists.SameProgram(running, running.Single(r => (decimal)r[1]! == id));
        check("a program is its processes in one session", Same(10).SequenceEqual([10, 11]) && Same(12).SequenceEqual([12]) && Same(13).SequenceEqual([13]));
        check("services are not one program", Same(20).SequenceEqual([20]) && Same(30).SequenceEqual([30]));
        Listing Seen(params string[] accounts) => new("PC-07", accounts.Select((a, i) => Process("p", 50 + i, a, "p.exe", "1")).Concat(running.Where(r => r[0] is "svchost")).ToArray());
        check("processes without their accounts are noticed", TargetLists.OwnersMissing(Seen("", "", @"A\b")) && !TargetLists.OwnersMissing(Seen(@"A\b", "")) && !TargetLists.OwnersMissing(Seen()));

        const string health = """{"Machine":"PC-07","Windows":"Microsoft Windows 11 Pro 24H2 (26100)","UptimeSeconds":90000,"MemoryTotal":17179869184,"MemoryFree":4294967296,"Disks":[{"Name":"C:","SizeBytes":1000,"FreeBytes":400}],"RebootPending":true,"User":"CORP\\ayse","Model":"Dell Inc. | Latitude | ABC123"}""";
        var overview = HealthSnapshot.Parse(health);
        check("overview of the target", overview is { ComputerName: "PC-07", User: @"CORP\ayse", Model: "Dell Inc. · Latitude · ABC123", RebootPending: true } &&
            overview.Uptime == TimeSpan.FromHours(25) && overview.Disks is [{ Name: "C:", FreeBytes: 400 }]);
        foreach (var (name, text) in new[] { ("cut", health[..^9]), ("no name", health.Replace("PC-07", "")), ("more free than there is", health.Replace("4294967296", "99999999999999")) })
        {
            var refused = false;
            try { HealthSnapshot.Parse(text); } catch (FormatException) { refused = true; }
            check("overview refused: " + name, refused);
        }
    }
}
