using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BerAdmin.Core;
using Microsoft.Win32.SafeHandles;

namespace BerAdmin.Desktop;

/// <summary>
/// Works on the target through PsExec, or through WinRM where the administrative share is out of reach. With an account
/// chosen, every program that talks to the target is signed in as that account on the network.
/// </summary>
internal sealed class RemoteComputer : IConnectedComputer
{
    /// <summary>cmd.exe takes no longer line. Windows itself allows only 1024 characters with another account.</summary>
    internal const int LongestLine = 8100;
    private static readonly TimeSpan ReadBudget = TimeSpan.FromMinutes(2);

    private readonly NetworkSignIn? signIn;
    private readonly SafeAccessTokenHandle? token;
    private readonly string? psExec;
    private readonly bool https;
    private readonly WindowsClientLauncher launcher;
    private HealthSnapshot? snapshot;

    public InventoryEndpoint Endpoint { get; }
    public string AccountName { get; }
    public string Route => psExec is not null ? "PsExec" : "WinRM";
    public HealthSnapshot Snapshot => snapshot ?? throw new InvalidOperationException("Not connected yet.");

    private RemoteComputer(InventoryEndpoint endpoint, string accountName, NetworkSignIn? signIn, SafeAccessTokenHandle? token, string? psExec, bool https)
    {
        (Endpoint, AccountName, this.signIn, this.token, this.psExec, this.https) = (endpoint, accountName, signIn, token, psExec, https);
        launcher = new(signIn, psExec);
    }

    /// <param name="obtainPsExec">Finds or downloads PsExec, asking the user if needed; null when the user declines.</param>
    /// <param name="step">Receives the key of the step that starts.</param>
    public static async Task<RemoteComputer> ConnectAsync(string input, AdminAccount? account, Func<AdminAccount, string> password,
        Func<Task<string?>> obtainPsExec, Action<string> step, CancellationToken cancellation)
    {
        step("StepResolve");
        var endpoint = await TargetResolver.ResolveAsync(input, cancellation);
        var name = account?.Name ?? Environment.UserDomainName + @"\" + Environment.UserName;
        NetworkSignIn? signIn = null;
        SafeAccessTokenHandle? token = null;
        if (account is not null)
        {
            var (domain, user) = account.SignIn(endpoint);
            signIn = new(domain, user, () => password(account));
            try { token = signIn.Token(); }
            catch (CryptographicException e) { throw new RemoteFailure("AccountsUnreadable", e.HResult & 0xffff, e.Message); }
        }
        try
        {
            step("StepReach");
            var share = await LabAccess.CheckAsync(endpoint.Address.ToString(), true, cancellation);
            cancellation.ThrowIfCancellationRequested();
            RemoteFailure? first = null;
            if (share == ProbeState.Connected)
            {
                step("StepSignIn");
                // Before anything is downloaded or started: does the target take this account as an administrator?
                try { await FilesAsync(token, () => File.GetAttributes($@"\\{endpoint.Fqdn}\ADMIN$\Temp"), cancellation); }
                // A target can share files and still have no administrative share.
                catch (RemoteFailure e) when (!e.IsSignIn) { first = e; }
            }
            if (share == ProbeState.Connected && first is null)
            {
                step("PsExecWorking");
                var program = await obtainPsExec() ?? throw new RemoteFailure("PsExecMissing");
                cancellation.ThrowIfCancellationRequested();
                step("StepRead");
                try { return await ReadyAsync(new(endpoint, name, signIn, token, program, false), cancellation); }
                catch (RemoteFailure e) when (!e.IsSignIn) { first = e; }
            }
            step("StepWinRm");
            foreach (var (port, secure) in new[] { (5986, true), (5985, false) })
                if (await ListensAsync(endpoint, port, cancellation))
                    try { return await ReadyAsync(new(endpoint, name, signIn, token, null, secure), cancellation); }
                    catch (RemoteFailure e) { throw first ?? e; }
            throw first ?? new RemoteFailure("ConnectNoRoute", 0, App.Text(share.ToString()));
        }
        catch
        {
            token?.Dispose();
            throw;
        }
    }

    private static async Task<RemoteComputer> ReadyAsync(RemoteComputer computer, CancellationToken cancellation)
    {
        await computer.RefreshAsync(cancellation);
        return computer;
    }

    private static async Task<bool> ListensAsync(InventoryEndpoint endpoint, int port, CancellationToken cancellation)
    {
        using var client = new TcpClient(endpoint.Address.AddressFamily);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        budget.CancelAfter(TimeSpan.FromSeconds(3));
        try { await client.ConnectAsync(endpoint.Address, port, budget.Token); return true; }
        catch (Exception e) when (e is SocketException or OperationCanceledException && !cancellation.IsCancellationRequested) { return false; }
    }

    public async Task<HealthSnapshot> RefreshAsync(CancellationToken cancellation)
    {
        var answer = await RunAsync(HealthSnapshot.TargetBody, ReadBudget, cancellation);
        if (answer.Exit != 0) throw new RemoteFailure("ListFailed", answer.Exit ?? 0, answer.Text);
        try { return snapshot = HealthSnapshot.Parse(answer.Text); }
        catch (FormatException) { throw new RemoteFailure("ListUnread"); }
    }

    public async Task<RemoteAnswer> RunAsync(string body, TimeSpan budget, CancellationToken cancellation,
        bool unicode = false, bool progress = false, IProgress<string>? live = null)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(budget);
        try
        {
            await TargetResolver.VerifyAsync(Endpoint, limit.Token);
            return await Task.Run(() => psExec is not null ? OverPsExecAsync(body, unicode, progress, live, limit.Token)
                : OverWinRmAsync(body, unicode, progress, live, limit.Token), limit.Token);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { throw new TimeoutException(); }
    }

    public Task OpenAsync(HandoffKind kind, CancellationToken cancellation) => Handoff.RunAsync(Endpoint, kind, launcher, cancellation);

    private async Task<RemoteAnswer> OverPsExecAsync(string body, bool unicode, bool progress, IProgress<string>? live, CancellationToken cancellation)
    {
        var (answer, failure, begun) = await OnceOverPsExecAsync(body, unicode, progress, live, cancellation);
        if (failure is null) return answer;
        // PsExec can get in its own way for a moment: 13 when the same computer was reached under another of its names within
        // the last ten seconds, 6 and 1072 when its service there is just being removed after the use before. A second try
        // then gets through. A command that has begun is never run twice.
        var pause = failure.Code switch { 13 => 15, 6 or 1072 => 3, _ => 0 };
        if (begun || pause == 0) throw failure;
        await Task.Delay(TimeSpan.FromSeconds(pause), cancellation);
        (answer, failure, _) = await OnceOverPsExecAsync(body, unicode, progress, live, cancellation);
        return failure is null ? answer : throw failure;
    }

    /// <returns>With a failure, whether the command may have begun on the target.</returns>
    private async Task<(RemoteAnswer Answer, RemoteFailure? Failure, bool Begun)> OnceOverPsExecAsync(string body, bool unicode, bool progress, IProgress<string>? live, CancellationToken cancellation)
    {
        var file = $"BerAdmin-{Guid.NewGuid():N}.txt";
        var path = $@"\\{Endpoint.Fqdn}\ADMIN$\Temp\{file}";
        var script = RemoteScript.ToFile(body, file, unicode);
        await FilesAsync(token, () => { using var created = new FileStream(path, FileMode.CreateNew); return true; }, cancellation);
        var started = false;
        try
        {
            using var process = Start(PsExecStart(script, capture: true));
            started = true;
            process.StandardInput.Close();
            var output = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, cancellation);
            var errors = process.StandardError.ReadToEndAsync(cancellation);
            var finished = Task.WhenAll(output, errors, process.WaitForExitAsync(cancellation));
            try
            {
                while (live is not null && await Task.WhenAny(finished, Task.Delay(700, cancellation)) != finished)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (await PeekAsync(path, cancellation) is { Length: > 0 } soFar) live.Report(RemoteScript.Read(soFar, progress).Text);
                }
                await finished;
            }
            finally { Kill(process); }
            started = false;

            var answer = RemoteScript.Read(await FilesAsync(token, () => ReadShared(path), cancellation), progress);
            if (answer.Exit is not null) return (answer, null, true);
            var begun = !await FilesAsync(token, () => TakeUnused(path), cancellation);
            return (answer, Failure(process.ExitCode, await errors, answer.Text), begun);
        }
        finally
        {
            // The target carries on without PsExec, so whatever was given up is ended there as well. That also removes the file.
            if (started) Abandon(file);
            else
            {
                // A target that has just gone would hold this up until Windows gives up on it.
                using var brief = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                try { await FilesAsync(token, () => { File.Delete(path); return true; }, brief.Token); }
                catch (Exception e) when (e is RemoteFailure or OperationCanceledException) { /* No longer in reach. */ }
            }
        }
    }

    private void Abandon(string file)
    {
        try
        {
            using var process = Start(PsExecStart(RemoteScript.Stop(file), capture: false));
        }
        catch (RemoteFailure) { /* PsExec was removed or blocked meanwhile. */ }
    }

    private async Task<string?> PeekAsync(string path, CancellationToken cancellation)
    {
        try { return await FilesAsync(token, () => ReadShared(path), cancellation); }
        // Only a look in between; the answer itself is read at the end.
        catch (RemoteFailure) { return null; }
    }

    /// <summary>
    /// Removes the file if no command has opened it. A command holds it open from its first moment to its last, and one that
    /// arrives too late does nothing without it.
    /// </summary>
    private static bool TakeUnused(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            return file.Length == 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private ProcessStartInfo PsExecStart(string script, bool capture)
    {
        if (script.Contains('"')) throw new InvalidOperationException("A script for the target must not hold a double quote.");
        var line = $"\"{psExec}\" -accepteula -nobanner \\\\{Endpoint.Fqdn} powershell.exe -NoLogo -NoProfile -NonInteractive -InputFormat None -Command \"{script}\"";
        if (line.Length > LongestLine) throw new InvalidOperationException("The command is too long.");
        var start = new ProcessStartInfo { CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory };
        if (signIn is null)
        {
            start.FileName = psExec!;
            start.Arguments = line[(psExec!.Length + 3)..];
        }
        else
        {
            // cmd.exe takes the line out of a variable, because Windows accepts only a short one together with an account.
            start.FileName = CommandRunner.ProgramPath("cmd.exe");
            start.Arguments = "/d /s /c \"%BERADMIN_RUN%\"";
            start.Environment["BERADMIN_RUN"] = line;
        }
        if (capture) start.RedirectStandardInput = start.RedirectStandardOutput = start.RedirectStandardError = true;
        return start;
    }

    private async Task<RemoteAnswer> OverWinRmAsync(string body, bool unicode, bool progress, IProgress<string>? live, CancellationToken cancellation)
    {
        var start = new ProcessStartInfo(CommandRunner.ProgramPath("powershell.exe"))
        {
            CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        start.Environment.Remove("PSModulePath");
        start.Environment["BERADMIN_TARGET"] = Endpoint.Fqdn;
        start.Environment["BERADMIN_BODY"] = RemoteScript.ToOutput(body, unicode);
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command",
            "[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false); $ProgressPreference = 'SilentlyContinue'; try { " +
            "Invoke-Command -ComputerName $env:BERADMIN_TARGET -UseSSL:$" + (https ? "true" : "false") +
            " -SessionOption (New-PSSessionOption -OpenTimeout 20000) -ScriptBlock ([scriptblock]::Create($env:BERADMIN_BODY)) -ErrorAction Stop } " +
            "catch { [Console]::Error.WriteLine($_.Exception.Message); exit $(if ($_.Exception.ErrorCode) { 5 } else { 7 }) }" })
            start.ArgumentList.Add(argument);

        using var process = Start(start);
        process.StandardInput.Close();
        try
        {
            var errors = process.StandardError.ReadToEndAsync(cancellation);
            var raw = new StringBuilder();
            var shown = Stopwatch.StartNew();
            while (await process.StandardOutput.ReadLineAsync(cancellation) is { } line)
            {
                raw.Append(line).Append('\n');
                if (live is null || shown.ElapsedMilliseconds < 500) continue;
                live.Report(RemoteScript.Read(raw.ToString(), progress).Text);
                shown.Restart();
            }
            await process.WaitForExitAsync(cancellation);
            var answer = RemoteScript.Read(raw.ToString(), progress);
            return answer.Exit is not null ? answer : throw new RemoteFailure("WinRmFailed", process.ExitCode, (await errors).ReplaceLineEndings(" ").Trim());
        }
        finally { Kill(process); }
    }

    private Process Start(ProcessStartInfo start)
    {
        try
        {
            // Without this Windows would build a fresh environment for the other account.
            _ = start.Environment;
            signIn?.Apply(start);
            return Process.Start(start)!;
        }
        catch (Win32Exception e) { throw new RemoteFailure("RemoteFailed", e.NativeErrorCode, e.Message); }
        catch (CryptographicException e) { throw new RemoteFailure("AccountsUnreadable", e.HResult & 0xffff, e.Message); }
    }

    private static void Kill(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { /* It has just ended. */ }
    }

    /// <summary>File access on the target as the chosen account. A share that hangs does not hold up a cancellation.</summary>
    private static async Task<T> FilesAsync<T>(SafeAccessTokenHandle? token, Func<T> work, CancellationToken cancellation)
    {
        try { return await Task.Run(() => token is null ? work() : WindowsIdentity.RunImpersonated(token, work), CancellationToken.None).WaitAsync(cancellation); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Failure(e is UnauthorizedAccessException ? 5 : e.HResult & 0xffff, e.Message, ""); }
    }

    /// <summary>Windows' own error numbers, which PsExec hands on as its exit code.</summary>
    internal static RemoteFailure Failure(int code, string message, string printed)
    {
        // PsExec reports its steps here as well; what went wrong comes last.
        var lines = (printed + "\n" + message).Split('\r', '\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.EndsWith("...", StringComparison.Ordinal)).TakeLast(2);
        return new(code switch
        {
            5 => "SignInDenied",
            86 or 1326 or 2202 => "SignInWrong",
            1331 or 1793 => "SignInDisabled",
            1909 => "SignInLocked",
            1330 or 1907 => "SignInExpired",
            1327 or 1328 or 1329 or 1385 => "SignInRestricted",
            1311 or 1355 => "SignInNoServer",
            1219 => "SignInConflict",
            _ => "RemoteFailed"
        }, code, string.Join(" ", lines));
    }

    public void Dispose()
    {
        launcher.Dispose();
        token?.Dispose();
    }
}
