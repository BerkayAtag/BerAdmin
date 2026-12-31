using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;

namespace BerAdmin.Desktop;

/// <summary>
/// The scripts of the user that are still at work. To end one takes a moment, and BerAdmin waits for that before it is gone
/// itself. Otherwise the script would go on, here or on the other computer.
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
        try { Task.WaitAll([.. tasks.Keys], TimeSpan.FromSeconds(10)); }
        catch (AggregateException) { /* Whoever asked for it has heard of it. */ }
    }
}
