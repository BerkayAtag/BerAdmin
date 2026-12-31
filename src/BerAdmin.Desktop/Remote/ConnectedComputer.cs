using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BerAdmin.Core;

namespace BerAdmin.Desktop;

/// <param name="key">The localized message. {0} is the Windows error, {1} what Windows or PsExec said about it.</param>
internal sealed class RemoteFailure(string key, int code = 0, string detail = "") : Exception(detail)
{
    public string Key { get; } = key;
    public int Code { get; } = code;
    /// <summary>The account or its rights are the problem, so another way in would end the same.</summary>
    public bool IsSignIn => Key.StartsWith("SignIn", StringComparison.Ordinal);
    public string Text => string.Format(App.Text(Key), Code, Message).Trim();
}

/// <summary>A computer the user has connected to. Everything the pages offer goes through here.</summary>
internal interface IConnectedComputer : IDisposable
{
    InventoryEndpoint Endpoint { get; }
    /// <summary>The name of the chosen account, or the Windows user when none was chosen.</summary>
    string AccountName { get; }
    /// <summary>PsExec or WinRM; empty for this computer.</summary>
    string Route { get; }
    /// <summary>This very computer. Windows' own tools are then opened for itself, see <see cref="OpenAsync(LocalTool, CancellationToken)"/>.</summary>
    bool IsHere => false;
    /// <summary>The number under which Windows knows the account that works here. Null on another computer.</summary>
    string? AccountId => null;
    HealthSnapshot Snapshot { get; }

    Task<HealthSnapshot> RefreshAsync(CancellationToken cancellation);

    /// <summary>Whether a script can also run as the target's own SYSTEM account, which an administrator may use through PsExec.</summary>
    bool OffersSystem { get; }
    /// <summary>Set once it turns out that the account may not reach into other people's processes on this target.</summary>
    bool NeedsSystem { get; set; }

    /// <summary>Runs a fixed script there and hands over what it has printed so far while it runs.</summary>
    /// <param name="system">As SYSTEM instead of the account. See <see cref="OffersSystem"/>.</param>
    /// <exception cref="TimeoutException"/>
    /// <exception cref="RemoteFailure"/>
    /// <exception cref="InventoryNameException"/>
    Task<RemoteAnswer> RunAsync(string body, TimeSpan budget, CancellationToken cancellation,
        bool unicode = false, bool progress = false, IProgress<string>? live = null, bool system = false);

    /// <summary>Runs a fixed script that goes on printing and hands over each line as soon as it has arrived.</summary>
    Task<RemoteAnswer> FollowAsync(string body, TimeSpan budget, IProgress<string> line, CancellationToken cancellation);

    /// <summary>Runs a script that the user has written, as the account and for as long as it takes. See <see cref="UserScript"/>.</summary>
    /// <param name="columns">How wide its tables get.</param>
    /// <param name="line">Receives each line as soon as it has arrived, on any thread.</param>
    /// <returns>The exit code.</returns>
    Task<int> ScriptAsync(string script, int columns, Action<string> line, CancellationToken cancellation);

    /// <summary>The path under which this computer reaches a place on the target's drives. See <see cref="RemotePath"/>.</summary>
    string Share(string place);

    /// <summary>Works with files on another thread, as the Windows user of this computer.</summary>
    /// <param name="work">Gets the files of the computer, as the chosen account reaches them.</param>
    Task<T> FilesAsync<T>(Func<IFiles, T> work, CancellationToken cancellation);

    /// <summary>Works through one of Windows' own interfaces that reach another computer, on another thread and as the chosen account.</summary>
    Task<T> NativeAsync<T>(Func<INative, T> work, CancellationToken cancellation);

    /// <summary>Opens a command line on the computer, for a window of BerAdmin.</summary>
    Task<ITerminal> TerminalAsync(HandoffKind kind, int columns, int rows, CancellationToken cancellation);

    /// <summary>Hands domain, user and password to a control that signs in by itself. Without a chosen account nothing is handed over.</summary>
    void HandSignIn(Action<string, string, string> to);

    /// <summary>Opens a Windows client or command window for the computer.</summary>
    /// <param name="later">Hears why a command window closed again, or that it is tried once more.</param>
    Task OpenAsync(HandoffKind kind, Action<string> later, CancellationToken cancellation);

    /// <summary>Opens one of Windows' own tools for this computer, as the account. Only for <see cref="IsHere"/>.</summary>
    /// <exception cref="System.ComponentModel.Win32Exception"/>
    Task OpenAsync(LocalTool own, CancellationToken cancellation) => throw new NotSupportedException();
}

internal static class ConnectedComputerExtensions
{
    /// <summary>
    /// Reads a list as the account. Where Windows does not show the account whose processes are running, the list of
    /// processes is read once more as SYSTEM, from then on right away.
    /// </summary>
    public static async Task<Listing> ReadAsync(this IConnectedComputer computer, TargetList list, CancellationToken cancellation)
    {
        var processes = list == TargetLists.Processes && computer.OffersSystem;
        var read = await computer.ReadAsync(list, processes && computer.NeedsSystem, cancellation);
        if (!processes || computer.NeedsSystem || !TargetLists.OwnersMissing(read)) return read;
        try
        {
            var whole = await computer.ReadAsync(list, true, cancellation);
            if (TargetLists.OwnersMissing(whole)) return read;
            computer.NeedsSystem = true;
            return whole;
        }
        catch (Exception e) when (e is RemoteFailure or TimeoutException or FormatException) { return read; }
    }

    /// <summary>Ends processes of one program on the target: as the account, and as SYSTEM where Windows does not let the account.</summary>
    /// <returns>Null when they are gone, otherwise why not.</returns>
    public static async Task<string?> EndAsync(this IConnectedComputer computer, IReadOnlyList<int> ids, string name, CancellationToken cancellation)
    {
        var body = TargetLists.EndProcess(ids, name);
        var system = computer.OffersSystem && computer.NeedsSystem;
        var answer = await computer.RunAsync(body, TimeSpan.FromMinutes(1), cancellation, system: system);
        if (answer.Exit == TargetLists.EndRefused && !system && computer.OffersSystem)
        {
            answer = await computer.RunAsync(body, TimeSpan.FromMinutes(1), cancellation, system: true);
            computer.NeedsSystem = answer.Exit == 0;
        }
        return answer.Exit switch { 0 => null, TargetLists.EndRefused => string.Format(App.Text("EndRefused"), answer.Text), _ => answer.Text };
    }

    /// <summary>Runs a ready command as the account. What is SYSTEM's own is asked as SYSTEM where the account does not get it.</summary>
    public static async Task<RemoteAnswer> RunAsync(this IConnectedComputer computer, ReadyCommand command, TimeSpan budget, IProgress<string>? live, CancellationToken cancellation)
    {
        var answer = await computer.RunAsync(command.TargetBody, budget, cancellation, command.PrintsUnicode, command.ShowsProgress, live);
        return answer.Exit == 0 || !command.ReadsSystemsOwn || !computer.OffersSystem ? answer
            : await computer.RunAsync(command.TargetBody, budget, cancellation, command.PrintsUnicode, command.ShowsProgress, live, system: true);
    }

    private static async Task<Listing> ReadAsync(this IConnectedComputer computer, TargetList list, bool system, CancellationToken cancellation)
    {
        var answer = await computer.RunAsync(list.Body, TimeSpan.FromMinutes(3), cancellation, system: system);
        if (answer.Exit != 0) throw new RemoteFailure("ListFailed", answer.Exit ?? 0, answer.Text);
        return await Task.Run(() => list.Parse(answer.Text), cancellation);
    }

    /// <summary>Whether a connection, a setting or Windows itself failed, and not BerAdmin.</summary>
    public static bool IsExpected(Exception error) => error is RemoteFailure or InventoryNameException or TimeoutException or FormatException or System.IO.IOException;

    /// <summary>What to tell the user about a failure, whatever went wrong.</summary>
    public static string Explain(Exception error) => error switch
    {
        RemoteFailure failure => failure.Text,
        InventoryNameException name => App.Text(name.Key),
        TimeoutException => App.Text("RemoteTimeout"),
        FormatException => App.Text("ListUnread"),
        WireEndedException => App.Text("HereGone"),
        _ => string.Format(App.Text("RemoteFailed"), error.HResult & 0xffff, error.Message)
    };
}
