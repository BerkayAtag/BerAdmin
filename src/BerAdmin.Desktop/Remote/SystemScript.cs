using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Xml.Linq;
using BerAdmin.Core;

namespace BerAdmin.Desktop;

/// <summary>
/// Runs a script on this computer as its own SYSTEM account, which an administrator may do through Windows' Task Scheduler.
/// The task has no trigger, runs once and is removed again. Its answer comes through a file, as it does from a target.
/// </summary>
internal static class SystemScript
{
    /// <exception cref="RemoteFailure"/>
    public static void Run(string body, bool unicode, Action<string> line, CancellationToken cancellation)
    {
        var name = "BerAdmin-" + Guid.NewGuid().ToString("N");
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp", name + ".txt");
        try
        {
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.DeleteOnClose);
            var answer = new RemoteComputer.Tail(path);
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!)!;
            service.Connect();
            dynamic folder = service.GetFolder("\\");
            // 2: a new one; 5: a service account, which has no password.
            dynamic task = folder.RegisterTask(name, Describe(RemoteScript.ToFile(body, name + ".txt", unicode)), 2, null, null, 5, null);
            try
            {
                task.Run(null);
                var rest = "";
                // Windows takes a moment to start it. 2: waits for its turn; 4: runs.
                for (var quiet = 0; quiet < 25; quiet = (int)task.State is 2 or 4 ? 0 : quiet + 1)
                {
                    var lines = (rest + answer.Read()).Split('\n');
                    // The last one may still be on its way.
                    rest = lines[^1];
                    foreach (var one in lines[..^1])
                    {
                        line(one.TrimEnd('\r'));
                        if (RemoteScript.IsEnd(one)) return;
                    }
                    if (cancellation.WaitHandle.WaitOne(200)) cancellation.ThrowIfCancellationRequested();
                }
            }
            finally
            {
                try { task.Stop(0); } catch (COMException) { /* It has ended. */ }
                folder.DeleteTask(name, 0);
            }
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException) { throw new RemoteFailure("NativeFailed", e.HResult & 0xffff, e.Message); }
    }

    private static string Describe(string script)
    {
        XNamespace of = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        return new XElement(of + "Task", new XAttribute("version", "1.2"),
            new XElement(of + "Principals", new XElement(of + "Principal", new XAttribute("id", "System"), new XElement(of + "UserId", "S-1-5-18"), new XElement(of + "RunLevel", "HighestAvailable"))),
            new XElement(of + "Settings",
                new XElement(of + "DisallowStartIfOnBatteries", false), new XElement(of + "StopIfGoingOnBatteries", false),
                new XElement(of + "ExecutionTimeLimit", "PT2H"), new XElement(of + "Priority", 5)),
            new XElement(of + "Actions", new XAttribute("Context", "System"),
                new XElement(of + "Exec",
                    new XElement(of + "Command", CommandRunner.ProgramPath("powershell.exe")),
                    new XElement(of + "Arguments", "-NoLogo -NoProfile -NonInteractive -InputFormat None -Command \"" + script + "\"")))).ToString(SaveOptions.DisableFormatting);
    }
}
