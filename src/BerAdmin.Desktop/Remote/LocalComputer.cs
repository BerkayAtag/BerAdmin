using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BerAdmin.Core;

namespace BerAdmin.Desktop;

/// <summary>
/// This computer, for the same windows that show a remote one. Everything is asked as the user who sits here and without
/// more rights than that user has; for the rest each window offers Windows' own tool, which can ask for an administrator.
/// </summary>
internal sealed class LocalComputer : IConnectedComputer
{
    private readonly CancellationTokenSource gone = new();
    private HealthSnapshot? snapshot;

    public InventoryEndpoint Endpoint { get; } = new(Environment.MachineName, IPAddress.Loopback);
    public string AccountName { get; } = Environment.UserDomainName + @"\" + Environment.UserName;
    public string Route => "";
    public bool IsHere => true;
    public HealthSnapshot Snapshot => snapshot ??= Collect();
    public Task<HealthSnapshot> RefreshAsync(CancellationToken cancellation) => Task.Run(() => snapshot = Collect(), cancellation);
    private static HealthSnapshot Collect()
    {
        try { return HealthCollector.Collect(); }
        // The windows need the name only.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return new(Environment.MachineName, "Windows", TimeSpan.Zero, 0, 0, [], false); }
    }
    public bool OffersSystem => false;
    public bool NeedsSystem { get; set; }

    public async Task<RemoteAnswer> RunAsync(string body, TimeSpan budget, CancellationToken cancellation, bool unicode, bool progress, IProgress<string>? live, bool system)
    {
        var raw = new StringBuilder();
        var shown = Stopwatch.StartNew();
        await ReadAsync(body, unicode, budget, line =>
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
        await ReadAsync(body, false, budget, one => { if (RemoteScript.IsEnd(one)) last = one; else if (one.Length > 0) line.Report(one); }, cancellation);
        return RemoteScript.Read(last);
    }

    private async Task ReadAsync(string body, bool unicode, TimeSpan budget, Action<string> line, CancellationToken cancellation)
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

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation, gone.Token);
        limit.CancelAfter(budget);
        Process process;
        try { process = Process.Start(start)!; }
        catch (Win32Exception e) when (LocalPolicy.Refuses(e)) { throw LocalPolicy.Failure(e, start.FileName); }
        catch (Win32Exception e) { throw new RemoteFailure("NativeFailed", e.NativeErrorCode, e.Message); }
        using (process)
            try
            {
                process.StandardInput.Close();
                var errors = process.StandardError.ReadToEndAsync(limit.Token);
                while (await process.StandardOutput.ReadLineAsync(limit.Token) is { } one) line(one);
                await process.WaitForExitAsync(limit.Token);
                await errors;
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested && !gone.IsCancellationRequested) { throw new TimeoutException(); }
            catch (OperationCanceledException) { throw new OperationCanceledException(cancellation); }
            finally
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception) { /* It has just ended. */ }
            }
    }

    public string Share(string place) => place;

    public async Task<T> FilesAsync<T>(Func<Action<Action>, T> work, CancellationToken cancellation)
    {
        try { return await Task.Run(() => work(one => one()), CancellationToken.None).WaitAsync(cancellation); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw RemoteComputer.FileFailure(e is UnauthorizedAccessException ? 5 : e.HResult & 0xffff, e.Message);
        }
    }

    public Task<T> NativeAsync<T>(Func<string?, T> work, CancellationToken cancellation) => Native.RunAsync(null, () => work(null), cancellation);

    // The windows for these are only offered for a remote computer.
    public Task<ITerminal> TerminalAsync(HandoffKind kind, int columns, int rows, CancellationToken cancellation) => throw new NotSupportedException();
    public Task OpenAsync(HandoffKind kind, Action<string> later, CancellationToken cancellation) => throw new NotSupportedException();
    public void HandSignIn(Action<string, string, string> to) { }

    public void Dispose() => gone.Cancel();
}
