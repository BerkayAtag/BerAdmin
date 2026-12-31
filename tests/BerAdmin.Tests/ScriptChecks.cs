using System.Text;
using BerAdmin.Core;

/// <summary>Scripts that the user has written: how they travel, how their answer is read, and how their files are kept.</summary>
internal static class ScriptChecks
{
    internal static void Run(Action<string, bool> check)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        const string typed = "Get-Service | Where-Object Status -eq 'Running'\r\nWrite-Host \"ğüşıöç\"\r\nGet-SmbShare";
        const string answer = "BerAdmin-0123456789abcdef0123456789abcdef.txt";
        foreach (var (name, line) in new[] { ("PsExec", UserScript.ToFile(typed, answer, 200)), ("this computer", UserScript.ToOutput(typed, 200)), ("WinRM", UserScript.ToHost(typed, 200)) })
        {
            check($"what runs a script through {name} fits into one quoted argument ({line.Length})", !line.Contains('"') && !line.Contains('\n') && !line.Contains('\r') && line.All(char.IsAscii) && line.Length < 7000);
            check($"the script itself is not in the command line of {name}", !line.Contains("Running") && !line.Contains("Get-Service"));
            check($"{name} knows the modules of the script", line.Split("; ").FirstOrDefault(l => l.StartsWith("Import-Module ")) is { } modules && modules.Contains("SmbShare") && modules.Contains("Microsoft.PowerShell.Management"));
            check($"{name} says how the script ended", line.EndsWith("($Ber.Sign + '#BerAdmin-end ' + [int]$LASTEXITCODE)"));
        }
        check("through WinRM a script says where it runs before anything else", UserScript.ToHost(typed, 200) is var host && host.IndexOf("$BerHost.Id") is > 0 and var says && says < host.IndexOf("Import-Module"));
        var there = UserScript.ToFile(typed, answer, 120);
        check("the script lies beside its answer", UserScript.Input(answer) == "BerAdmin-0123456789abcdef0123456789abcdef-in.txt" && there.Contains(@"\Temp\" + UserScript.Input(answer)));
        check("the script is off the disk before it runs", there.IndexOf("[IO.File]::Delete(") is > 0 and var gone && gone < there.IndexOf("[scriptblock]::Create("));
        check("a stopped script leaves neither file behind", RemoteScript.Stop(answer).Contains(@"\Temp\BerAdmin-0123456789abcdef0123456789abcdef*'"));

        // ----- The lines of the answer.
        check("a line is told apart from its sign", UserScript.Read("\u0001 text") == new ScriptLine(UserScript.Plain, "text") && UserScript.Read("\u0001!bad") == new ScriptLine(UserScript.Error, "bad") &&
            UserScript.Read("\u0001?careful") == new ScriptLine(UserScript.Warning, "careful") && UserScript.Read("\u0001C").Kind == UserScript.Clear);
        check("what a program prints by itself stays as it is", UserScript.Read("!plain") == new ScriptLine(UserScript.Plain, "!plain") && UserScript.Read("") == new ScriptLine(UserScript.Plain, "") && UserScript.Read("\u0001") is { Kind: UserScript.Plain });
        // The console counts blue, green, red; a terminal red, green, blue.
        static int Ink(ConsoleColor color) => UserScript.Read("\u0001" + (char)('a' + (int)color) + "x").Color;
        check("colors keep their meaning", Ink(ConsoleColor.DarkRed) == 1 && Ink(ConsoleColor.DarkBlue) == 4 && Ink(ConsoleColor.Green) == 10 && Ink(ConsoleColor.Yellow) == 11 && Ink(ConsoleColor.Red) == 9 && Ink(ConsoleColor.Cyan) == 14 && Ink(ConsoleColor.Blue) == 12);
        check("what could not be read on the console is printed as usual", Ink(ConsoleColor.Black) == -1 && Ink(ConsoleColor.Gray) == -1 && Ink(ConsoleColor.White) == -1);

        List<string> heard = [];
        var feed = new ScriptFeed(heard.Add);
        foreach (var part in new[] { "\u0001 on", "e\r\n\u0001 two\r\n\u0001 th", "ree\n\u0001#BerAdmin-e", "nd 3\r\nlater\r\n" }) feed.Take(part);
        check("lines arrive whole, however the answer was cut", heard.SequenceEqual(["\u0001 one", "\u0001 two", "\u0001 three"]) && feed.Exit == 3);
        var cut = new ScriptFeed(_ => { });
        cut.Take("\u0001 one\n\u0001#BerAdmin-end 0");
        check("an answer without its last line has not ended", cut.Exit is null);

        heard.Clear();
        var direct = new ScriptFeed(heard.Add);
        direct.Take("50 %\u0001 next\r\n#BerAdmin-end 9\r\nhello\u0001#BerAdmin-end 4\r\n");
        check("a console line that was left open takes neither the next line nor the end with it", heard.SequenceEqual(["50 %", "\u0001 next", "#BerAdmin-end 9", "hello"]) && direct.Exit == 4);

        heard.Clear();
        var remote = new ScriptFeed(heard.Add);
        remote.Take("\u0001Hnobody\r\n\u0001H1; exit 2\r\n");
        var named = remote.Runner.IsCompleted;
        remote.Take("\u0001H4711 639030240000000000\r\n\u0001 one\r\n\u0001H1 2\r\n");
        check("a script says once in which program it runs, and nobody sees that", !named && heard.SequenceEqual(["\u0001 one"]) && remote.Runner is { IsCompletedSuccessfully: true, Result: (4711, 639030240000000000) });
        check("what ends it fits into a command line", UserScript.Stop(remote.Runner.Result) is var stop && !stop.Contains('"') && stop.Contains("GetProcessById(4711)") && stop.Contains("-eq 639030240000000000)"));

        // ----- A part of a script.
        check("a part keeps its place", UserScript.Part("Get-Date", 3, 5) == "\n\n    Get-Date" && UserScript.Part("x", 1, 1) == "x");

        // ----- Files.
        var turkish = Encoding.GetEncoding(1254);
        static byte[] Bytes(Encoding encoding, string text) => [.. encoding.Preamble, .. encoding.GetBytes(text)];
        foreach (var (name, content) in new[]
        {
            ("UTF-8 with its mark", Bytes(new UTF8Encoding(true), typed)), ("UTF-8", Bytes(new UTF8Encoding(false), typed)), ("UTF-16", Bytes(Encoding.Unicode, typed)),
            ("UTF-16, the other way round", Bytes(Encoding.BigEndianUnicode, typed)), ("the old Turkish code page", Bytes(turkish, typed))
        })
            check($"a file in {name} is read and written back unchanged", ScriptFile.Read(content, turkish) is var file && file.Text == typed && file.Write().SequenceEqual(content));
        check("plain letters need no mark", ScriptFile.Read("Get-Date"u8.ToArray(), turkish) is { Encoding: null } plain && plain.Write().SequenceEqual("Get-Date"u8.ToArray()));
        check("Windows PowerShell can tell the letters of a new file", new ScriptFile("'ğ'", null).Write().SequenceEqual(Bytes(new UTF8Encoding(true), "'ğ'")));
        check("a letter that the old code page does not have is kept", ScriptFile.Read(new ScriptFile("ğ → ✓", turkish).Write(), turkish).Text == "ğ → ✓");
        check("an empty file", ScriptFile.Read([], turkish) is { Text: "", Encoding: null });
    }
}
