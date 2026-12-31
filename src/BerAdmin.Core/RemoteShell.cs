namespace BerAdmin.Core;

/// <summary>
/// The window in which an administrator types commands for the target, signed in with the chosen account.
/// BerAdmin neither sees nor stores what is typed there. The window belongs to the program that holds the connection, not to
/// a shell of this computer: many companies forbid PowerShell to the user who sits here, and without a shell nothing that is
/// meant for the target can ever run on this computer. When the connection ends, the window goes with it.
/// </summary>
public static class RemoteShell
{
    // Both prompts name the computer that will run the command. PowerShell reads each Enter that PsExec sends as two and
    // prompts twice; the carriage return puts the second prompt over the first.
    private const string Prompt = "function prompt { [string][char]13 + '[' + $env:COMPUTERNAME + '] PS ' + $PWD.Path + '> ' }";

    /// <summary>What runs on the target.</summary>
    private static string Command(HandoffKind kind) => kind switch
    {
        HandoffKind.PowerShell => $"powershell.exe -NoLogo -NoProfile -NoExit -Command \"{Prompt}\"",
        HandoffKind.CommandPrompt => "cmd.exe /k \"prompt [%COMPUTERNAME%] $P$G\"",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    /// <summary>The arguments for PsExec.</summary>
    public static string ThroughPsExec(HandoffKind kind, string name) => $@"-accepteula -nobanner \\{name} {Command(kind)}";

    /// <summary>The arguments for winrs.exe, which comes with Windows.</summary>
    public static string ThroughWinRm(HandoffKind kind, string name, bool https) =>
        $"-r:{(https ? "https" : "http")}://{name}:{(https ? 5986 : 5985)} {Command(kind)}";

    /// <summary>
    /// PowerShell's own remote session, for this computer's Windows PowerShell where it may run. It is the better window over
    /// WinRM: arrow keys and Tab work in it. Holds no double quote, because the script travels inside one.
    /// </summary>
    /// <param name="closed">Shown when the session never opened or has broken off.</param>
    public static string Session(string name, bool https, string closed)
    {
        // A typographic apostrophe or double quote would end the text early or break out of the command line.
        static string Quote(string value) => RemoteScript.Quote(value.Replace('"', '\''));
        return string.Join("; ",
            "$host.UI.RawUI.WindowTitle = " + Quote("PowerShell · " + name),
            // This computer's own prompt appears only without a remote session. It must never take a command meant for the
            // target. After 'exit' the session itself is still sound, and the window goes with it; otherwise the prompt says
            // what happened and waits for Enter.
            "function prompt { if ($session -and [string]$session.State -eq 'Opened') { Remove-PSSession $session; [Environment]::Exit(0) }; " +
                "[Console]::TreatControlCAsInput = $true; $host.UI.WriteLine(); $host.UI.WriteLine('Yellow', $host.UI.RawUI.BackgroundColor, " + Quote(closed) +
                "); while ([Console]::ReadKey($true).Key -ne 'Enter') { }; [Environment]::Exit(0) }",
            $"$session = New-PSSession -ComputerName {Quote(name)} -UseSSL:${(https ? "true" : "false")}",
            "if ($session) { Enter-PSSession -Session $session }");
    }

    /// <summary>
    /// PsExec can get in its own way for a moment: 13 when the same computer was reached under another of its names within
    /// the last ten seconds, seldom twenty, 6 and 1072 when its service there is just being removed after the use before.
    /// Another try after this pause gets through.
    /// </summary>
    /// <param name="tries">How many have ended like this.</param>
    /// <returns>Seconds; 0 when another try would end the same.</returns>
    public static int Pause(int code, int tries) => code switch { 13 when tries < 3 => 15, 6 or 1072 when tries < 5 => 3, _ => 0 };
}
