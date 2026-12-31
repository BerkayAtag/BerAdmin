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
    public bool OffersSystem => psExec is not null;
    public bool NeedsSystem { get; set; }
    public HealthSnapshot Snapshot => snapshot ?? throw new InvalidOperationException("Not connected yet.");

    private RemoteComputer(InventoryEndpoint endpoint, string accountName, NetworkSignIn? signIn, SafeAccessTokenHandle? token, string? psExec, bool https)
    {
        (Endpoint, AccountName, this.signIn, this.token, this.psExec, this.https) = (endpoint, accountName, signIn, token, psExec, https);
        launcher = new(signIn, psExec, https);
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
                try { await ReachAsync(token, () => File.GetAttributes($@"\\{endpoint.Fqdn}\ADMIN$\Temp"), cancellation); }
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

    public Task<RemoteAnswer> RunAsync(string body, TimeSpan budget, CancellationToken cancellation,
        bool unicode = false, bool progress = false, IProgress<string>? live = null, bool system = false)
    {
        if (system && !OffersSystem) throw new InvalidOperationException("Only PsExec can do that.");
        if (live is null) return SendAsync(body, unicode, progress, null, budget, cancellation, system);
        var raw = new StringBuilder();
        var shown = Stopwatch.StartNew();
        return SendAsync(body, unicode, progress, next =>
        {
            raw.Append(next);
            if (shown.ElapsedMilliseconds < 500) return;
            live.Report(RemoteScript.Read(raw.ToString(), progress).Text);
            shown.Restart();
        }, budget, cancellation, system);
    }

    public Task<RemoteAnswer> FollowAsync(string body, TimeSpan budget, IProgress<string> line, CancellationToken cancellation)
    {
        var rest = "";
        return SendAsync(body, false, false, next =>
        {
            var lines = (rest + next).Split('\n');
            // The last one may still be on its way.
            rest = lines[^1];
            foreach (var one in lines[..^1].Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0 && !RemoteScript.IsEnd(l))) line.Report(one);
        }, budget, cancellation);
    }

    public async Task<int> ScriptAsync(string script, int columns, Action<string> line, CancellationToken cancellation)
    {
        // One that was given up may still say something until it has ended.
        var feed = new ScriptFeed(one => { if (!cancellation.IsCancellationRequested) line(one); });
        await SendAsync(new(file => UserScript.ToFile(script, file, columns), () => UserScript.ToHost(script, columns)) { Script = script, Feed = feed }, feed.Take, Timeout.InfiniteTimeSpan, cancellation);
        return feed.Exit!.Value;
    }

    private Task<RemoteAnswer> SendAsync(string body, bool unicode, bool progress, Action<string>? feed, TimeSpan budget, CancellationToken cancellation, bool system = false) =>
        SendAsync(new(file => RemoteScript.ToFile(body, file, unicode), () => RemoteScript.ToOutput(body, unicode)) { Progress = progress, System = system }, feed, budget, cancellation);

    /// <summary>What is to run on the target.</summary>
    /// <param name="ToFile">With its answer in this file.</param>
    /// <param name="ToOutput">With its answer through WinRM.</param>
    private sealed record Order(Func<string, string> ToFile, Func<string> ToOutput)
    {
        public bool Progress { get; init; }
        public bool System { get; init; }
        /// <summary>The user's own script, which <see cref="ToFile"/> and <see cref="ToOutput"/> only run.</summary>
        public string? Script { get; init; }
        /// <summary>Takes the whole answer of such a script, which can be too long to be kept here as well.</summary>
        public ScriptFeed? Feed { get; init; }
    }

    /// <param name="feed">Receives the answer piece by piece while the script runs.</param>
    private async Task<RemoteAnswer> SendAsync(Order order, Action<string>? feed, TimeSpan budget, CancellationToken cancellation)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(budget);
        try
        {
            await TargetResolver.VerifyAsync(Endpoint, limit.Token);
            Task<RemoteAnswer> Go() => psExec is not null ? OverPsExecAsync(order, feed, limit.Token) : OverWinRmAsync(order, feed, limit.Token);
            return await Unfinished.Run(Go);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { throw new TimeoutException(); }
    }

    public async Task<T> NativeAsync<T>(Func<INative, T> work, CancellationToken cancellation)
    {
        await TargetResolver.VerifyAsync(Endpoint, cancellation);
        return await Native.RunAsync(token, () => work(new OwnNative(Endpoint.Fqdn)), cancellation);
    }

    public async Task<ITerminal> TerminalAsync(HandoffKind kind, int columns, int rows, CancellationToken cancellation)
    {
        await TargetResolver.VerifyAsync(Endpoint, cancellation);
        return await launcher.TerminalAsync(kind, Endpoint.Fqdn, columns, rows, cancellation);
    }

    public void HandSignIn(Action<string, string, string> to)
    {
        try { signIn?.Hand(to); }
        catch (CryptographicException e) { throw new RemoteFailure("AccountsUnreadable", e.HResult & 0xffff, e.Message); }
    }

    public async Task OpenAsync(HandoffKind kind, Action<string> later, CancellationToken cancellation)
    {
        if (kind == HandoffKind.Registry)
        {
            var answer = await RunAsync(RemoteRegistry.Start, ReadBudget, cancellation);
            if (answer.Exit != 0) throw new RemoteFailure("RegistryServiceFailed", answer.Exit ?? 0, answer.Text);
        }
        await Handoff.RunAsync(Endpoint, kind, launcher, cancellation, later: later);
    }

    private async Task<RemoteAnswer> OverPsExecAsync(Order order, Action<string>? feed, CancellationToken cancellation)
    {
        // Several windows can ask at the same time, and each of them can meet the end of another one's work.
        for (var tries = 1; ; tries++)
        {
            var (answer, failure, begun) = await OnceOverPsExecAsync(order, feed, cancellation);
            if (failure is null) return answer;
            // A command that has begun is never run twice.
            var pause = RemoteShell.Pause(failure.Code, tries);
            if (begun || pause == 0) throw failure;
            await Task.Delay(TimeSpan.FromSeconds(pause) + TimeSpan.FromMilliseconds(Random.Shared.Next(700)), cancellation);
        }
    }

    /// <returns>With a failure, whether the command may have begun on the target.</returns>
    private async Task<(RemoteAnswer Answer, RemoteFailure? Failure, bool Begun)> OnceOverPsExecAsync(Order order, Action<string>? feed, CancellationToken cancellation)
    {
        var file = $"BerAdmin-{Guid.NewGuid():N}.txt";
        var path = $@"\\{Endpoint.Fqdn}\ADMIN$\Temp\{file}";
        var script = order.ToFile(file);
        var input = Path.Combine(Path.GetDirectoryName(path)!, UserScript.Input(file));
        await ReachAsync(token, () => { using var created = new FileStream(path, FileMode.CreateNew); return true; }, cancellation);
        var started = false;
        try
        {
            if (order.Script is { } own) await ReachAsync(token, () => { using var created = new FileStream(input, FileMode.CreateNew); created.Write(Encoding.UTF8.GetBytes(own)); return true; }, cancellation);
            using var process = Start(PsExecStart(script, capture: true, order.System));
            started = true;
            process.StandardInput.Close();
            var output = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, cancellation);
            var errors = process.StandardError.ReadToEndAsync(cancellation);
            var finished = Task.WhenAll(output, errors, process.WaitForExitAsync(cancellation));
            var tail = new Tail(path, order.Feed is null ? long.MaxValue : UserScript.MostThere);
            try
            {
                while (feed is not null && await Task.WhenAny(finished, Task.Delay(700, cancellation)) != finished)
                {
                    cancellation.ThrowIfCancellationRequested();
                    // Only a look in between; the answer itself is read at the end.
                    try { if (await ReachAsync(token, tail.Read, cancellation) is { Length: > 0 } next) feed(next); }
                    catch (RemoteFailure) { /* Not in reach for a moment. */ }
                    if (tail.IsFull) throw new RemoteFailure("ScriptTooMuch");
                }
                await finished;
            }
            finally { Kill(process); }
            started = false;

            RemoteAnswer answer;
            if (order.Feed is { } whole)
            {
                whole.Take(await ReachAsync(token, tail.Read, cancellation));
                if (tail.IsFull) throw new RemoteFailure("ScriptTooMuch");
                answer = new("", whole.Exit);
            }
            else answer = RemoteScript.Read(await ReachAsync(token, () => new Tail(path).Read(), cancellation), order.Progress);
            if (answer.Exit is not null) return (answer, null, true);
            var begun = !await ReachAsync(token, () => TakeUnused(path), cancellation);
            return (answer, Failure(process.ExitCode, await errors, answer.Text), begun);
        }
        finally
        {
            // The target carries on without PsExec, so whatever was given up is ended there as well. That also removes the file.
            if (started) Abandon(file, order.System);
            else
            {
                // A target that has just gone would hold this up until Windows gives up on it.
                using var brief = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                try { await ReachAsync(token, () => { File.Delete(path); if (order.Script is not null) File.Delete(input); return true; }, brief.Token); }
                catch (Exception e) when (e is RemoteFailure or OperationCanceledException) { /* No longer in reach. */ }
            }
        }
    }

    /// <param name="system">Only SYSTEM may end what runs as SYSTEM.</param>
    private void Abandon(string file, bool system)
    {
        try
        {
            using var process = Start(PsExecStart(RemoteScript.Stop(file), capture: false, system));
        }
        catch (RemoteFailure) { /* PsExec was removed or blocked meanwhile. */ }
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

    /// <summary>Reads a file that is still growing, each time only what has been added.</summary>
    /// <param name="most">Where it stops reading.</param>
    internal sealed class Tail(string path, long most = long.MaxValue)
    {
        // A letter can be cut in two between one look and the next; the decoder keeps the first half.
        private readonly Decoder decoder = Encoding.UTF8.GetDecoder();
        private long at;
        public bool IsFull => at >= most;

        public string Read()
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            stream.Position = at;
            var text = new StringBuilder();
            var bytes = new byte[64 * 1024];
            var letters = new char[Encoding.UTF8.GetMaxCharCount(bytes.Length)];
            for (int count; !IsFull && (count = stream.Read(bytes)) > 0; at += count) text.Append(letters, 0, decoder.GetChars(bytes, 0, count, letters, 0));
            return text.ToString();
        }
    }

    private ProcessStartInfo PsExecStart(string script, bool capture, bool system)
    {
        if (script.Contains('"')) throw new InvalidOperationException("A script for the target must not hold a double quote.");
        var line = $"\"{psExec}\" -accepteula -nobanner {(system ? "-s " : "")}\\\\{Endpoint.Fqdn} powershell.exe -NoLogo -NoProfile -NonInteractive -InputFormat None -Command \"{script}\"";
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

    private async Task<RemoteAnswer> OverWinRmAsync(Order order, Action<string>? feed, CancellationToken cancellation)
    {
        using var script = order.Script is { } own ? new HandedScript(own) : null;
        var process = Start(WinRmStart(RemoteRunner.Say + order.ToOutput(), script));
        var runner = new TaskCompletionSource<RemoteRunner>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            process.StandardInput.Close();
            var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
            var raw = new StringBuilder();
            // This goes on when nobody wants to hear the rest any more: the target may still have to say where it runs.
            async Task ListenAsync()
            {
                while (await process.StandardOutput.ReadLineAsync(CancellationToken.None) is { } line)
                {
                    if (!runner.Task.IsCompleted && RemoteRunner.Read(line) is { } there) { runner.SetResult(there); continue; }
                    if (cancellation.IsCancellationRequested) continue;
                    if (order.Feed is null) raw.Append(line).Append('\n');
                    feed?.Invoke(line + "\n");
                }
            }
            await ListenAsync().WaitAsync(cancellation);
            await process.WaitForExitAsync(cancellation);
            // It may have ended by itself in the same moment, and then nobody has read how.
            cancellation.ThrowIfCancellationRequested();
            var answer = order.Feed is { } whole ? new("", whole.Exit) : RemoteScript.Read(raw.ToString(), order.Progress);
            return answer.Exit is not null ? answer : throw new RemoteFailure("WinRmFailed", process.ExitCode, (await errors).ReplaceLineEndings(" ").Trim());
        }
        finally
        {
            if (process.HasExited) process.Dispose();
            else _ = Unfinished.Run(() => AbandonAsync(process, runner.Task));
        }
    }

    /// <summary>Ends what was given up. WinRM lets it go on, whether anybody listens or not.</summary>
    /// <param name="process">The one that listens.</param>
    /// <param name="runner">The one that does the work.</param>
    private async Task<bool> AbandonAsync(Process process, Task<RemoteRunner> runner)
    {
        using (process)
        {
            // Until then it is still on its way, and would begin after all.
            await Task.WhenAny(runner, process.WaitForExitAsync(), Task.Delay(TimeSpan.FromSeconds(30)));
            Kill(process);
        }
        if (!runner.IsCompletedSuccessfully) return false;
        try
        {
            using var stop = Start(WinRmStart((await runner).Stop(), null));
            stop.StandardInput.Close();
            return true;
        }
        catch (RemoteFailure) { return false; /* PowerShell was forbidden meanwhile. */ }
    }

    private ProcessStartInfo WinRmStart(string body, HandedScript? script)
    {
        var start = new ProcessStartInfo(CommandRunner.ProgramPath("powershell.exe"))
        {
            CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        start.Environment.Remove("PSModulePath");
        start.Environment["BERADMIN_TARGET"] = Endpoint.Fqdn;
        start.Environment["BERADMIN_BODY"] = body;
        script?.Name(start);
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command",
            "[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false); $ProgressPreference = 'SilentlyContinue'; try { " +
            "Invoke-Command -ComputerName $env:BERADMIN_TARGET -UseSSL:$" + (https ? "true" : "false") +
            " -SessionOption (New-PSSessionOption -OpenTimeout 20000) -ScriptBlock ([scriptblock]::Create($env:BERADMIN_BODY))" + (script is null ? "" : " -ArgumentList ([IO.File]::ReadAllText($env:BERADMIN_SCRIPT))") + " -ErrorAction Stop } " +
            "catch { [Console]::Error.WriteLine($_.Exception.Message); exit $(if ($_.Exception.ErrorCode) { 5 } else { 7 }) }" })
            start.ArgumentList.Add(argument);
        return start;
    }

    private Process Start(ProcessStartInfo start)
    {
        // Hidden helpers stay the user's own: a policy that forbids them is said, not gone around.
        try
        {
            // Without this Windows would build a fresh environment for the other account.
            _ = start.Environment;
            signIn?.Apply(start);
            return Process.Start(start)!;
        }
        catch (Win32Exception e) when (LocalPolicy.Refuses(e)) { throw LocalPolicy.Failure(e, start.FileName); }
        catch (Win32Exception e) { throw new RemoteFailure("RemoteFailed", e.NativeErrorCode, e.Message); }
        catch (CryptographicException e) { throw new RemoteFailure("AccountsUnreadable", e.HResult & 0xffff, e.Message); }
    }

    private static void Kill(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { /* It has just ended. */ }
    }

    public string Share(string place) => RemotePath.Share(Endpoint.Fqdn, place);

    public async Task<T> FilesAsync<T>(Func<IFiles, T> work, CancellationToken cancellation)
    {
        await TargetResolver.VerifyAsync(Endpoint, cancellation);
        return await FilesAsync(() => new OwnFiles(token is null ? null : one => WindowsIdentity.RunImpersonated(token, one)), work, cancellation);
    }

    /// <summary>Works with files on another thread and says what Windows' errors mean.</summary>
    internal static async Task<T> FilesAsync<T>(Func<IFiles> open, Func<IFiles, T> work, CancellationToken cancellation)
    {
        var running = Task.Run(() => { using var files = open(); return work(files); }, CancellationToken.None);
        try { return await running.WaitAsync(cancellation); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // A copy that was stopped still takes back its half file; a share that hangs is not waited for.
            await Task.WhenAny(running, Task.Delay(TimeSpan.FromSeconds(3), CancellationToken.None));
            throw;
        }
        catch (Exception e) when (e is IOException and not WireEndedException or UnauthorizedAccessException or NotSupportedException)
        {
            throw FileFailure(e is UnauthorizedAccessException ? 5 : e.HResult & 0xffff, e.Message);
        }
    }

    /// <summary>Says what Windows' error means for a file or folder.</summary>
    internal static RemoteFailure FileFailure(int code, string message)
    {
        var key = code switch
        {
            5 or 19 => "FileDenied",
            2 or 3 => "FileMissing",
            32 or 33 => "FileInUse",
            39 or 112 => "FileNoSpace",
            80 or 183 => "FileExists",
            51 or 53 or 55 or 59 or 64 or 67 or 121 or 1231 or 1232 => "FileNoShare",
            _ => ""
        };
        if (key.Length > 0) return new(key, code, message);
        var failure = Failure(code, message, "");
        return failure.IsSignIn ? failure : new("FileFailed", code, message);
    }

    /// <summary>File access on the target as the chosen account. A share that hangs does not hold up a cancellation.</summary>
    private static async Task<T> ReachAsync<T>(SafeAccessTokenHandle? token, Func<T> work, CancellationToken cancellation)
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
