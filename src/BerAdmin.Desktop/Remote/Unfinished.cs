using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace BerAdmin.Desktop;

/// <summary>
/// Commands and scripts that are still at work. To end one takes a moment, and BerAdmin waits for that before it is gone
/// itself. Otherwise it would go on, here or on the other computer.
/// </summary>
internal static class Unfinished
{
    private static readonly ConcurrentDictionary<Task, bool> tasks = new();

    /// <summary>Runs it away from the thread of the windows, because that is the one that waits in the end.</summary>
    public static Task<T> Run<T>(Func<Task<T>> work)
    {
        var task = Task.Run(work);
        tasks[task] = true;
        task.ContinueWith(done => tasks.TryRemove(done, out _), TaskScheduler.Default);
        return task;
    }

    /// <summary>For the end of BerAdmin, when everything has been given up.</summary>
    public static void Wait()
    {
        var clock = Stopwatch.StartNew();
        // One that was given up may begin another that ends it on the target.
        while (tasks.Keys.Where(t => !t.IsCompleted).ToArray() is { Length: > 0 } left && TimeSpan.FromSeconds(10) - clock.Elapsed is { Ticks: > 0 } rest)
        {
            try { Task.WaitAll(left, rest); }
            catch (AggregateException) { /* Whoever asked for it has heard of it. */ }
        }
    }
}
