using System;
using System.Diagnostics;
using System.IO;
using BerAdmin.Core;

namespace BerAdmin.Desktop;

/// <param name="shellClosed">What a remote command window says once it has no session.</param>
/// <param name="psExec">What opens the remote command windows; without it they go through WinRM.</param>
/// <param name="shellRetry">What such a window says before its second attempt.</param>
internal sealed class WindowsClientLauncher(string shellClosed, string? psExec = null, string shellRetry = "") : IClientLauncher
{
    public void Start(HandoffKind kind, string argument)
    {
        var executable = kind switch
        {
            HandoffKind.ShareC or HandoffKind.ShareD =>
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
            HandoffKind.Rdp => Path.Combine(Environment.SystemDirectory, "mstsc.exe"),
            HandoffKind.ComputerManagement or HandoffKind.ServiceConsole or HandoffKind.EventViewer =>
                Path.Combine(Environment.SystemDirectory, "mmc.exe"),
            HandoffKind.RemoteAssistance => Path.Combine(Environment.SystemDirectory, "msra.exe"),
            HandoffKind.PowerShell or HandoffKind.CommandPrompt => CommandRunner.ProgramPath("powershell.exe"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        var console = kind switch
        {
            HandoffKind.ComputerManagement => "compmgmt.msc",
            HandoffKind.ServiceConsole => "services.msc",
            HandoffKind.EventViewer => "eventvwr.msc",
            _ => null
        };
        // Through the shell, so Windows can show its own UAC prompt. The snap-ins and, on Windows 11, Remote Assistance ask
        // for elevation and do not start without it.
        var start = new ProcessStartInfo(executable) { UseShellExecute = true };
        if (console is not null) start.ArgumentList.Add(Path.Combine(Environment.SystemDirectory, console));
        // Remote Assistance takes the offer switch first and then the computer name.
        if (kind == HandoffKind.RemoteAssistance) start.ArgumentList.Add("/offerra");
        if (kind is HandoffKind.PowerShell or HandoffKind.CommandPrompt)
        {
            foreach (var option in new[] { "-NoLogo", "-NoProfile", "-NoExit", "-Command" }) start.ArgumentList.Add(option);
            argument = RemoteShell.Script(kind, argument, shellClosed, psExec, shellRetry);
        }
        start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Windows client startup failed.");
    }
}
