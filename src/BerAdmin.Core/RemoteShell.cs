namespace BerAdmin.Core;

/// <summary>
/// The window in which an administrator types commands for the target: Windows' own Enter-PSSession or winrs, signed in
/// with the current Windows identity. BerAdmin neither sees nor stores what is typed there.
/// </summary>
public static class RemoteShell
{
    /// <param name="closed">Shown when the session has ended or never opened.</param>
    public static string Script(HandoffKind kind, string name, string closed)
    {
        static string Quote(string value) => "'" + value.Replace("'", "''") + "'";
        var (label, open) = kind switch
        {
            HandoffKind.PowerShell => ("PowerShell", "Enter-PSSession -ComputerName $name -UseSSL:$https"),
            HandoffKind.CommandPrompt => ("CMD", "& \"$env:SystemRoot\\System32\\winrs.exe\" $(if ($https) { \"-r:https://${name}:5986\" } else { \"-r:$name\" }) cmd.exe /k 'prompt [%COMPUTERNAME%] $P$G'"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        return string.Join("; ",
            "$name = " + Quote(name),
            "$host.UI.RawUI.WindowTitle = " + Quote(label + " · " + name),
            // This computer's own prompt appears only without a remote session. It must never take a command meant for the
            // target, so it says what happened, waits for Enter and closes the window.
            "function prompt { [Console]::TreatControlCAsInput = $true; Write-Host; Write-Host " + Quote(closed) +
                " -ForegroundColor Yellow; while ([Console]::ReadKey($true).Key -ne 'Enter') { }; [Environment]::Exit(0) }",
            // The same order as the inventory: HTTPS when something listens there, otherwise Windows' default listener.
            "$probe = [Net.Sockets.TcpClient]::new()",
            "try { $https = $probe.ConnectAsync($name, 5986).Wait(2000) } catch { $https = $false } finally { $probe.Dispose() }",
            open);
    }
}
