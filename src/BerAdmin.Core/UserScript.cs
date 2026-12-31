using System.Globalization;
using System.Text;

namespace BerAdmin.Core;

/// <summary>One line that a script has printed.</summary>
/// <param name="Kind">See <see cref="UserScript"/>.</param>
public readonly record struct ScriptLine(char Kind, string Text)
{
    /// <summary>The color that Write-Host was given, by its number in <see cref="TerminalScreen"/>; -1 for none.</summary>
    public int Color => Kind is >= 'a' and <= 'p' && Kind - 'a' is var windows ? windows & 0b1010 | (windows & 1) << 2 | windows >> 2 & 1 : -1;
}

/// <summary>
/// Runs a script that the user has written. Unlike the fixed ones of <see cref="RemoteScript"/> it can be long and hold
/// anything, so it does not travel in the command line: it lies in a file for a moment, which is gone before the script
/// begins. It runs as if it had been typed. Each line that it prints arrives with a sign that says what it is.
/// </summary>
public static class UserScript
{
    /// <summary>What it writes, the first line of an error, its further lines, a warning, "clear the output", and "the rest is left out".</summary>
    public const char Plain = ' ', Error = '!', More = '.', Warning = '?', Clear = 'C', Cut = 'L';
    internal const char Sign = '\u0001';
    /// <summary>Begins the line that names the program in which the script runs.</summary>
    internal const char Runner = 'H';
    /// <summary>An endless loop must not fill the target's disk.</summary>
    private const int MostOnDisk = 50 << 20;
    /// <summary>What a script writes to the console itself is not counted there. Beyond this BerAdmin ends the script.</summary>
    public const int MostThere = 64 << 20;

    /// <summary>The file that holds the script, beside the one for the answer.</summary>
    public static string Input(string answer) => Path.GetFileNameWithoutExtension(answer) + "-in.txt";

    /// <summary>For a target through PsExec. The script lies in its Windows\Temp, where the answer goes as well.</summary>
    /// <param name="script">Only looked through for the modules that it needs.</param>
    public static string ToFile(string script, string answer, int columns) =>
        Modules(script) + "$BerFile = New-Object IO.FileStream(($env:SystemRoot + '\\Temp\\" + answer + "'), 'Open', 'Write', 'ReadWrite, Delete'); if (-not $BerFile) { exit 1 }; " +
        "$BerOut = New-Object IO.StreamWriter($BerFile, (New-Object Text.UTF8Encoding($false))); " + Direct +
        "function BerSay($line) { if ($BerFile.Length -lt " + MostOnDisk + ") { $BerOut.WriteLine($line) } elseif (-not $Ber.Cut) { $Ber.Cut = $true; $BerOut.WriteLine($Ber.Sign + '" + Cut + "') } }; " +
        Take("$env:SystemRoot + '\\Temp\\" + Input(answer) + "'") + Run(columns) + "; $BerOut.WriteLine(" + End + ")";

    /// <summary>For this computer: the script lies in the file that BERADMIN_SCRIPT names, and the answer goes to standard output.</summary>
    public static string ToOutput(string script, int columns) =>
        Modules(script) + "$BerOut = New-Object IO.StreamWriter([Console]::OpenStandardOutput(), (New-Object Text.UTF8Encoding($false))); " + Direct +
        "function BerSay($line) { $BerOut.WriteLine($line) }; " + Take("$env:BERADMIN_SCRIPT") + Run(columns) + "; BerSay (" + End + ")";

    /// <summary>
    /// For WinRM, which hands over the script as an argument. What a script inside a script prints would arrive all at once at
    /// its end, so each line goes to the window that WinRM has at this end.
    /// </summary>
    public static string ToHost(string script, int columns) =>
        "$BerHost = [Diagnostics.Process]::GetCurrentProcess(); function BerSay($line) { $Host.UI.WriteLine($line) }; BerSay ([string][char]1 + '" + Runner + "' + $BerHost.Id + ' ' + $BerHost.StartTime.Ticks); " +
        Modules(script) + "$BerText = [string]$args[0]; " + Run(columns) + "; BerSay (" + End + ")";

    /// <summary>
    /// Ends a script that runs through WinRM, with everything it started: it would otherwise go on although nobody listens
    /// any more. Every connection has a program of its own there, so nothing else ends with it.
    /// </summary>
    /// <param name="runner">What <see cref="ScriptFeed.Runner"/> says.</param>
    public static string Stop((int Id, long Began) runner) =>
        "$there = [Diagnostics.Process]::GetProcessById(" + runner.Id + "); if ($there.ProcessName -eq 'wsmprovhost' -and $there.Id -ne $PID -and $there.StartTime.Ticks -eq " + runner.Began + ") { " +
        "& ([Environment]::SystemDirectory + '\\taskkill.exe') /PID $there.Id /T /F | Out-Null }";

    /// <summary>
    /// The module with the commands for files, programs and services is always there, because a script can name them in many
    /// ways: dir, ls, get-item.
    /// </summary>
    private static string Modules(string script) => RemoteScript.Modules("Get-Process; " + script);

    /// <summary>What a script writes to the console itself arrives as well, without a sign.</summary>
    private const string Direct = "$BerOut.AutoFlush = $true; [Console]::SetOut($BerOut); ";
    private const string End = "$Ber.Sign + '" + RemoteScript.End + "' + [int]$LASTEXITCODE";
    private static string Take(string path) => "$BerPath = " + path + "; $BerText = [IO.File]::ReadAllText($BerPath); [IO.File]::Delete($BerPath); ";

    /// <summary>
    /// Runs $BerText in a pipeline of its own: there 'exit' ends the script and leaves its code in $LASTEXITCODE, and nothing
    /// that the script does ends the lines around it. There is no 'try' in it, because within one PowerShell gives a script up
    /// at errors after which it otherwise goes on.
    /// </summary>
    private static string Run(int columns) =>
        "$ProgressPreference = 'SilentlyContinue'; $global:LASTEXITCODE = 0; $Ber = @{ Sign = [string][char]1; Part = ''; Kind = ' '; Show = $null; Cut = $false }; " +
        "function BerTell($kind, $text) { foreach ($line in ([string]$text) -split '\\r?\\n') { BerSay ($Ber.Sign + $kind + $line); if ($kind -ceq '!') { $kind = '.' } } }; " +
        // Tables are held back until their width is known. Whatever comes after them has to wait for that.
        "function BerFlush { if ($Ber.Show) { $Ber.Show.End(); $Ber.Show = $null }; if ($Ber.Part) { BerTell $Ber.Kind $Ber.Part; $Ber.Part = ''; $Ber.Kind = ' ' } }; " +
        "function BerFail($e) { BerFlush; BerTell '!' ($e | Out-String -Width " + columns + ").Trim() }; " +
        "function Clear-Host { BerFlush; BerSay ($Ber.Sign + '" + Clear + "') }; " +
        "$BerScript = $null; try { $BerScript = [scriptblock]::Create($BerText) } catch { BerTell '!' $_.Exception.InnerException.Message }; " +
        "if ($BerScript) { try { $null = [powershell]::Create('CurrentRunspace').AddScript({ & $BerScript *>&1 | ForEach-Object { " +
            "if ($_ -is [Management.Automation.InformationRecord] -and $_.MessageData -is [Management.Automation.HostInformationMessage]) { " +
                "if ($Ber.Show) { BerFlush }; $BerSaid = $_.MessageData; if ($null -ne $BerSaid.ForegroundColor) { $Ber.Kind = [string][char](97 + [int]$BerSaid.ForegroundColor) }; " +
                "$Ber.Part += $BerSaid.Message; if (-not $BerSaid.NoNewLine) { BerTell $Ber.Kind $Ber.Part; $Ber.Part = ''; $Ber.Kind = ' ' } } " +
            "elseif ($_ -is [Management.Automation.ErrorRecord]) { if ($_.FullyQualifiedErrorId -like 'NativeCommandError*') { BerFlush; BerTell ' ' $_.Exception.Message } else { BerFail $_ } } " +
            "elseif ($_ -is [Management.Automation.WarningRecord]) { BerFlush; BerTell '?' $_.Message } " +
            // A text stays as it is, however long. Everything else looks as it does in a window of PowerShell.
            "elseif ($_ -is [string]) { BerFlush; BerTell ' ' $_ } " +
            "else { if ($Ber.Part) { BerFlush }; if (-not $Ber.Show) { $Ber.Show = { Out-String -Stream -Width " + columns + " | ForEach-Object { BerTell ' ' $_ } }.GetSteppablePipeline(); $Ber.Show.Begin($true) }; $Ber.Show.Process($_) } " +
        "} }.ToString()).Invoke() } catch { if ($_.Exception.InnerException.ErrorRecord) { BerFail $_.Exception.InnerException.ErrorRecord } else { BerFail $_ } }; BerFlush }";

    /// <summary>Reads a line of the answer.</summary>
    public static ScriptLine Read(string line)
    {
        if (line.Length < 2 || line[0] != Sign) return new(Plain, line);
        // The two that a console writes in anyway, and black, which nobody could read on it.
        var kind = line[1] is Error or More or Warning or Clear or Cut or (> 'a' and < 'p' and not 'h') ? line[1] : Plain;
        return new(kind, line[2..]);
    }

    /// <summary>
    /// A part of a script on its own, at the place where it stands: what PowerShell says about line 40 is then line 40 of the
    /// whole script.
    /// </summary>
    /// <param name="line">Counted from 1, as the column.</param>
    public static string Part(string text, int line, int column) => new string('\n', line - 1) + new string(' ', column - 1) + text;
}

/// <summary>Takes the answer of a script apart while it arrives.</summary>
/// <param name="line">Hears each line as soon as it is complete.</param>
public sealed class ScriptFeed(Action<string> line)
{
    private string rest = "";
    private static readonly string end = UserScript.Sign + RemoteScript.End;

    /// <summary>The exit code, once the script has ended by itself.</summary>
    public int? Exit { get; private set; }

    /// <summary>The program at the other end of WinRM that runs the script, as soon as it has said so.</summary>
    public Task<(int Id, long Began)> Runner => runner.Task;
    private readonly TaskCompletionSource<(int, long)> runner = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>What a script has written to the console itself may not have ended its line, so the next one stands right behind it.</summary>
    private static string[] Apart(string one) => one.IndexOf(UserScript.Sign) is > 0 and var at ? [one[..at], one[at..]] : [one];

    public void Take(string next)
    {
        if (Exit is not null) return;
        var lines = (rest + next).Split('\n');
        // The last one may still be on its way.
        rest = lines[^1];
        foreach (var one in lines[..^1].Select(l => l.TrimEnd('\r').Replace("\0", "")).SelectMany(Apart))
            if (one.StartsWith(end, StringComparison.Ordinal)) { Exit = RemoteScript.Read(one[1..]).Exit; return; }
            else if (one is [UserScript.Sign, UserScript.Runner, .. var name])
            {
                if (name.Split(' ') is [var id, var began] && int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) &&
                    long.TryParse(began, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)) runner.TrySetResult((number, ticks));
            }
            else line(one);
    }
}

/// <summary>A script in a file. It is written back the way it was, so that other programs read it as before.</summary>
/// <param name="Encoding">Null when nothing in the file says how it is meant: it holds only plain letters, or it is new.</param>
public sealed record ScriptFile(string Text, Encoding? Encoding)
{
    /// <summary>More is no script.</summary>
    public const int Longest = 4 << 20;
    /// <summary>Windows PowerShell takes a file without this mark for one of the computer's old code page and garbles its letters.</summary>
    private static readonly Encoding Marked = new UTF8Encoding(true);

    /// <param name="old">The computer's code page for programs without Unicode.</param>
    public static ScriptFile Read(byte[] content, Encoding old)
    {
        foreach (var encoding in new[] { Marked, Encoding.Unicode, Encoding.BigEndianUnicode })
            if (encoding.Preamble is { Length: > 0 } mark && content.AsSpan().StartsWith(mark)) return new(encoding.GetString(content, mark.Length, content.Length - mark.Length), encoding);
        if (content.All(b => b < 0x80)) return new(Encoding.ASCII.GetString(content), null);
        var plain = new UTF8Encoding(false, throwOnInvalidBytes: true);
        try { return new(plain.GetString(content), plain); }
        catch (DecoderFallbackException) { return new(old.GetString(content), old); }
    }

    public byte[] Write()
    {
        var encoding = Encoding;
        // A letter that the old code page does not have would become a question mark.
        if (encoding is null || encoding.GetString(encoding.GetBytes(Text)) != Text) encoding = Text.All(char.IsAscii) ? System.Text.Encoding.ASCII : Marked;
        return [.. encoding.Preamble, .. encoding.GetBytes(Text)];
    }
}
