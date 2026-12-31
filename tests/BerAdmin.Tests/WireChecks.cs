using System.Collections.Concurrent;
using System.IO.Pipes;
using BerAdmin.Core;

/// <summary>Calls that go from one program to another, here from one end of a pipe to the other.</summary>
internal static class WireChecks
{
    public sealed record Thing(string Name, byte[] Data, DateTime At, long? Size);

    public interface IDesk
    {
        int Add(int a, int b);
        Thing[] Turn(Thing[] things);
        string? Nothing(string? value);
        void Count(int to, Action<int> each, IProgress<string>? also, CancellationToken cancellation);
        void Fail(string kind);
        void Wait(CancellationToken cancellation);
    }

    private sealed class Desk : IDesk
    {
        internal static readonly ConcurrentQueue<string> Seen = new();
        public int Add(int a, int b) => a + b;
        public Thing[] Turn(Thing[] things) => [.. things.Reverse()];
        public string? Nothing(string? value) => value;
        public void Count(int to, Action<int> each, IProgress<string>? also, CancellationToken cancellation)
        {
            for (var i = 1; i <= to; i++) { cancellation.ThrowIfCancellationRequested(); each(i); also?.Report("ğ" + i); }
            Seen.Enqueue("counted");
        }
        public void Fail(string kind) => throw (kind switch { "io" => new IOException("taken", unchecked((int)0x80070020)), _ => new InvalidOperationException("odd") });
        public void Wait(CancellationToken cancellation)
        {
            Seen.Enqueue("waiting");
            cancellation.WaitHandle.WaitOne();
            Seen.Enqueue("released");
            cancellation.ThrowIfCancellationRequested();
        }
    }

    private static (WireClient Client, Task Serving, Stream Far) Open()
    {
        var name = "beradmin-checks-" + Guid.NewGuid().ToString("N");
        var here = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var there = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        there.Connect(5000);
        here.WaitForConnection();
        var serving = Task.Factory.StartNew(() => Wire.Serve(there, new Dictionary<Type, Func<object>> { [typeof(IDesk)] = () => new Desk(), [typeof(IFiles)] = () => new OwnFiles() },
            e => new(e is IOException ? "io" : "other", e.HResult, e.Message)), TaskCreationOptions.LongRunning);
        return (new(here, f => f.Kind == "io" ? new IOException(f.Message, f.Code) : new NotSupportedException(f.Message)), serving, there);
    }

    private static bool Within(Func<bool> done, int seconds = 10) => SpinWait.SpinUntil(done, TimeSpan.FromSeconds(seconds));

    internal static void Run(Action<string, bool> check)
    {
        ThreadPool.SetMinThreads(32, 32);
        var (client, serving, _) = Open();
        var desk = client.Make<IDesk>();
        check("a call goes over and its result comes back", desk.Add(2, 3) == 5);
        var at = new DateTime(2026, 12, 31, 7, 8, 9, DateTimeKind.Local);
        var turned = desk.Turn([new("ğüşıöç İ", [1, 2, 255], at, null), new("b", [], at.ToUniversalTime(), 7)]);
        check("records go over whole", turned is [{ Name: "b", Size: 7, Data.Length: 0 }, { Name: "ğüşıöç İ", Size: null }] && turned[1].Data.SequenceEqual(new byte[] { 1, 2, 255 }) && turned[1].At == at && turned[0].At.Kind == DateTimeKind.Utc);
        check("nothing stays nothing", desk.Nothing(null) is null && desk.Nothing("") == "");

        var (numbers, words) = (new List<int>(), new List<string>());
        desk.Count(500, numbers.Add, new Steps<string>(words.Add), default);
        check("callbacks come in order and before the end", numbers.SequenceEqual(Enumerable.Range(1, 500)) && words is [.., "ğ500"] && words.Count == 500);
        desk.Count(3, numbers.Add, null, default);
        check("a callback can be missing", numbers.Count == 503);

        Exception? Caught(Action what) { try { what(); return null; } catch (Exception e) { return e; } }
        check("a failure comes back with its number", Caught(() => desk.Fail("io")) is IOException { Message: "taken" } io && (io.HResult & 0xffff) == 32);
        check("so does one that nobody expects", Caught(() => desk.Fail("x")) is NotSupportedException { Message: "odd" });

        using (var stop = new CancellationTokenSource())
        {
            Desk.Seen.Clear();
            var waiting = Task.Run(() => Caught(() => desk.Wait(stop.Token)));
            check("a call goes on", Within(() => Desk.Seen.Contains("waiting")) && !waiting.IsCompleted);
            check("while others come and go", Enumerable.Range(0, 40).AsParallel().WithDegreeOfParallelism(8).All(i => desk.Add(i, i) == 2 * i));
            stop.Cancel();
            check("and can be stopped", waiting.Wait(5000) && waiting.Result is OperationCanceledException && Desk.Seen.Contains("released"));
            check("one that was stopped before is not sent", Caught(() => desk.Wait(stop.Token)) is OperationCanceledException && Desk.Seen.Count == 2);
        }
        using (var stop = new CancellationTokenSource())
        {
            var heard = 0;
            var error = Caught(() => desk.Count(1_000_000, n => { heard++; if (n == 10) stop.Cancel(); }, null, stop.Token));
            check("nothing is heard after stopping", error is OperationCanceledException && heard == 10);
        }

        Files(check, client);

        Desk.Seen.Clear();
        var left = Task.Run(() => Caught(() => desk.Wait(default)));
        Within(() => Desk.Seen.Contains("waiting"));
        client.Dispose();
        check("the other end stops what is still going on when this one goes", serving.Wait(8000) && Desk.Seen.Contains("released"));
        check("and a call that was open fails", left.Wait(5000) && left.Result is WireEndedException && client.Ended.Wait(1000) && Caught(() => desk.Add(1, 1)) is WireEndedException);

        var (other, _, far) = Open();
        var lost = other.Make<IDesk>();
        lost.Add(1, 1);
        far.Dispose();
        check("the end of the other program is noticed", other.Ended.Wait(5000) && Caught(() => lost.Add(1, 1)) is WireEndedException);
        other.Dispose();
    }

    /// <summary>Between the files of two accounts, one of which is at the other end.</summary>
    private static void Files(Action<string, bool> check, WireClient client)
    {
        var root = Directory.CreateTempSubdirectory("beradmin-wire-").FullName;
        try
        {
            string At(params string[] parts) => Path.Combine([root, .. parts]);
            Directory.CreateDirectory(At("from", "folder"));
            Directory.CreateDirectory(At("to"));
            Directory.CreateDirectory(At("back"));
            var large = new byte[(3 << 20) + 5];
            new Random(7).NextBytes(large);
            File.WriteAllBytes(At("from", "large.bin"), large);
            File.WriteAllText(At("from", "folder", "ğ.txt"), "içerik");
            File.SetLastWriteTimeUtc(At("from", "large.bin"), new DateTime(2020, 1, 2, 3, 4, 0, DateTimeKind.Utc));
            using (var there = client.Make<IFiles>())
            {
                var sent = FileWork.Copy([At("from", "large.bin"), At("from", "folder")], At("to"), null, default, there: there);
                check("files go to the other end", sent == 2 && File.ReadAllBytes(At("to", "large.bin")).SequenceEqual(large) && File.ReadAllText(At("to", "folder", "ğ.txt")) == "içerik" && File.GetLastWriteTimeUtc(At("to", "large.bin")).Year == 2020);
                check("and come from there", FileWork.Copy([At("to", "large.bin")], At("back"), null, default, here: there) == 1 && File.ReadAllBytes(At("back", "large.bin")).SequenceEqual(large));
                check("its folders are listed", there.List(At("to")) is [{ Name: "folder", IsFolder: true }, { Name: "large.bin", Size: var size }] && size == large.Length);
                using var stop = new CancellationTokenSource();
                var stopped = false;
                try { FileWork.Copy([At("from", "large.bin")], At("to"), new Steps<CopyProgress>(p => { if (p.Bytes > 0) stop.Cancel(); }), stop.Token, there: there); } catch (OperationCanceledException) { stopped = true; }
                check("a stopped copy leaves nothing at the other end", stopped && Directory.GetFiles(At("to")).Length == 1 && new FileInfo(At("to", "large.bin")).Length == large.Length);
                there.Begin(At("to", "half.bin"), default);
                there.Write([1, 2, 3]);
            }
            check("what was left open goes with its object", Within(() => !File.Exists(At("to", "half.bin"))));
        }
        finally { Directory.Delete(root, true); }
    }

    private sealed class Steps<T>(Action<T> seen) : IProgress<T> { public void Report(T value) => seen(value); }
}
