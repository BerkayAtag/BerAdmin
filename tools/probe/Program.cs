using System.Diagnostics;
using System.Text;
using BerAdmin.Core;
using BerAdmin.Desktop;

Console.OutputEncoding = Encoding.UTF8;
static (string Out, string Err, int Exit, long Ms) Ps(string script, int seconds, Action<string>? line = null, int stopAfter = 0)
{
    var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
    foreach (var a in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", "[Console]::OutputEncoding = New-Object Text.UTF8Encoding($false); " + script }) start.ArgumentList.Add(a);
    var clock = Stopwatch.StartNew();
    using var p = Process.Start(start)!;
    p.StandardInput.Close();
    var err = p.StandardError.ReadToEndAsync();
    var all = new StringBuilder();
    var n = 0;
    while (clock.Elapsed.TotalSeconds < seconds && p.StandardOutput.ReadLine() is { } next) { all.Append(next).Append('\n'); line?.Invoke(next); if (++n == stopAfter) { p.Kill(true); break; } }
    p.WaitForExit(5000);
    return (all.ToString(), err.Result, p.HasExited ? p.ExitCode : -1, clock.ElapsedMilliseconds);
}
static string Cut(object? cell, int length = 60) { var t = (cell?.ToString() ?? "(null)").ReplaceLineEndings("|"); return t.Length > length ? t[..length] + "~" : t; }

var mode = args[0];
if (mode == "lists")
    foreach (var list in TargetLists.All.Where(l => args.Length < 2 || args[1..].Contains(l.Id)))
    {
        var (text, err, exit, ms) = Ps(RemoteScript.ToOutput(list.Body), 170);
        var answer = RemoteScript.Read(text);
        Console.WriteLine($"==== {list.Id}: exit {answer.Exit}, {ms} ms, {text.Length} chars, err '{Cut(err, 300)}'");
        try
        {
            var read = list.Parse(answer.Text);
            Console.WriteLine($"  {read.Rows.Length} rows, empty {read.Empty}, said '{read.Said}'");
            for (var c = 0; c < list.Columns.Length; c++)
            {
                var filled = read.Rows.Select(r => r[c]).Where(v => v?.ToString()?.Length > 0).ToArray();
                Console.WriteLine($"  {list.Columns[c].Key,-18}{(list.Columns[c].Detail ? "*" : " ")} {filled.Length,5}  {Cut(filled.FirstOrDefault(), 90)}  /  {Cut(filled.LastOrDefault(), 90)}");
            }
        }
        catch (FormatException e) { Console.WriteLine("  BAD " + e.Message + " " + Cut(answer.Text, 1500)); }
    }
if (mode == "resources")
{
    var meter = new ResourceMeter();
    var began = DateTime.Now;
    var result = Ps(RemoteScript.ToOutput(ResourceMeter.Body), 60, line =>
    {
        try
        {
            var r = meter.Next(line, DateTime.Now);
            Console.WriteLine($"{(DateTime.Now - began).TotalSeconds:0.0}s {line.Length} chars " + (r is null ? "start" :
                $"cpu {r.Cpu:0.0} cores {string.Join(",", r.Cores.Select(c => c.ToString("0")))} clock {r.Clock} mem {r.MemoryUsed / (1 << 30):0.0}/{r.MemoryTotal / (1 << 30):0.0} commit {r.Committed / (1 << 30):0.0}/{r.CommitLimit / (1 << 30):0.0} cached {r.Cached / (1 << 30):0.0} up {r.Uptime} procs {r.ProcessCount} threads {r.ThreadCount}\n   disks {string.Join("; ", r.Disks.AsEnumerable())}\n   nets {string.Join("; ", r.Networks.AsEnumerable())}\n   top {string.Join("; ", r.Processes.Take(4))} of {r.Processes.Length}"));
        }
        catch (FormatException e) { Console.WriteLine("BAD " + e.Message + " " + Cut(line, 1500)); }
    }, 8);
    Console.WriteLine("err " + result.Err);
}
if (mode == "regedit")
{
    var (text, err, _, ms) = Ps(RemoteScript.ToOutput(RemoteRegistry.Start), 60);
    Console.WriteLine($"RemoteRegistry: {RemoteScript.Read(text)} {ms} ms {err}");
    foreach (var names in new[] { args[1..], ["no-such-machine", args[1]], ["no-such-machine"] })
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "regedit.exe"), ["/m"]) { UseShellExecute = false };
        start.Environment["__COMPAT_LAYER"] = "RunAsInvoker";
        using var regedit = Process.Start(start)!;
        var clock = Stopwatch.StartNew();
        var got = await RegistryEditor.ConnectAsync(regedit, names, default);
        Console.WriteLine($"[{string.Join(", ", names)}] -> {got} after {clock.ElapsedMilliseconds} ms, address '{RegistryEditor.Address(regedit)}'");
        if (!regedit.HasExited) regedit.Kill();
    }
}
