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
    public string Route => IsHere ? "" : "PsExec";
    /// <summary>Stands for the computer in front of the user, as a chosen account.</summary>
    public bool IsHere { get; init; }
    /// <summary>Windows' own tools that were opened as the account.</summary>
    internal List<string> Tools { get; } = [];
    public Task OpenAsync(LocalTool own, CancellationToken cancellation)
    {
        Tools.Add(own.Id);
        return Fail is null ? Task.CompletedTask : Task.FromException(Fail);
    }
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

    /// <summary>Scripts that this computer refuses, with what it says then.</summary>
    internal (string Part, RemoteAnswer Answer)? Refused { get; set; }
    /// <summary>The command lines that were opened.</summary>
    internal List<FakeTerminal> Terminals { get; } = [];
    /// <summary>How often something was asked through Windows' own interfaces.</summary>
    internal int Natives { get; private set; }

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
        if (Refused is { } refused && body.Contains(refused.Part)) return refused.Answer;
        if (body.Contains("Stop-Process")) return Protected || Guarded && !system ? new("Access is denied", TargetLists.EndRefused) : new("", 0);
        if (body.Contains("klist.exe") && Guarded && !system) return new("Error calling API LsaCallAuthenticationPackage", unchecked((int)0xC0000001));
        if (body.Contains("LogName = '")) return new(FakeAnswers.Events(body), 0);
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

    /// <summary>The scripts of the user that ran here, and how wide their tables were to be.</summary>
    internal List<(string Text, int Columns)> Scripts { get; } = [];

    /// <summary>Prints what <see cref="FakeAnswers.Printed"/> says, and "flood" more than anybody reads.</summary>
    public async Task<int> ScriptAsync(string script, int columns, Action<string> line, CancellationToken cancellation)
    {
        if (Disposed) throw new ObjectDisposedException(Name);
        Scripts.Add((script, columns));
        if (Fail is not null) throw Fail;
        // As on the real ones, the lines arrive on a thread of their own.
        await Task.Run(() => { foreach (var one in FakeAnswers.Printed(script)) line(one); }, cancellation);
        try { if (Hold is { } hold) await hold.Task.WaitAsync(cancellation); }
        catch (OperationCanceledException) { Canceled++; throw; }
        return script.Contains("exit 5") ? 5 : 0;
    }

    /// <summary>How many measurements are running.</summary>
    internal int Following { get; private set; }

    public string Share(string place) => Path.Combine(Drives, place[..1], place[3..]);

    public async Task<T> FilesAsync<T>(Func<IFiles, T> work, CancellationToken cancellation)
    {
        if (Disposed) throw new ObjectDisposedException(Name);
        if (Fail is not null) throw Fail;
        FileWorks++;
        try { return await Task.Run(() => { using var files = new OwnFiles(); return work(files); }, cancellation); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw RemoteComputer.FileFailure(e is UnauthorizedAccessException ? 5 : e.HResult & 0xffff, e.Message); }
    }

    /// <summary>The registry and the passwords of the machine on which the checks run stand for the computer's.</summary>
    public async Task<T> NativeAsync<T>(Func<INative, T> work, CancellationToken cancellation)
    {
        if (Disposed) throw new ObjectDisposedException(Name);
        if (Fail is not null) throw Fail;
        Natives++;
        return await Native.RunAsync(null, () => work(new OwnNative(null)), cancellation);
    }

    public Task<ITerminal> TerminalAsync(HandoffKind kind, int columns, int rows, CancellationToken cancellation)
    {
        if (Fail is not null) return Task.FromException<ITerminal>(Fail);
        var terminal = new FakeTerminal(kind, columns, rows);
        Terminals.Add(terminal);
        return Task.FromResult<ITerminal>(terminal);
    }

    /// <summary>What the Remote Desktop window was given to sign in with.</summary>
    internal int SignIns { get; private set; }
    internal (string Domain, string User, string Secret) SignIn { get; init; } = ("ATOLYE", "destek.admin", "not a password");
    public void HandSignIn(Action<string, string, string> to) { SignIns++; to(SignIn.Domain, SignIn.User, SignIn.Secret); }

    public void Dispose()
    {
        Disposed = true;
        if (Directory.Exists(Drives)) FileWork.Delete(Drives, CancellationToken.None);
    }
}

/// <summary>A command line that answers a few things the way a real one does, with the control sequences of a terminal.</summary>
internal sealed class FakeTerminal(HandoffKind kind, int columns, int rows) : ITerminal
{
    private readonly TaskCompletionSource<int> ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Action<string>? write;
    private string line = "";
    internal string Typed { get; private set; } = "";
    internal (int Columns, int Rows) Size { get; private set; } = (columns, rows);
    internal bool Closed { get; private set; }
    private string Prompt => kind == HandoffKind.PowerShell ? "[" + FakeComputer.Name + "]: PS C:\\> " : "[" + FakeComputer.Name + "] C:\\>";

    public Task<int> Ended => ended.Task;
    public void Listen(Action<string> output)
    {
        write = output;
        output("\x1b[2J\x1b[H" + (kind == HandoffKind.PowerShell ? "Windows PowerShell\r\nCopyright (C) Microsoft Corporation. All rights reserved.\r\n\r\n" : "Microsoft Windows [Version 10.0.26100.7462]\r\n(c) Microsoft Corporation. All rights reserved.\r\n\r\n") + Prompt);
    }

    public void Send(string keys)
    {
        Typed += keys;
        foreach (var key in keys)
            if (key != '\r') { line += key; write!(key.ToString()); }
            else
            {
                var command = line;
                line = "";
                if (command == "exit") { End(0); return; }
                write!("\r\n" + command switch
                {
                    "hostname" => FakeComputer.Name + "\r\n",
                    "Get-Service Spooler" => "\x1b[92m\r\nStatus   Name               DisplayName\r\n------   ----               -----------\x1b[0m\r\nRunning  Spooler            Print Spooler\r\n\r\n",
                    "bozuk" => "\x1b[91mbozuk : The term 'bozuk' is not recognized as the name of a cmdlet, function, script file, or operable program.\x1b[0m\r\n",
                    _ => ""
                } + Prompt);
            }
    }

    internal void End(int code) => ended.TrySetResult(code);
    public void Resize(int columns, int rows) => Size = (columns, rows);
    public void Dispose() { Closed = true; End(1); }
}
