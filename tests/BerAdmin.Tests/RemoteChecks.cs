using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using BerAdmin.Core;

/// <summary>What is sent to a connected computer, and how its answers are read.</summary>
internal static class RemoteChecks
{
    internal static void Run(Action<string, bool> check)
    {
        var bodies = TargetLists.All.Select(l => (l.Id, l.Body)).Append(("Overview", HealthSnapshot.TargetBody)).Append(("EndProcess", TargetLists.EndProcess(4711, "O'Neil")))
            .Append(("RemoteRegistry", RemoteRegistry.Start)).Append(("Resources", ResourceMeter.Body))
            .Concat(Toolbox.Commands.Where(c => !c.NeedsTarget).Select(c => (c.Id, c.TargetBody)));
        foreach (var (id, body) in bodies)
        {
            // Everything travels inside one quoted argument of a line that cmd.exe limits to 8191 characters.
            var script = RemoteScript.ToFile(body, "BerAdmin-" + new string('0', 32) + ".txt");
            check($"{id} fits into one quoted argument ({script.Length})", !script.Contains('"') && !script.Contains('\n') && !script.Contains('\r') &&
                script.All(char.IsAscii) && script.Length < 7000);
        }
        foreach (var (id, body) in TargetLists.All.Select(l => (l.Id, l.Body)).Append(("Resources", ResourceMeter.Body)))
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

        foreach (var list in TargetLists.All.Where(l => l.Read is null))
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
        check("ending a process names it and quotes the name", TargetLists.EndProcess(4711, "O'Neil") is var end && end.Contains("-Id 4711") && end.Contains("'O''Neil'"));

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
