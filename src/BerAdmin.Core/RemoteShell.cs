namespace BerAdmin.Core;

/// <summary>
/// The window in which an administrator types commands for the target, signed in with the chosen account.
/// BerAdmin neither sees nor stores what is typed there.
/// </summary>
public static class RemoteShell
{
    // Both prompts name the computer that will run the command. PowerShell reads each Enter that PsExec sends as two and
    // prompts twice; the carriage return puts the second prompt over the first.
    private const string CommandPrompt = "cmd.exe /k 'prompt [%COMPUTERNAME%] $P$G'";
    private const string Prompt = "function prompt { [string][char]13 + ''['' + $env:COMPUTERNAME + ''] PS '' + $PWD.Path + ''> '' }";
    private const string PowerShell = "powershell.exe -NoLogo -NoProfile -NoExit -Command '" + Prompt + "'";
    // Registry Editor cannot be told to open another computer; PowerShell browses and edits the same keys.
    private const string Registry = "powershell.exe -NoLogo -NoProfile -NoExit -Command 'Set-Location HKLM:\\; " + Prompt + "'";

    /// <summary>Holds no double quote: the script travels inside one.</summary>
    /// <param name="closed">Shown when the session has ended or never opened.</param>
    /// <param name="psExec">Where PsExec is; without it the window goes through WinRM.</param>
    /// <param name="retry">Shown before PsExec's second attempt.</param>
    public static string Script(HandoffKind kind, string name, string closed, string? psExec = null, string retry = "")
    {
        // A typographic apostrophe or double quote would end the text early or break out of the command line.
        static string Quote(string value) => RemoteScript.Quote(value.Replace('"', '\''));
        const string enter = "Enter-PSSession -ComputerName $name -UseSSL:$https";
        var (label, command, winRm) = kind switch
        {
            HandoffKind.PowerShell => ("PowerShell", PowerShell, enter),
            HandoffKind.Registry => ("HKLM", Registry, enter),
            HandoffKind.CommandPrompt => ("CMD", CommandPrompt, "& ($env:SystemRoot + '\\System32\\winrs.exe') $(if ($https) { '-r:https://' + $name + ':5986' } else { '-r:' + $name }) " + CommandPrompt),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        var open = psExec is null
            // HTTPS when something listens there, otherwise Windows' default listener.
            ? "$probe = [Net.Sockets.TcpClient]::new(); " +
              "try { $https = $probe.ConnectAsync($name, 5986).Wait(2000) } catch { $https = $false } finally { $probe.Dispose() }; " + winRm
            // PsExec answers 13 at once when the same computer was reached under another of its names moments ago. That
            // passes within some ten seconds, so one more try after a pause gets through.
            : "foreach ($wait in 0, 15) { if ($wait) { Write-Host " + Quote(retry) + " -ForegroundColor Yellow; Start-Sleep $wait }; $began = Get-Date; & " + Quote(psExec) + " -accepteula -nobanner ('\\\\' + $name) " + command +
              "; if ($LASTEXITCODE -ne 13 -or ((Get-Date) - $began).TotalSeconds -gt 5) { break } }";
        return string.Join("; ",
            "$name = " + Quote(name),
            "$host.UI.RawUI.WindowTitle = " + Quote(label + " · " + name),
            // This computer's own prompt appears only without a remote session. It must never take a command meant for the
            // target, so it says what happened, waits for Enter and closes the window.
            "function prompt { [Console]::TreatControlCAsInput = $true; Write-Host; Write-Host " + Quote(closed) +
                " -ForegroundColor Yellow; while ([Console]::ReadKey($true).Key -ne 'Enter') { }; [Environment]::Exit(0) }",
            open);
    }
}
