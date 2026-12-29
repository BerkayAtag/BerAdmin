using System.Globalization;
using BerAdmin.Core;

internal static class ApplicationChecks
{
    private const string App = """{"Name":" 7-Zip 26.01 (x64) ","Version":"26.01","Publisher":"Igor Pavlov","Installed":"20261103","Size":"5938","Scope":"64 bit","Uninstall":"\"C:\\Program Files\\7-Zip\\Uninstall.exe\"","More":["\"C:\\Program Files\\7-Zip\\Uninstall.exe\" /S","","C:\\Program Files\\7-Zip\\","","https://www.7-zip.org/","","HKEY_LOCAL_MACHINE\\SOFTWARE\\7-Zip"],"Hidden":false}""";

    internal static void Run(Action<string, bool> check)
    {
        static string Page(params string[] apps) => $$"""{"Machine":"PC-07","Apps":[{{string.Join(",", apps)}}]}""";
        var read = InstalledApps.Parse(Page(App));
        check("application fields", read.Machine == "PC-07" && read.Apps is [var app] && app == new InstalledApp("7-Zip 26.01 (x64)", "26.01",
            "Igor Pavlov", "2026-11-03", 5938, "64 bit", "\"C:\\Program Files\\7-Zip\\Uninstall.exe\"", false, app.More) && app.More is [_, _, @"C:\Program Files\7-Zip\", _, _, _, _] && app.SizeMb is > 5.79m and < 5.8m);
        var odd = InstalledApps.Parse(Page(App.Replace("20261103", "3.11.2026").Replace("5938", ""), App.Replace(" 7-Zip", "Şirket \\u0130stemci"))).Apps;
        check("odd date stays readable, missing size stays empty", odd.Any(a => a is { Installed: "3.11.2026", SizeKb: null, SizeMb: null }));
        check("applications are sorted by name and keep their letters", odd.Length == 2 && odd[1].Name.StartsWith("Şirket İstemci"));
        check("nothing installed is an answer", InstalledApps.Parse(Page()).Apps.Length == 0);
        foreach (var (name, text) in new[] { ("cut", Page(App)[..^20]), ("empty", ""), ("without a machine", Page(App).Replace("PC-07", "")),
            ("with a nameless entry", Page(App.Replace(" 7-Zip 26.01 (x64) ", " "))), ("with fewer details", Page(App.Replace("\"https://www.7-zip.org/\",", ""))), ("with an unknown field", Page(App.Replace("\"Size\"", "\"Weight\""))) })
        {
            var refused = false;
            try { TargetLists.Applications.Parse(text); } catch (FormatException) { refused = true; }
            check("application list refused: " + name, refused);
        }

        var listing = TargetLists.Applications.Parse(Page(App, App.Replace(" 7-Zip 26.01 (x64) ", "Microsoft Visual C++ Runtime").Replace("Igor Pavlov", "Microsoft Corporation").Replace("false", "true")));
        var culture = CultureInfo.GetCultureInfo("tr-TR");
        bool Shown(int row, string search, bool hidden) => TargetList.Matches(listing.Rows[row], search, hidden, culture);
        check("application list has one cell for each heading", listing.Rows.All(r => r.Cells.Length == TargetLists.Applications.Columns.Length));
        check("every word must match", Shown(0, "pavlov 26", false) && !Shown(0, "pavlov 27", false));
        check("hidden entries are asked for", !Shown(1, "", false) && Shown(1, "visual micro", true));
    }
}
