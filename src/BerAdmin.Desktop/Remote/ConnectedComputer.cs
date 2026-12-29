using System;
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
    /// <summary>PsExec or WinRM.</summary>
    string Route { get; }
    HealthSnapshot Snapshot { get; }

    Task<HealthSnapshot> RefreshAsync(CancellationToken cancellation);

    /// <summary>Runs a fixed script there and hands over what it has printed so far while it runs.</summary>
    /// <exception cref="TimeoutException"/>
    /// <exception cref="RemoteFailure"/>
    /// <exception cref="InventoryNameException"/>
    Task<RemoteAnswer> RunAsync(string body, TimeSpan budget, CancellationToken cancellation,
        bool unicode = false, bool progress = false, IProgress<string>? live = null);

    /// <summary>Runs a fixed script that goes on printing and hands over each line as soon as it has arrived.</summary>
    Task<RemoteAnswer> FollowAsync(string body, TimeSpan budget, IProgress<string> line, CancellationToken cancellation);

    /// <summary>The path under which this computer reaches a place on the target's drives. See <see cref="RemotePath"/>.</summary>
    string Share(string place);

    /// <summary>Works with files on another thread, as the Windows user of this computer.</summary>
    /// <param name="work">What it does through the delegate it is given is done as the chosen account.</param>
    Task<T> FilesAsync<T>(Func<Action<Action>, T> work, CancellationToken cancellation);

    /// <summary>Opens a Windows client or command window for the computer.</summary>
    Task OpenAsync(HandoffKind kind, CancellationToken cancellation);
}

internal static class ConnectedComputerExtensions
{
    public static async Task<Listing> ReadAsync(this IConnectedComputer computer, TargetList list, CancellationToken cancellation)
    {
        var answer = await computer.RunAsync(list.Body, TimeSpan.FromMinutes(3), cancellation);
        if (answer.Exit != 0) throw new RemoteFailure("ListFailed", answer.Exit ?? 0, answer.Text);
        return await Task.Run(() => list.Parse(answer.Text), cancellation);
    }

    /// <summary>File work that touches the target only.</summary>
    public static Task<T> FilesAsync<T>(this IConnectedComputer computer, Func<T> work, CancellationToken cancellation) => computer.FilesAsync(there =>
    {
        T result = default!;
        there(() => result = work());
        return result;
    }, cancellation);

    /// <summary>What to tell the user about a failure, whatever went wrong.</summary>
    public static string Explain(Exception error) => error switch
    {
        RemoteFailure failure => failure.Text,
        InventoryNameException name => App.Text(name.Key),
        TimeoutException => App.Text("RemoteTimeout"),
        FormatException => App.Text("ListUnread"),
        _ => string.Format(App.Text("RemoteFailed"), error.HResult & 0xffff, error.Message)
    };
}
