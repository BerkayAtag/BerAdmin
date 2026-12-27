using System.Net;
using BerAdmin.Core;

internal static class ApplicationChecks
{
    private const string App = """{"Name":" 7-Zip 26.01 (x64) ","Version":"26.01","Publisher":"Igor Pavlov","Installed":"20261103","Size":"5938","Scope":"64 bit","Uninstall":"\"C:\\Program Files\\7-Zip\\Uninstall.exe\"","Hidden":false}""";

    internal static async Task RunAsync(Action<string, bool> check)
    {
        static string Page(params string[] apps) => $$"""{"Machine":"PC-07","Apps":[{{string.Join(",", apps)}}]}""";
        var read = InstalledApps.Parse(Page(App));
        check("application fields", read.Machine == "PC-07" && read.Apps is [var app] && app == new InstalledApp("7-Zip 26.01 (x64)", "26.01",
            "Igor Pavlov", "2026-11-03", 5938, "64 bit", "\"C:\\Program Files\\7-Zip\\Uninstall.exe\"", false) && app.SizeMb is > 5.79m and < 5.8m);
        var odd = InstalledApps.Parse(Page(App.Replace("20261103", "3.11.2026").Replace("5938", ""), App.Replace(" 7-Zip", "Şirket \\u0130stemci"))).Apps;
        check("odd date stays readable, missing size stays empty", odd.Any(a => a is { Installed: "3.11.2026", SizeKb: null, SizeMb: null }));
        check("applications are sorted by name and keep their letters", odd.Length == 2 && odd[1].Name.StartsWith("Şirket İstemci"));
        check("nothing installed is an answer", InstalledApps.Parse(Page()).Apps.Length == 0);
        foreach (var (name, text) in new[] { ("cut", Page(App)[..^20]), ("empty", ""), ("without a machine", Page(App).Replace("PC-07", "")),
            ("with a nameless entry", Page(App.Replace(" 7-Zip 26.01 (x64) ", " "))), ("with an unknown field", Page(App.Replace("\"Size\"", "\"Weight\""))) })
        {
            var refused = false;
            try { InstalledApps.Parse(text); } catch (FormatException) { refused = true; }
            check("application list refused: " + name, refused);
        }

        var hidden = read.Apps[0] with { Name = "Microsoft Visual C++ Runtime", Publisher = "Microsoft Corporation", Hidden = true };
        check("every word must match", InstalledApps.Matches(read.Apps[0], "pavlov 26", false) && !InstalledApps.Matches(read.Apps[0], "pavlov 27", false));
        check("hidden entries are asked for", !InstalledApps.Matches(hidden, "", false) && InstalledApps.Matches(hidden, "visual micro", true));

        var script = InstalledApps.Script("BerAdmin-1.json");
        check("target script fits into one quoted argument", !script.Contains('"') && !script.Contains('\n') && script.All(char.IsAscii) && script.Length < 4000 &&
            script.EndsWith(@" [IO.File]::WriteAllText($env:SystemRoot + '\Temp\BerAdmin-1.json', $json)"));
        check("target script changes nothing else", !new[] { "Set-", "Remove-", "New-Item", "SetValue", "DeleteSubKey", "CreateSubKey", "Start-Process", "Invoke-Expression" }.Any(script.Contains));

        var asked = new List<string>();
        Task<InstalledApps> Read(string input, bool authorized) => InventoryReader.ReadApplicationsAsync(input, authorized,
            (name, _) => { asked.Add(name); return Task.FromResult(read); }, default, new OneComputer());
        foreach (var (input, name) in new[] { ("PC-07", "pc-07"), ("pc-07.example.test", "pc-07.example.test"), ("10.5.2.8", "10.5.2.8") })
        {
            asked.Clear();
            check("application list takes " + input, await Read(input, true) == read && asked.SequenceEqual([name]));
        }
        asked.Clear();
        foreach (var (input, authorized) in new[] { ("PC-07", false), ("8.8.8.8", true), ("pc-07 & calc", true) })
        {
            var refused = false;
            try { await Read(input, authorized); } catch (ArgumentException) { refused = true; }
            check($"application list refuses {input} ({(authorized ? "authorized" : "not authorized")})", refused && asked.Count == 0);
        }
    }

    private sealed class OneComputer : IInventoryDns
    {
        public Task<IPAddress[]> ForwardAsync(string name, CancellationToken cancellation) => Task.FromResult<IPAddress[]>([IPAddress.Parse("10.5.2.8")]);
        public Task<string[]> ReverseAsync(IPAddress address, CancellationToken cancellation) => throw new InventoryNameException("PtrInvalid");
    }
}
