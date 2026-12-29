// A connected computer that exists only here, so that every page can be drawn and pressed without a network.
using System.IO;
using System.Net;
using BerAdmin.Core;
using BerAdmin.Desktop;

internal sealed class FakeComputer : IConnectedComputer
{
    internal const string Name = "PC-0427";
    private static readonly HealthSnapshot State = new(Name, "Microsoft Windows 11 Pro 24H2 (26100)", new TimeSpan(23, 4, 0, 0),
        17_179_869_184, 6_227_702_579, [new("C:", 511_101_108_224, 41_875_931_136), new("D:", 1_000_202_039_296, 612_032_839_680)], true,
        @"ATOLYE\ayse.yilmaz", "Dell Inc. · Latitude 5450 · 7QK2M14");

    public InventoryEndpoint Endpoint { get; init; } = new("pc-0427.atolye.example", IPAddress.Parse("10.20.4.27"));
    public string AccountName { get; init; } = "Atölye yönetici";
    public string Route => "PsExec";
    public HealthSnapshot Snapshot => State;

    internal List<string> Bodies { get; } = [];
    internal List<HandoffKind> Opened { get; } = [];
    /// <summary>What the last window that was opened may still say.</summary>
    internal Action<string>? Later { get; private set; }
    public bool OffersSystem { get; init; } = true;
    public bool NeedsSystem { get; set; }
    /// <summary>The scripts that ran as SYSTEM.</summary>
    internal List<string> SystemBodies { get; } = [];
    /// <summary>The company has taken the right to reach into other people's processes away from administrators.</summary>
    internal bool Guarded { get; set; }
    /// <summary>The process protects itself against everybody.</summary>
    internal bool Protected { get; set; }
    internal bool Disposed { get; private set; }
    /// <summary>Set to hold answers back until it completes.</summary>
    internal TaskCompletionSource? Hold { get; set; }
    internal Exception? Fail { get; set; }
    internal int Canceled { get; private set; }
    /// <summary>The computer's drives, each a folder here.</summary>
    internal string Drives { get; } = FakeAnswers.Drives();
    /// <summary>Everything that was done with files, on the target and around it.</summary>
    internal int FileWorks { get; private set; }

    public Task<HealthSnapshot> RefreshAsync(CancellationToken cancellation) => Task.FromResult(State with { RebootPending = false });

    public Task OpenAsync(HandoffKind kind, Action<string> later, CancellationToken cancellation)
    {
        Opened.Add(kind);
        Later = later;
        return Fail is null ? Task.CompletedTask : Task.FromException(Fail);
    }

    public async Task<RemoteAnswer> RunAsync(string body, TimeSpan budget, CancellationToken cancellation, bool unicode, bool progress, IProgress<string>? live, bool system)
    {
        if (Disposed) throw new ObjectDisposedException(Name);
        Bodies.Add(body);
        if (system) SystemBodies.Add(body);
        live?.Report("half of the answer");
        try { if (Hold is { } hold) await hold.Task.WaitAsync(cancellation); }
        catch (OperationCanceledException) { Canceled++; throw; }
        await Task.Delay(50, cancellation);
        if (Fail is not null) throw Fail;
        if (body.Contains("Stop-Process")) return Protected || Guarded && !system ? new("Access is denied", TargetLists.EndRefused) : new("", 0);
        if (body.Contains("klist.exe") && Guarded && !system) return new("Error calling API LsaCallAuthenticationPackage", unchecked((int)0xC0000001));
        return new(TargetLists.All.FirstOrDefault(l => l.Body == body) is { } list ? FakeAnswers.Of(list, Guarded && !system)
            : body == Toolbox.Command("IpConfig").TargetBody ? FakeAnswers.Network : "Command output of " + Name, 0);
    }

    /// <summary>The counters of a computer that has something to do, five minutes of them at once and then one every second.</summary>
    public async Task<RemoteAnswer> FollowAsync(string body, TimeSpan budget, IProgress<string> line, CancellationToken cancellation)
    {
        if (Disposed) throw new ObjectDisposedException(Name);
        Bodies.Add(body);
        Following++;
        try
        {
            for (var look = 0; ; look++)
            {
                if (Fail is not null) throw Fail;
                line.Report(FakeAnswers.Counters(look));
                if (look >= 150) await Task.Delay(1000, cancellation);
            }
        }
        finally { Following--; }
    }

    /// <summary>How many measurements are running.</summary>
    internal int Following { get; private set; }

    public string Share(string place) => Path.Combine(Drives, place[..1], place[3..]);

    public async Task<T> FilesAsync<T>(Func<Action<Action>, T> work, CancellationToken cancellation)
    {
        if (Disposed) throw new ObjectDisposedException(Name);
        if (Fail is not null) throw Fail;
        FileWorks++;
        try { return await Task.Run(() => work(one => one()), cancellation); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw RemoteComputer.FileFailure(e is UnauthorizedAccessException ? 5 : e.HResult & 0xffff, e.Message); }
    }

    public void Dispose()
    {
        Disposed = true;
        if (Directory.Exists(Drives)) FileWork.Delete(Drives, CancellationToken.None);
    }
}
