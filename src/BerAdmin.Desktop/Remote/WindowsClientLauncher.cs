using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using BerAdmin.Core;

namespace BerAdmin.Desktop;

/// <param name="signIn">Null for the current Windows user.</param>
/// <param name="psExec">What opens the command windows; without it they go through WinRM.</param>
/// <param name="https">Which port of WinRM answers there.</param>
internal sealed class WindowsClientLauncher(NetworkSignIn? signIn, string? psExec, bool https = false) : IClientLauncher, IDisposable
{
    /// <summary>What a window closed with the cross ends with.</summary>
    private const int Closed = unchecked((int)0xC000013A);
    private readonly Dictionary<string, Action> saved = [];
    private bool gone;

    /// <summary>For checks: goes the way that is left when a policy forbids this computer's PowerShell to everybody.</summary>
    internal bool WithoutPowerShell { get; init; }

    public async Task StartAsync(HandoffKind kind, InventoryEndpoint target, Action<string> later, CancellationToken cancellation)
    {
        try
        {
            if (Handoff.IsShell(kind)) { _ = WatchAsync(Shell(kind, target.Fqdn), kind, target.Fqdn, later); return; }
            var start = Client(kind, target.Fqdn);
            if (signIn is not null && kind == HandoffKind.Rdp) RemoteDesktop(start, target.Fqdn);
            else if (kind == HandoffKind.Registry) await RegistryAsync(start, target, cancellation);
            else LocalPolicy.Start(start, signIn).Dispose();
        }
        catch (CryptographicException e) { throw new RemoteFailure("AccountsUnreadable", e.HResult & 0xffff, e.Message); }
    }

    private async Task RegistryAsync(ProcessStartInfo start, InventoryEndpoint target, CancellationToken cancellation)
    {
        var shown = "";
        var here = false;
        // By name first. Should the directory lead that name to another computer, the window goes and the address decides.
        foreach (var names in new[] { await RemoteRegistry.NamesAsync(target, cancellation), [target.Address.ToString()] })
        {
            // Once its window is there it is connected to the end, also when the user goes to another page: half way it would
            // show this computer's registry.
            var process = LocalPolicy.Start(start, signIn, here);
            var connection = await RegistryEditor.ConnectAsync(process, names, CancellationToken.None);
            if (!connection.Started && signIn is not null && !here)
            {
                // Windows can forbid registry tools to a user, and Registry Editor itself says so. The account may use them.
                process.Dispose();
                here = true;
                try { process = LocalPolicy.Start(start, signIn, here); }
                catch (Exception e) when (e is Win32Exception or RemoteFailure) { throw new RemoteFailure("RegistryBlocked", 0, connection.Said); }
                connection = await RegistryEditor.ConnectAsync(process, names, CancellationToken.None);
            }
            using (process)
            {
                if (!connection.Started) throw new RemoteFailure("RegistryBlocked", 0, connection.Said);
                if (connection.Name is null) throw new RemoteFailure("RegistryNotConnected", 0, connection.Said);
                shown = connection.Shown;
                if (shown.Length == 0 || await RemoteRegistry.IsTargetAsync(target, shown, CancellationToken.None)) return;
                process.Kill();
            }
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

    /// <summary>
    /// The programs that hold a connection to the target, the better one first; no shell of this computer takes part. The
    /// second is for a computer whose policy forbids the first.
    /// </summary>
    private ProcessStartInfo[] Shells(HandoffKind kind, string name)
    {
        // A console program that an app without a console starts gets a window of its own.
        ProcessStartInfo Program(string path) => new(path) { UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory };
        if (psExec is not null)
        {
            var through = Program(psExec);
            through.Arguments = RemoteShell.ThroughPsExec(kind, name);
            return [through];
        }
        var remote = Program(CommandRunner.ProgramPath("winrs.exe"));
        remote.Arguments = RemoteShell.ThroughWinRm(kind, name, https);
        if (kind != HandoffKind.PowerShell || WithoutPowerShell) return [remote];
        var session = Program(CommandRunner.ProgramPath("powershell.exe"));
        session.Environment.Remove("PSModulePath");
        // The script is longer than the command line that Windows accepts together with an account.
        session.Environment["BERADMIN_RUN"] = RemoteShell.Session(name, https, App.Text("ShellClosed"));
        session.Arguments = "-NoLogo -NoProfile -NoExit -Command \". ([scriptblock]::Create($env:BERADMIN_RUN))\"";
        return [session, remote];
    }

    private Process Shell(HandoffKind kind, string name)
    {
        var programs = Shells(kind, name);
        try { return LocalPolicy.Start(programs[0], signIn); }
        catch (RemoteFailure e) when (e.Key == "LocalBlocked" && programs.Length > 1) { return LocalPolicy.Start(programs[1], signIn); }
    }

    /// <summary>The same connection for a window of BerAdmin. See <see cref="TerminalHost"/>.</summary>
    public async Task<ITerminal> TerminalAsync(HandoffKind kind, string name, int columns, int rows, CancellationToken cancellation)
    {
        RemoteFailure? blocked = null;
        try
        {
            foreach (var program in Shells(kind, name))
                // Where a policy forbids the program to the user who sits here, the account may still use it.
                foreach (var here in signIn is null ? new[] { false } : [false, true])
                    try { return await Terminal.OpenAsync(() => LocalPolicy.Start(TerminalHost.Start(program, columns, rows), signIn, here), cancellation); }
                    catch (Win32Exception e) when (LocalPolicy.Refuses(e)) { blocked ??= LocalPolicy.Failure(e, program.FileName); }
                    // The account cannot sign in here or cannot read the program. What the policy said is the reason then.
                    catch (Exception e) when (here && blocked is not null && (e is Win32Exception or RemoteFailure or TimeoutException)) { }
        }
        catch (CryptographicException e) { throw new RemoteFailure("AccountsUnreadable", e.HResult & 0xffff, e.Message); }
        catch (Win32Exception e) { throw new RemoteFailure("RemoteFailed", e.NativeErrorCode, e.Message); }
        throw blocked!;
    }

    /// <summary>
    /// The window goes together with the connection, and what it said about an error with it. So for the first minute, in
    /// which a connection fails if it does, BerAdmin waits for the end and says why.
    /// </summary>
    private async Task WatchAsync(Process process, HandoffKind kind, string name, Action<string> later)
    {
        for (var again = true; ; again = false)
        {
            var clock = Stopwatch.StartNew();
            int code;
            using (process)
            {
                await process.WaitForExitAsync();
                code = process.ExitCode;
            }
            if (gone || code is 0 or Closed || clock.Elapsed > TimeSpan.FromMinutes(1)) return;
            var pause = psExec is null || !again || clock.Elapsed > TimeSpan.FromSeconds(5) ? 0 : RemoteShell.Pause(code);
            if (pause == 0)
            {
                later(string.Format(App.Text("ShellEnded"), code, new Win32Exception(code).Message));
                return;
            }
            later(string.Format(App.Text("ShellRetry"), pause));
            await Task.Delay(TimeSpan.FromSeconds(pause));
            if (gone) return;
            try { process = Shell(kind, name); }
            catch (Exception e) when (e is Win32Exception or RemoteFailure or IOException or CryptographicException) { later(ConnectedComputerExtensions.Explain(e)); return; }
            later(App.Text("ClientStarted"));
        }
    }

    /// <summary>Remote Desktop asks Credential Manager; the entry goes as soon as its window closes.</summary>
    private void RemoteDesktop(ProcessStartInfo start, string name)
    {
        var target = "TERMSRV/" + name;
        lock (saved)
            if (!saved.ContainsKey(target)) saved[target] = signIn!.Save(target);
        start.UseShellExecute = false;
        start.Environment.Remove("__COMPAT_LAYER");
        Process process;
        // The entry belongs to the user who sits here, so the program has to be that user's as well.
        try { process = LocalPolicy.Start(start, null); }
        catch { Forget(target); throw; }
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
        gone = true;
        string[] targets;
        lock (saved) targets = [.. saved.Keys];
        foreach (var target in targets) Forget(target);
    }
}
