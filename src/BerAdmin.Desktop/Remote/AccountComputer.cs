using System;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BerAdmin.Core;

namespace BerAdmin.Desktop;

/// <summary>This computer as the chosen account, whoever sits here. See <see cref="AccountHost"/>.</summary>
internal sealed class AccountComputer : HereComputer
{
    private readonly WireClient client;
    private readonly IHost host;
    private readonly INative native;

    private readonly object gate = new();
    // The other BerAdmin is needed by this computer itself and by each command line that is open.
    private int users = 1;
    private bool left;

    public override string AccountName { get; }
    public override string AccountId { get; }
    /// <summary>Whether the account has all rights here. SYSTEM's own is within reach only then.</summary>
    public bool IsAdministrator { get; }
    public override bool OffersSystem => IsAdministrator;

    private AccountComputer(string name, WireClient client)
    {
        (AccountName, this.client) = (name, client);
        (host, native) = (client.Make<IHost>(), client.Make<INative>());
        (AccountId, _, IsAdministrator) = host.Who();
    }

    /// <param name="window">The window of the user, to which Windows' prompt belongs.</param>
    /// <param name="step">Receives the key of the step that starts.</param>
    public static async Task<AccountComputer> ConnectAsync(AdminAccount account, Func<AdminAccount, string> password, IntPtr window, Action<string> step, CancellationToken cancellation)
    {
        var (domain, user) = account.SignIn(new(Environment.MachineName, System.Net.IPAddress.Loopback));
        WireClient client;
        try { client = await AccountHost.OpenAsync(new(domain, user, () => password(account)), window, step, cancellation); }
        catch (CryptographicException e) { throw new RemoteFailure("AccountsUnreadable", e.HResult & 0xffff, e.Message); }
        catch (Win32Exception e) { throw Failure(e); }
        try
        {
            step("StepRead");
            var computer = await Task.Run(() => new AccountComputer(account.Name, client), cancellation);
            await computer.RefreshAsync(cancellation);
            return computer;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    internal static RemoteFailure Failure(Win32Exception error)
    {
        if (LocalPolicy.Refuses(error)) return LocalPolicy.Failure(error, "BerAdmin.Desktop.exe");
        var failure = RemoteComputer.Failure(error.NativeErrorCode, error.Message, "");
        return failure.Key switch
        {
            "SignInWrong" or "SignInRestricted" => new("Here" + failure.Key["SignIn".Length..], failure.Code, failure.Message),
            "SignInDenied" or "RemoteFailed" => new(error.NativeErrorCode is 1056 or 1058 or 1062 ? "HereService" : "HereFailed", failure.Code, failure.Message),
            _ => failure
        };
    }

    /// <summary>A call that holds its thread until it is done, which can take long.</summary>
    private static Task Aside(Action work, CancellationToken cancellation) =>
        Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).WaitAsync(cancellation);

    private protected override Task ReadAsync(string body, bool unicode, bool system, Action<string> line, CancellationToken cancellation) =>
        Aside(() => host.Run(body, unicode, system, line, cancellation), cancellation);

    private protected override Task ReadScriptAsync(string script, int columns, Action<string> line, CancellationToken cancellation) =>
        Aside(() => host.RunScript(script, columns, line, cancellation), cancellation);

    private protected override async Task<HealthSnapshot> LookAsync(CancellationToken cancellation)
    {
        try { return HealthSnapshot.Parse((await RunAsync(HealthSnapshot.TargetBody, TimeSpan.FromMinutes(2), cancellation, false, false, null, false)).Text); }
        // A policy can forbid PowerShell to the account as well. What Windows tells everybody is enough here.
        catch (Exception e) when (e is RemoteFailure { Key: "LocalBlocked" } or FormatException or TimeoutException) { return await base.LookAsync(cancellation); }
    }

    public override Task<T> FilesAsync<T>(Func<IFiles, T> work, CancellationToken cancellation) => RemoteComputer.FilesAsync(client.Make<IFiles>, work, cancellation);
    public override Task<T> NativeAsync<T>(Func<INative, T> work, CancellationToken cancellation) => Native.RunAsync(null, () => work(native), cancellation);

    public override async Task<ITerminal> TerminalAsync(HandoffKind kind, int columns, int rows, CancellationToken cancellation)
    {
        lock (gate) users++;
        try
        {
            var terminal = await AccountTerminal.OpenAsync(client.Make<IShell>(), kind, columns, rows, cancellation);
            _ = terminal.Ended.ContinueWith(_ => Free(), TaskScheduler.Default);
            return terminal;
        }
        catch
        {
            Free();
            throw;
        }
    }

    public override Task OpenAsync(HandoffKind kind, Action<string> later, CancellationToken cancellation) => InFront(() => host.OpenShell(kind), cancellation);
    public override Task OpenAsync(LocalTool own, CancellationToken cancellation) => InFront(() => host.OpenTool(own.Id), cancellation);

    private static Task InFront(Action open, CancellationToken cancellation)
    {
        // Otherwise Windows puts the window of another program behind this one.
        AccountHost.AllowSetForegroundWindow(-1);
        return Task.Run(open, cancellation);
    }

    /// <summary>The other BerAdmin ends with the connection, or with the last command line that goes on in a window of its own.</summary>
    public override void Dispose()
    {
        if (left) return;
        left = true;
        base.Dispose();
        Free();
    }

    private void Free()
    {
        lock (gate) if (--users > 0) return;
        client.Dispose();
    }

    /// <summary>A command line that the other BerAdmin holds.</summary>
    private sealed class AccountTerminal(IShell shell) : ITerminal
    {
        private readonly CancellationTokenSource gone = new();
        private readonly TaskCompletionSource<int> ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly object gate = new();
        private readonly StringBuilder waiting = new();
        private Action<string>? listener;
        private Task told = Task.CompletedTask;

        public Task<int> Ended => ended.Task;

        public static async Task<AccountTerminal> OpenAsync(IShell shell, HandoffKind kind, int columns, int rows, CancellationToken cancellation)
        {
            var made = new AccountTerminal(shell);
            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _ = Task.Factory.StartNew(() =>
            {
                var code = 1;
                try { code = shell.Run(kind, columns, rows, _ => opened.TrySetResult(), made.Take, made.gone.Token); }
                catch (OperationCanceledException) { opened.TrySetCanceled(cancellation); }
                catch (Exception e) { opened.TrySetException(e); }
                opened.TrySetResult();
                made.ended.TrySetResult(code);
                shell.Dispose();
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            using (cancellation.Register(made.gone.Cancel)) await opened.Task;
            return made;
        }

        private void Take(string text)
        {
            lock (gate) { if (listener is null) waiting.Append(text); else listener(text); }
        }

        public void Listen(Action<string> output)
        {
            lock (gate)
            {
                listener = output;
                if (waiting.Length > 0) output(waiting.ToString());
                waiting.Clear();
            }
        }

        public void Send(string keys) => Tell(() => shell.Send(keys));
        public void Resize(int columns, int rows) => Tell(() => shell.Resize(columns, rows));

        /// <summary>One after the other, and none of them holds up the window.</summary>
        private void Tell(Action what)
        {
            lock (gate) told = told.ContinueWith(_ =>
            {
                try { what(); } catch (Exception e) when (e is WireEndedException or RemoteFailure) { /* It has just ended. */ }
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }

        public void Dispose() => gone.Cancel();
    }
}
