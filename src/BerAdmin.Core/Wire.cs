using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;

namespace BerAdmin.Core;

/// <summary>What went wrong at the other end.</summary>
public sealed record WireFailure(string Kind, int Code, string Message);

/// <summary>The program at the other end is no longer there.</summary>
public sealed class WireEndedException() : IOException("The program at the other end has ended.");

/// <summary>
/// Lets one program use objects of another one, over a stream between the two. What is called here runs there and gives back
/// its result or its failure. Several calls can be under way at once, and the end of the stream ends them all. A callback
/// and a cancellation cross over as well; everything else is handed over as a copy.
/// </summary>
public static class Wire
{
    internal enum Kind : byte { Make, Drop, Call, Stop, Told, Result, Failed }
    internal sealed record Request(int Thing, string Method, object?[] Values);
    internal sealed record Asked(int Thing, string Method, JsonElement[] Values);
    internal sealed record News(int Callback, object? Value);
    internal sealed record Heard(int Callback, JsonElement Value);

    /// <summary>More than any single message holds; a larger number means that something else is talking.</summary>
    private const int Longest = 256 << 20;
    private const int Head = 9;

    internal static void Write(Stream stream, object gate, Kind kind, int call, object? content)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(content);
        if (body.Length > Longest) throw new InvalidOperationException("Too much for one message.");
        var whole = new byte[Head + body.Length];
        whole[0] = (byte)kind;
        BinaryPrimitives.WriteInt32LittleEndian(whole.AsSpan(1), call);
        BinaryPrimitives.WriteInt32LittleEndian(whole.AsSpan(5), body.Length);
        body.CopyTo(whole, Head);
        lock (gate)
        {
            stream.Write(whole);
            stream.Flush();
        }
    }

    /// <returns>False at the end of the stream.</returns>
    internal static bool Read(Stream stream, out Kind kind, out int call, out byte[] content)
    {
        (kind, call, content) = (default, 0, []);
        try
        {
            var head = new byte[Head];
            if (stream.ReadAtLeast(head, Head, throwOnEndOfStream: false) < Head) return false;
            (kind, call) = ((Kind)head[0], BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(1)));
            var length = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(5));
            if (length is < 0 or > Longest) return false;
            content = new byte[length];
            stream.ReadExactly(content);
            return true;
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException) { return false; }
    }

    /// <summary>The value that a callback takes; null for a parameter that is none.</summary>
    internal static Type? Hears(Type parameter) =>
        parameter.IsGenericType && parameter.GetGenericTypeDefinition() is var kind && (kind == typeof(Action<>) || kind == typeof(IProgress<>)) ? parameter.GetGenericArguments()[0] : null;

    /// <summary>Makes the objects that the other end asks for and does with them what it says, until it has gone.</summary>
    /// <param name="offers">What there is, by the interface under which the other end knows it.</param>
    /// <param name="describe">Puts a failure into words for the other end.</param>
    public static void Serve(Stream stream, IReadOnlyDictionary<Type, Func<object>> offers, Func<Exception, WireFailure> describe)
    {
        var gate = new object();
        var things = new ConcurrentDictionary<int, (Type As, object Thing)>();
        var calls = new ConcurrentDictionary<int, (CancellationTokenSource Stop, Task Going)>();

        void Say(Kind kind, int call, object? content)
        {
            // Nobody listens any more: the loop below hears of it too and ends what is still going on.
            try { Write(stream, gate, kind, call, content); } catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException) { }
        }

        void Do(int call, byte[] content, CancellationToken stop)
        {
            try
            {
                var asked = JsonSerializer.Deserialize<Asked>(content)!;
                if (!things.TryGetValue(asked.Thing, out var on) || on.As.GetMethod(asked.Method) is not { } method) throw new MissingMethodException(asked.Method);
                var values = method.GetParameters().Select((parameter, i) =>
                {
                    if (parameter.ParameterType == typeof(CancellationToken)) return stop;
                    if (Hears(parameter.ParameterType) is not { } heard) return asked.Values[i].Deserialize(parameter.ParameterType);
                    if (asked.Values[i].ValueKind != JsonValueKind.True) return null;
                    var teller = (ITeller)Activator.CreateInstance(typeof(Teller<>).MakeGenericType(heard), (Action<object?>)(value => Say(Kind.Told, call, new News(i, value))))!;
                    return teller.As(parameter.ParameterType);
                }).ToArray();
                Say(Kind.Result, call, method.Invoke(on.Thing, BindingFlags.DoNotWrapExceptions, null, values, null));
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { Say(Kind.Failed, call, null); }
            catch (Exception e) { Say(Kind.Failed, call, describe(e)); }
            finally { calls.TryRemove(call, out _); }
        }

        while (Read(stream, out var kind, out var call, out var content))
            switch (kind)
            {
                case Kind.Make when offers.FirstOrDefault(o => o.Key.Name == JsonSerializer.Deserialize<string>(content)) is { Value: { } make } offer:
                    things[call] = (offer.Key, make());
                    break;
                case Kind.Drop:
                    if (things.TryRemove(call, out var gone)) (gone.Thing as IDisposable)?.Dispose();
                    break;
                case Kind.Call:
                    var stop = new CancellationTokenSource();
                    var going = new Task(() => Do(call, content, stop.Token));
                    calls[call] = (stop, going);
                    going.Start();
                    break;
                case Kind.Stop:
                    if (calls.TryGetValue(call, out var running)) _ = running.Stop.CancelAsync();
                    break;
            }

        var left = calls.Values.ToArray();
        foreach (var one in left) one.Stop.Cancel();
        Task.WaitAll(left.Select(l => l.Going).ToArray(), TimeSpan.FromSeconds(10));
        foreach (var (_, thing) in things.Values) (thing as IDisposable)?.Dispose();
    }

    private interface ITeller { object As(Type parameter); }

    private sealed class Teller<T>(Action<object?> tell) : ITeller, IProgress<T>
    {
        public void Report(T value) => tell(value);
        public object As(Type parameter) => parameter.GetGenericTypeDefinition() == typeof(Action<>) ? (Action<T>)Report : this;
    }
}

/// <summary>The end of a <see cref="Wire"/> that asks.</summary>
public sealed class WireClient : IDisposable
{
    private readonly Stream stream;
    private readonly Func<WireFailure, Exception> restore;
    private readonly object gate = new();
    private readonly ConcurrentDictionary<int, BlockingCollection<(Wire.Kind Kind, byte[] Content)>> calls = new();
    private readonly TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int last;

    /// <param name="restore">Makes a failure of the other end into one of this program.</param>
    public WireClient(Stream stream, Func<WireFailure, Exception> restore)
    {
        (this.stream, this.restore) = (stream, restore);
        new Thread(Listen) { IsBackground = true, Name = "Wire" }.Start();
    }

    /// <summary>The other end has gone.</summary>
    public Task Ended => ended.Task;

    private void Listen()
    {
        while (Wire.Read(stream, out var kind, out var call, out var content))
            if (calls.TryGetValue(call, out var waiting)) waiting.Add((kind, content));
        ended.TrySetResult();
        foreach (var waiting in calls.Values) waiting.CompleteAdding();
    }

    private void Say(Wire.Kind kind, int call, object? content)
    {
        try { Wire.Write(stream, gate, kind, call, content); }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException) { throw new WireEndedException(); }
    }

    /// <summary>An object at the other end, for as long as it is not disposed of. Its methods can be called on any thread and hold it until they are done.</summary>
    public T Make<T>() where T : class
    {
        var made = DispatchProxy.Create<T, WireThing>();
        var thing = (WireThing)(object)made;
        (thing.Client, thing.Id) = (this, Interlocked.Increment(ref last));
        Say(Wire.Kind.Make, thing.Id, typeof(T).Name);
        return made;
    }

    internal object? Call(int thing, MethodInfo method, object?[] values)
    {
        if (method.DeclaringType == typeof(IDisposable))
        {
            try { Say(Wire.Kind.Drop, thing, null); } catch (WireEndedException) { /* So it is gone already. */ }
            return null;
        }
        var cancellation = values.OfType<CancellationToken>().FirstOrDefault();
        cancellation.ThrowIfCancellationRequested();
        var parameters = method.GetParameters();
        var hearing = new Dictionary<int, IHearer>();
        var sent = new object?[values.Length];
        for (var i = 0; i < values.Length; i++)
            if (values[i] is CancellationToken) { }
            else if (Wire.Hears(parameters[i].ParameterType) is not { } heard) sent[i] = values[i];
            else if (values[i] is { } callback)
            {
                sent[i] = true;
                hearing[i] = (IHearer)Activator.CreateInstance(typeof(Hearer<>).MakeGenericType(heard), callback)!;
            }

        var call = Interlocked.Increment(ref last);
        var answers = new BlockingCollection<(Wire.Kind Kind, byte[] Content)>();
        calls[call] = answers;
        try
        {
            if (Ended.IsCompleted) throw new WireEndedException();
            Say(Wire.Kind.Call, call, new Wire.Request(thing, method.Name, sent));
            using var stop = cancellation.Register(() => { try { Say(Wire.Kind.Stop, call, null); } catch (WireEndedException) { } });
            foreach (var (kind, content) in answers.GetConsumingEnumerable())
                switch (kind)
                {
                    case Wire.Kind.Told:
                        // What was on its way when the call was given up is no longer wanted.
                        if (!cancellation.IsCancellationRequested && JsonSerializer.Deserialize<Wire.Heard>(content) is { } news) hearing[news.Callback].Hear(news.Value);
                        break;
                    case Wire.Kind.Result:
                        return method.ReturnType == typeof(void) ? null : JsonSerializer.Deserialize(content, method.ReturnType);
                    case Wire.Kind.Failed:
                        throw JsonSerializer.Deserialize<WireFailure>(content) is { } failure ? restore(failure) : new OperationCanceledException(cancellation);
                }
            throw new WireEndedException();
        }
        finally { calls.TryRemove(call, out _); }
    }

    public void Dispose() => stream.Dispose();

    private interface IHearer { void Hear(JsonElement value); }

    private sealed class Hearer<T>(object callback) : IHearer
    {
        public void Hear(JsonElement value)
        {
            var heard = value.Deserialize<T>()!;
            if (callback is Action<T> action) action(heard); else ((IProgress<T>)callback).Report(heard);
        }
    }
}

/// <summary>Stands for an object at the other end. Made by <see cref="WireClient.Make"/>.</summary>
public class WireThing : DispatchProxy
{
    internal WireClient Client { get; set; } = null!;
    internal int Id { get; set; }
    protected override object? Invoke(MethodInfo? method, object?[]? values) => Client.Call(Id, method!, values ?? []);
}
