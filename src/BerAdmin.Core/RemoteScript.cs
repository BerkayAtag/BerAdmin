using System.Text;
using System.Text.RegularExpressions;

namespace BerAdmin.Core;

/// <summary>What a command on the target printed. Without an exit code it did not get to its end.</summary>
public sealed record RemoteAnswer(string Text, int? Exit);

/// <summary>
/// Wraps a fixed command for the target, where Windows PowerShell runs it. Nothing here holds a double quote, because the
/// script travels inside one. Every line is passed on as soon as it is printed and the last one carries the exit code, so
/// an answer that was cut off is never taken for a complete one.
/// </summary>
public static partial class RemoteScript
{
    internal const string End = "#BerAdmin-end ";

    /// <summary>
    /// The answer goes to a file in the target's Windows\Temp: PsExec loses most of what a program prints when nobody but
    /// another program is reading it. BerAdmin has created the file beforehand, which proves that the account may work
    /// there, and reads it while the command still writes. Without the file nothing runs: BerAdmin has given the command up.
    /// </summary>
    public static string ToFile(string body, string file, bool unicode = false) =>
        Modules(body) + "$file = New-Object IO.FileStream(($env:SystemRoot + '\\Temp\\" + file + "'), 'Open', 'Write', 'ReadWrite, Delete'); if (-not $file) { exit 1 }; " +
        "$out = New-Object IO.StreamWriter($file, (New-Object Text.UTF8Encoding($false))); $out.AutoFlush = $true; " +
        "function Say($line) { $out.WriteLine($line) }; " + Run(body, unicode) + "; $out.Dispose()";

    /// <summary>
    /// Ends a command that was given up, with everything it started: the target would otherwise carry on without PsExec.
    /// The file name is unique, so it finds the one command that carries it, and never itself.
    /// </summary>
    public static string Stop(string file) =>
        "Get-CimInstance Win32_Process | Where-Object { $_.ProcessId -ne $PID -and $_.Name -eq 'powershell.exe' -and $_.CommandLine -like '*" + file + "*' } | " +
        "ForEach-Object { & ([Environment]::SystemDirectory + '\\taskkill.exe') /PID $_.ProcessId /T /F }; " +
        // The star is for what else belongs to it; see UserScript.Input.
        "Remove-Item ($env:SystemRoot + '\\Temp\\" + Path.GetFileNameWithoutExtension(file) + "*') -ErrorAction SilentlyContinue";

    /// <summary>For WinRM, which hands over what the command prints.</summary>
    public static string ToOutput(string body, bool unicode = false) =>
        Modules(body) + "function Say($line) { Write-Output $line }; " + Run(body, unicode);

    private static string Run(string body, bool unicode) =>
        "$ProgressPreference = 'SilentlyContinue'; $global:LASTEXITCODE = 0; $bad = 0; " +
        // Some of Windows' messages do not say what they are about: 'Invalid namespace'.
        "function Why($e) { $m = ([string]$e.Exception.Message).Trim(); $t = [string]$e.CategoryInfo.TargetName; " +
        "if ($t -and -not $m.Contains($t)) { $m + ' (' + $t + ')' } else { $m } }; " +
        (unicode ? "try { [Console]::OutputEncoding = [Text.Encoding]::Unicode } catch { }; " : "") +
        // What a program writes to its error stream arrives as an error record as well; only a cmdlet's own error counts.
        "try { & { " + body + " } 2>&1 | ForEach-Object { if ($_ -is [Management.Automation.ErrorRecord]) { " +
        "if ($_.FullyQualifiedErrorId -like 'NativeCommandError*') { Say $_.Exception.Message } else { $bad = 1; Say (Why $_) } } else { Say ([string]$_) } } } " +
        "catch { $bad = 1; Say (Why $_) }; " +
        "if ($LASTEXITCODE) { $bad = $LASTEXITCODE }; Say ('" + End + "' + $bad)";

    /// <summary>
    /// Names the modules of the commands in a script. Otherwise Windows PowerShell goes through every module there is to find
    /// them, and for somebody who has never used it on that computer it does so each time: 22 seconds on a small machine.
    /// </summary>
    public static string Modules(string script) =>
        "Import-Module " + string.Join(", ", Commands().Matches(script).Select(m => ModuleOf(m.Value)).OfType<string>().SelectMany(With).Prepend(Utility).Distinct()) + " -ErrorAction SilentlyContinue; ";

    [GeneratedRegex(@"\b[A-Z][a-z]+-[A-Z][A-Za-z]+\b")]
    public static partial Regex Commands();

    private const string Utility = "Microsoft.PowerShell.Utility", Management = "Microsoft.PowerShell.Management", Cim = "CimCmdlets", Storage = "Storage";

    /// <summary>The module for disks is itself written with commands of others, which have to be there before it.</summary>
    private static string[] With(string module) => module == Storage ? [Management, Cim, Storage] : [module];

    /// <summary>Where a command comes from; null for those that are always there, and for what is no command.</summary>
    public static string? ModuleOf(string command) => command switch
    {
        "New-Object" or "Sort-Object" or "Select-Object" or "Format-Table" or "Format-List" or "Out-String" or "Get-Date" or "Start-Sleep" or "Write-Output" or "Write-Host" or "ConvertTo-Json" => Utility,
        "Get-Process" or "Stop-Process" or "Get-Service" or "Start-Service" or "Stop-Service" or "Restart-Service" or "Set-Service" or "Get-WmiObject" or "Get-HotFix" or
            "Get-ChildItem" or "Get-ItemProperty" or "Set-ItemProperty" or "Rename-Item" or "Remove-Item" or "Test-Path" or "Test-ComputerSecureChannel" => Management,
        "Get-CimInstance" or "Invoke-CimMethod" => Cim,
        "Get-WinEvent" => "Microsoft.PowerShell.Diagnostics",
        "Get-Disk" or "Get-PhysicalDisk" or "Get-Partition" or "Get-Volume" or "Repair-Volume" or "Get-StorageReliabilityCounter" => Storage,
        "Get-NetAdapter" => "NetAdapter",
        "Get-NetTCPConnection" => "NetTCPIP",
        "Get-MpComputerStatus" or "Get-MpThreatDetection" or "Update-MpSignature" or "Start-MpScan" => "Defender",
        _ when command.EndsWith("-LocalUser") || command.Contains("-LocalGroup") => "Microsoft.PowerShell.LocalAccounts",
        _ when command.Contains("-Smb") => "SmbShare",
        _ when command.EndsWith("-PnpDevice") => "PnpDevice",
        _ => null
    };

    /// <summary>A program of the target's own System32 with fixed arguments.</summary>
    public static string Program(string program, IEnumerable<string> arguments) =>
        "& ([Environment]::SystemDirectory + '\\" + program + "')" + string.Concat(arguments.Select(a => " " + Quote(a)));

    public static string Quote(string value) => "'" + value.Replace("'", "''") + "'";

    /// <summary>
    /// A text that did not come from BerAdmin, such as the name of a rule. PowerShell ends a text at a typographic apostrophe
    /// too, and a double quote would end the line, so everything but plain letters is written as its number.
    /// </summary>
    public static string Literal(string value)
    {
        static bool IsPlain(char c) => c is >= ' ' and <= '~' and not '"';
        if (value.All(IsPlain)) return Quote(value);
        var parts = new List<string> { "''" };
        for (var i = 0; i < value.Length;)
        {
            var from = i;
            while (i < value.Length && IsPlain(value[i])) i++;
            if (i > from) parts.Add(Quote(value[from..i]));
            else parts.Add("[char]" + ((int)value[i++]).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        return "(" + string.Join(" + ", parts) + ")";
    }

    /// <summary>The line that carries the exit code, not something the command has printed.</summary>
    public static string EndLine(int exit) => End + exit.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public static bool IsEnd(string line) => line.StartsWith(End, StringComparison.Ordinal);

    /// <summary>Reads an answer, finished or not.</summary>
    /// <param name="progress">The program shows its progress; of that only the latest state stays.</param>
    public static RemoteAnswer Read(string raw, bool progress = false)
    {
        var lines = new List<string>();
        int? exit = null;
        string? last = null;
        foreach (var line in raw.Replace("\0", "").Split('\n').Select(l => l.TrimEnd('\r')))
        {
            if (IsEnd(line) && int.TryParse(line[End.Length..], out var code)) { exit = code; break; }
            var shape = progress && line.Contains('%') && line.Any(char.IsAsciiDigit) ? Numbers().Replace(line, "") : null;
            if (shape is not null && shape == last) lines[^1] = line;
            // Windows PowerShell reads the line ends of a progress display as empty lines.
            else if (last is not null && line.Trim().Length == 0) continue;
            else { lines.Add(line); last = shape; }
        }
        return new(string.Join(Environment.NewLine, lines).Trim('\r', '\n').TrimEnd(), exit);
    }

    [GeneratedRegex(@"[\d\s=.,:]+")]
    private static partial Regex Numbers();
}
