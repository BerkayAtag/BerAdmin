using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BerAdmin.Core;

namespace BerAdmin.Desktop;

/// <summary>This very computer, for the same pages and panes that show a remote one. No network and no PsExec take part.</summary>
internal abstract class HereComputer : IConnectedComputer
{
    private readonly CancellationTokenSource gone = new();
    private HealthSnapshot? snapshot;

    public InventoryEndpoint Endpoint { get; } = new(Environment.MachineName, IPAddress.Loopback);
    public abstract string AccountName { get; }
    public abstract string AccountId { get; }
    public string Route => "";
    public bool IsHere => true;
    public HealthSnapshot Snapshot => snapshot ??= Collect();
    public async Task<HealthSnapshot> RefreshAsync(CancellationToken cancellation) => snapshot = await LookAsync(cancellation);
    private protected virtual Task<HealthSnapshot> LookAsync(CancellationToken cancellation) => Task.Run(Collect, cancellation);
    private protected static HealthSnapshot Collect()
    {
        try { return HealthCollector.Collect(); }
        // The panes need the name only.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return new(Environment.MachineName, "Windows", TimeSpan.Zero, 0, 0, [], false); }
    }
    public abstract bool OffersSystem { get; }
    public bool NeedsSystem { get; set; }

    /// <param name="line">Receives each line as soon as it is printed. See <see cref="RemoteScript"/>.</param>
    private protected abstract Task ReadAsync(string body, bool unicode, bool system, Action<string> line, CancellationToken cancellation);

    private async Task ReadAsync(string body, bool unicode, bool system, TimeSpan budget, Action<string> line, CancellationToken cancellation)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation, gone.Token);
        limit.CancelAfter(budget);
        try { await ReadAsync(body, unicode, system, line, limit.Token); }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested && !gone.IsCancellationRequested) { throw new TimeoutException(); }
        catch (OperationCanceledException) { throw new OperationCanceledException(cancellation); }
    }

    public async Task<RemoteAnswer> RunAsync(string body, TimeSpan budget, CancellationToken cancellation, bool unicode, bool progress, IProgress<string>? live, bool system)
    {
        if (system && !OffersSystem) throw new InvalidOperationException("Only an administrator can do that.");
        var raw = new StringBuilder();
        var shown = Stopwatch.StartNew();
        await ReadAsync(body, unicode, system, budget, line =>
        {
            raw.Append(line).Append('\n');
            if (live is null || shown.ElapsedMilliseconds < 500) return;
            live.Report(RemoteScript.Read(raw.ToString(), progress).Text);
            shown.Restart();
        }, cancellation);
        var answer = RemoteScript.Read(raw.ToString(), progress);
        return answer.Exit is null ? throw new RemoteFailure("ListUnread") : answer;
    }

    public async Task<RemoteAnswer> FollowAsync(string body, TimeSpan budget, IProgress<string> line, CancellationToken cancellation)
    {
        var last = "";
        await ReadAsync(body, false, false, budget, one => { if (RemoteScript.IsEnd(one)) last = one; else if (one.Length > 0) line.Report(one); }, cancellation);
        return RemoteScript.Read(last);
    }

    public string Share(string place) => place;
    public abstract Task<T> FilesAsync<T>(Func<IFiles, T> work, CancellationToken cancellation);
    public abstract Task<T> NativeAsync<T>(Func<INative, T> work, CancellationToken cancellation);
    public abstract Task<ITerminal> TerminalAsync(HandoffKind kind, int columns, int rows, CancellationToken cancellation);
    public abstract Task OpenAsync(HandoffKind kind, Action<string> later, CancellationToken cancellation);
    public abstract Task OpenAsync(LocalTool own, CancellationToken cancellation);
    // Nobody connects to the desktop in front of which they sit.
    public void HandSignIn(Action<string, string, string> to) { }

    public virtual void Dispose() => gone.Cancel();
}

/// <summary>
/// As the user who sits here and without more rights than that user has; for the rest each pane offers Windows' own tool,
/// which can ask for an administrator.
/// </summary>
internal sealed class LocalComputer : HereComputer
{
    public override string AccountName { get; } = Environment.UserDomainName + @"\" + Environment.UserName;
    public override string AccountId { get; } = Self();
    public override bool OffersSystem => false;

    private static string Self()
    {
        using var me = WindowsIdentity.GetCurrent();
        return me.User!.Value;
    }

    private protected override Task ReadAsync(string body, bool unicode, bool system, Action<string> line, CancellationToken cancellation) => LocalScript.RunAsync(body, unicode, line, cancellation);
    public override Task<T> FilesAsync<T>(Func<IFiles, T> work, CancellationToken cancellation) => RemoteComputer.FilesAsync(() => new OwnFiles(), work, cancellation);
    public override Task<T> NativeAsync<T>(Func<INative, T> work, CancellationToken cancellation) => Native.RunAsync(null, () => work(new OwnNative(null)), cancellation);
    public override async Task<ITerminal> TerminalAsync(HandoffKind kind, int columns, int rows, CancellationToken cancellation) => await LocalShell.OpenAsync(kind, columns, rows, cancellation);
    public override Task OpenAsync(HandoffKind kind, Action<string> later, CancellationToken cancellation) => Task.Run(() => LocalShell.Open(kind), cancellation);
    public override Task OpenAsync(LocalTool own, CancellationToken cancellation)
    {
        CommandRunner.Open(own);
        return Task.CompletedTask;
    }
}

/// <summary>Runs a script on this computer, as the user of this program.</summary>
internal static class LocalScript
{
    public static async Task RunAsync(string body, bool unicode, Action<string> line, CancellationToken cancellation)
    {
        var start = new ProcessStartInfo(CommandRunner.ProgramPath("powershell.exe"))
        {
            CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        start.Environment.Remove("PSModulePath");
        start.Environment["BERADMIN_BODY"] = RemoteScript.ToOutput(body, unicode);
        // What a program prints is read in one encoding and handed on in another, so the pipe is written directly.
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command",
            RemoteScript.Modules(body) + "$out = New-Object IO.StreamWriter([Console]::OpenStandardOutput(), (New-Object Text.UTF8Encoding($false))); $out.AutoFlush = $true; " +
            "& ([scriptblock]::Create($env:BERADMIN_BODY)) | ForEach-Object { $out.WriteLine([string]$_) }" }) start.ArgumentList.Add(argument);

        Process process;
        try { process = Process.Start(start)!; }
        catch (Win32Exception e) when (LocalPolicy.Refuses(e)) { throw LocalPolicy.Failure(e, start.FileName); }
        catch (Win32Exception e) { throw new RemoteFailure("NativeFailed", e.NativeErrorCode, e.Message); }
        using (process)
            try
            {
                process.StandardInput.Close();
                var errors = process.StandardError.ReadToEndAsync(cancellation);
                while (await process.StandardOutput.ReadLineAsync(cancellation) is { } one) line(one);
                await process.WaitForExitAsync(cancellation);
                await errors;
            }
            finally
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception) { /* It has just ended. */ }
            }
    }
}

/// <summary>PowerShell or CMD of this computer, as the user of this program.</summary>
internal static class LocalShell
{
    private static ProcessStartInfo Program(HandoffKind kind) => kind switch
    {
        HandoffKind.PowerShell => new(CommandRunner.ProgramPath("powershell.exe"), "-NoLogo") { WorkingDirectory = Environment.SystemDirectory },
        HandoffKind.CommandPrompt => new(CommandRunner.ProgramPath("cmd.exe")) { WorkingDirectory = Environment.SystemDirectory },
        _ => throw new NotSupportedException(kind.ToString())
    };

    /// <summary>For a pane. See <see cref="TerminalHost"/>.</summary>
    public static async Task<Terminal> OpenAsync(HandoffKind kind, int columns, int rows, CancellationToken cancellation)
    {
        var program = Program(kind);
        try { return await Terminal.OpenAsync(() => Process.Start(TerminalHost.Start(program, columns, rows))!, cancellation); }
        catch (Win32Exception e) when (LocalPolicy.Refuses(e)) { throw LocalPolicy.Failure(e, program.FileName); }
        catch (Win32Exception e) { throw new RemoteFailure("NativeFailed", e.NativeErrorCode, e.Message); }
    }

    /// <summary>In a window of Windows.</summary>
    public static void Open(HandoffKind kind)
    {
        var program = Program(kind);
        program.UseShellExecute = true;
        try { Process.Start(program)?.Dispose(); }
        catch (Win32Exception e) when (LocalPolicy.Refuses(e)) { throw LocalPolicy.Failure(e, program.FileName); }
    }
}
