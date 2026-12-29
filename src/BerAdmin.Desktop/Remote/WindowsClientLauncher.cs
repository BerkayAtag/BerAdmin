using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using BerAdmin.Core;

namespace BerAdmin.Desktop;

/// <param name="signIn">Null for the current Windows user.</param>
/// <param name="psExec">What opens the command windows; without it they go through WinRM.</param>
internal sealed class WindowsClientLauncher(NetworkSignIn? signIn, string? psExec) : IClientLauncher, IDisposable
{
    private readonly Dictionary<string, Action> saved = [];

    public async Task StartAsync(HandoffKind kind, InventoryEndpoint target, CancellationToken cancellation)
    {
        var start = Handoff.IsShell(kind) ? Shell(kind, target.Fqdn) : Client(kind, target.Fqdn);
        if (signIn is not null && kind == HandoffKind.Rdp) { RemoteDesktop(start, target.Fqdn); return; }
        if (signIn is not null) signIn.Apply(start);
        if (kind == HandoffKind.Registry) { await RegistryAsync(start, target, cancellation); return; }
        using var process = Process.Start(start) ?? throw new IOException("Windows client startup failed.");
    }

    private static async Task RegistryAsync(ProcessStartInfo start, InventoryEndpoint target, CancellationToken cancellation)
    {
        var shown = "";
        // By name first. Should the directory lead that name to another computer, the window goes and the address decides.
        foreach (var names in new[] { await RemoteRegistry.NamesAsync(target, cancellation), [target.Address.ToString()] })
        {
            using var process = Process.Start(start) ?? throw new IOException("Windows client startup failed.");
            // Once its window is there it is connected to the end, also when the user goes to another page: half way it would
            // show this computer's registry.
            var connection = await RegistryEditor.ConnectAsync(process, names, CancellationToken.None);
            if (!connection.Started) throw new RemoteFailure("RegistryBlocked", 0, connection.Said);
            if (connection.Name is null) throw new RemoteFailure("RegistryNotConnected", 0, connection.Said);
            shown = connection.Shown;
            if (shown.Length == 0 || await RemoteRegistry.IsTargetAsync(target, shown, CancellationToken.None)) return;
            process.Kill();
        }
        throw new RemoteFailure("RegistryOther", 0, shown);
    }

    internal ProcessStartInfo Client(HandoffKind kind, string name)
    {
        var console = kind switch
        {
            HandoffKind.ComputerManagement => "compmgmt.msc",
            HandoffKind.ServiceConsole => "services.msc",
            HandoffKind.EventViewer => "eventvwr.msc",
            HandoffKind.LocalUsers => "lusrmgr.msc",
            HandoffKind.GroupPolicy => "gpedit.msc",
            _ => null
        };
        var start = new ProcessStartInfo(kind switch
        {
            HandoffKind.Registry => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "regedit.exe"),
            HandoffKind.Rdp => Path.Combine(Environment.SystemDirectory, "mstsc.exe"),
            HandoffKind.SystemInformation => Path.Combine(Environment.SystemDirectory, "msinfo32.exe"),
            HandoffKind.RemoteAssistance => Path.Combine(Environment.SystemDirectory, "msra.exe"),
            _ when console is not null => Path.Combine(Environment.SystemDirectory, "mmc.exe"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        })
        {
            // Through the shell, so Windows can show its own UAC prompt. The snap-ins and, on Windows 11, Remote Assistance
            // ask for elevation and do not start without it.
            UseShellExecute = signIn is null && kind != HandoffKind.Registry, WorkingDirectory = Environment.SystemDirectory
        };
        if (console is not null) start.ArgumentList.Add(Path.Combine(Environment.SystemDirectory, console));
        foreach (var argument in Handoff.Arguments(kind, name)) start.ArgumentList.Add(argument);
        // With an account the rights that matter are those on the target. Here the console needs none, so Windows is told
        // to start it without the prompt that asks for an administrator of this computer. Registry Editor always starts that
        // way: Windows lets no program reach into the window of an elevated one, and it has to be connected.
        if (signIn is not null || kind == HandoffKind.Registry) start.Environment["__COMPAT_LAYER"] = "RunAsInvoker";
        return start;
    }

    internal ProcessStartInfo Shell(HandoffKind kind, string name)
    {
        var script = RemoteShell.Script(kind, name, App.Text("ShellClosed"), psExec, App.Text("ShellRetry"));
        var start = new ProcessStartInfo(CommandRunner.ProgramPath("powershell.exe"))
        {
            // Both ways give the window a console of its own.
            UseShellExecute = signIn is null, WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        if (signIn is not null)
        {
            // The script is longer than the command line that Windows accepts together with an account.
            start.Environment.Remove("PSModulePath");
            start.Environment["BERADMIN_RUN"] = script;
            script = ". ([scriptblock]::Create($env:BERADMIN_RUN))";
        }
        foreach (var option in new[] { "-NoLogo", "-NoProfile", "-NoExit", "-Command", script }) start.ArgumentList.Add(option);
        return start;
    }

    /// <summary>Remote Desktop asks Credential Manager; the entry goes as soon as its window closes.</summary>
    private void RemoteDesktop(ProcessStartInfo start, string name)
    {
        var target = "TERMSRV/" + name;
        lock (saved)
            if (!saved.ContainsKey(target)) saved[target] = signIn!.Save(target);
        start.UseShellExecute = false;
        start.Environment.Remove("__COMPAT_LAYER");
        var process = Process.Start(start) ?? throw new IOException("Windows client startup failed.");
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => { Forget(target); process.Dispose(); };
    }

    private void Forget(string target)
    {
        lock (saved)
            if (saved.Remove(target, out var takeBack)) takeBack();
    }

    public void Dispose()
    {
        string[] targets;
        lock (saved) targets = [.. saved.Keys];
        foreach (var target in targets) Forget(target);
    }
}
