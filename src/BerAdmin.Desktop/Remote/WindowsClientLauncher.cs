using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using BerAdmin.Core;

namespace BerAdmin.Desktop;

/// <param name="signIn">Null for the current Windows user.</param>
/// <param name="psExec">What opens the command windows; without it they go through WinRM.</param>
internal sealed class WindowsClientLauncher(NetworkSignIn? signIn, string? psExec) : IClientLauncher, IDisposable
{
    private readonly HashSet<string> shares = [];
    private readonly Dictionary<string, SavedCredential?> saved = [];

    public void Start(HandoffKind kind, InventoryEndpoint target)
    {
        var start = Handoff.IsShell(kind) ? Shell(kind, target.Fqdn) : Client(kind, target.Fqdn);
        if (signIn is not null && kind is HandoffKind.ShareC or HandoffKind.ShareD) { Share(kind, target); return; }
        if (signIn is not null && kind == HandoffKind.Rdp) { RemoteDesktop(start, target.Fqdn); return; }
        if (signIn is not null) signIn.Apply(start);
        using var process = Process.Start(start) ?? throw new IOException("Windows client startup failed.");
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
            HandoffKind.ShareC or HandoffKind.ShareD => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
            HandoffKind.Rdp => Path.Combine(Environment.SystemDirectory, "mstsc.exe"),
            HandoffKind.SystemInformation => Path.Combine(Environment.SystemDirectory, "msinfo32.exe"),
            HandoffKind.RemoteAssistance => Path.Combine(Environment.SystemDirectory, "msra.exe"),
            _ when console is not null => Path.Combine(Environment.SystemDirectory, "mmc.exe"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        })
        {
            // Through the shell, so Windows can show its own UAC prompt. The snap-ins and, on Windows 11, Remote Assistance
            // ask for elevation and do not start without it.
            UseShellExecute = signIn is null, WorkingDirectory = Environment.SystemDirectory
        };
        if (console is not null) start.ArgumentList.Add(Path.Combine(Environment.SystemDirectory, console));
        foreach (var argument in Handoff.Arguments(kind, name)) start.ArgumentList.Add(argument);
        // With an account the rights that matter are those on the target. Here the console needs none, so Windows is told
        // to start it without the prompt that asks for an administrator of this computer.
        if (signIn is not null) start.Environment["__COMPAT_LAYER"] = "RunAsInvoker";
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

    private void Share(HandoffKind kind, InventoryEndpoint target)
    {
        var name = target.Fqdn;
        var share = Handoff.Arguments(kind, name)[0];
        var code = shares.Contains(share) ? 0 : signIn!.Connect(share);
        // Windows allows one account per computer name. The address counts as another name, so a mapped drive of the
        // current user stays as it is.
        if (code == 1219 && name != target.Address.ToString() && target.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            name = target.Address.ToString();
            share = Handoff.Arguments(kind, name)[0];
            code = shares.Contains(share) ? 0 : signIn!.Connect(share);
        }
        if (code is 53 or 67) throw new RemoteFailure("ShareMissing", code, share);
        if (code != 0) throw RemoteComputer.Failure(code, new System.ComponentModel.Win32Exception(code).Message, "");
        shares.Add(share);
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), [share]) { UseShellExecute = true });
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
            if (saved.Remove(target, out var before)) NetworkSignIn.Forget(target, before);
    }

    public void Dispose()
    {
        foreach (var share in shares) NetworkSignIn.Disconnect(share);
        shares.Clear();
        string[] targets;
        lock (saved) targets = [.. saved.Keys];
        foreach (var target in targets) Forget(target);
    }
}
