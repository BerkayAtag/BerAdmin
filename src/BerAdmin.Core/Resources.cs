using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BerAdmin.Core;

/// <param name="Used">How busy, from 0 to 100.</param>
public sealed record DiskUse(string Name, double Used, double Read, double Write, double Queue);

/// <param name="Speed">What the connection can carry, in bits per second.</param>
public sealed record NetworkUse(string Name, double Received, double Sent, double Speed);

/// <param name="Memory">Bytes that no other process shares.</param>
/// <param name="Transfer">Bytes read and written per second, on disks and elsewhere.</param>
public sealed record ProcessUse(string Name, int Id, double Cpu, double Memory, double Transfer);

/// <summary>What the target was doing between two looks. Bytes, bytes per second and percentages.</summary>
public sealed record ResourceReading(DateTime At, double Cpu, double[] Cores, double Clock, double MemoryUsed, double MemoryTotal, double Committed, double CommitLimit, double Cached,
    DiskUse[] Disks, NetworkUse[] Networks, ProcessUse[] Processes, int ProcessCount, int ThreadCount, TimeSpan Uptime)
{
    public double MemoryPercent => MemoryTotal > 0 ? 100 * MemoryUsed / MemoryTotal : 0;
    public double DiskPercent => Disks.Length > 0 ? Disks.Max(d => d.Used) : 0;
    public double DiskRead => Disks.Sum(d => d.Read);
    public double DiskWrite => Disks.Sum(d => d.Write);
    public double Received => Networks.Sum(n => n.Received);
    public double Sent => Networks.Sum(n => n.Sent);
}

/// <summary>
/// Follows processor, memory, disks and network of the target. A small script there prints Windows' own counters every two
/// seconds; the counters only grow, so what happened in between is worked out here from two lines. Their names in the
/// repository are the same on every system language, unlike those of the performance monitor.
/// </summary>
public sealed class ResourceMeter
{
    /// <summary>One run ends by itself after about ten minutes, so nothing stays behind on a target that lost its administrator.</summary>
    public const int Samples = 300;
    public static TimeSpan Budget { get; } = TimeSpan.FromMinutes(20);

    public static string Body { get; } = Regex.Replace("""
        $ErrorActionPreference = 'Stop';
        $total = [string](Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory;
        function Raw($class, $fields) {
            ,[object[]]@(try { Get-CimInstance ('Win32_PerfRawData_' + $class) -Property $fields | ForEach-Object { $row = $_; ,[object[]]@($fields | ForEach-Object { [string]$row.$_ }) } } catch { })
        };
        for ($n = 0; $n -lt
        """ + " " + Samples.ToString(CultureInfo.InvariantCulture) + """
        ; $n++) {
            $clock = [Diagnostics.Stopwatch]::StartNew();
            ConvertTo-Json -Compress -Depth 4 -InputObject @{
                Machine = [Environment]::MachineName; Total = $total;
                Cpu = Raw 'Counters_ProcessorInformation' ('Name', 'PercentProcessorTime', 'Timestamp_Sys100NS', 'ProcessorFrequency');
                Memory = Raw 'PerfOS_Memory' ('AvailableBytes', 'CommittedBytes', 'CommitLimit', 'CacheBytes');
                System = Raw 'PerfOS_System' ('Processes', 'Threads', 'SystemUpTime', 'Timestamp_Object', 'Frequency_Object');
                Disk = Raw 'PerfDisk_PhysicalDisk' ('Name', 'PercentIdleTime', 'DiskReadBytesPersec', 'DiskWriteBytesPersec', 'CurrentDiskQueueLength', 'Timestamp_Sys100NS');
                Network = Raw 'Tcpip_NetworkInterface' ('Name', 'BytesReceivedPersec', 'BytesSentPersec', 'CurrentBandwidth', 'Timestamp_Sys100NS');
                Process = Raw 'PerfProc_Process' ('Name', 'IDProcess', 'PercentProcessorTime', 'WorkingSetPrivate', 'IOReadBytesPersec', 'IOWriteBytesPersec', 'Timestamp_Sys100NS')
            };
            Start-Sleep -Milliseconds ([Math]::Max(500, $(if ($n) { 2000 } else { 900 }) - $clock.ElapsedMilliseconds))
        }
        """, @"\s*\n\s*", " ").Trim();

    private sealed record Look(string Machine, string Total, string?[][] Cpu, string?[][] Memory, string?[][] System, string?[][] Disk, string?[][] Network, string?[][] Process);
    private Look? before;

    /// <summary>The next line from the target.</summary>
    /// <returns>Null for the first line, which is only a starting point.</returns>
    public ResourceReading? Next(string line, DateTime at)
    {
        Look? now;
        try { now = JsonSerializer.Deserialize<Look>(line, JsonSerializerOptions.Strict); }
        catch (JsonException e) { throw new FormatException("Invalid measurement.", e); }
        if (now is null || string.IsNullOrWhiteSpace(now.Machine) || now.Cpu is null || now.Memory is null || now.System is null || now.Disk is null || now.Network is null || now.Process is null)
            throw new FormatException("Incomplete measurement.");
        var last = before;
        before = now;
        return last is null ? null : Between(last, now, at);
    }

    /// <summary>The next run starts from its own first line.</summary>
    public void Restart() => before = null;

    private static double Value(string?[] row, int column) =>
        column < row.Length && double.TryParse(row[column], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : 0;

    private static IEnumerable<(string?[] Now, string?[] Before, double Seconds)> Pairs(string?[][] now, string?[][] before, Func<string?[], string> key, int time)
    {
        var old = before.GroupBy(key).ToDictionary(g => g.Key, g => g.First());
        foreach (var row in now)
            if (old.TryGetValue(key(row), out var earlier) && (Value(row, time) - Value(earlier, time)) / 1e7 is > 0.05 and var seconds) yield return (row, earlier, seconds);
    }

    // A counter that starts again, for example after a driver was reset, would otherwise show as a huge negative rate.
    private static double Rate(string?[] now, string?[] before, int column, double seconds) => Math.Max(0, (Value(now, column) - Value(before, column)) / seconds);
    private static double Percent(double value) => Math.Clamp(value, 0, 100);
    private static string Name(string?[] row) => row.Length > 0 ? row[0] ?? "" : "";

    private static ResourceReading Between(Look before, Look now, DateTime at)
    {
        // The time a processor was idle grows, so what is missing to the whole was work.
        var processors = Pairs(now.Cpu, before.Cpu, Name, 2).ToDictionary(p => Name(p.Now), p => Percent(100 - Rate(p.Now, p.Before, 1, p.Seconds) / 1e5));
        // "0,3" is the fourth processor of the first group; "0,_Total" and "_Total" are sums.
        var cores = processors.Where(p => !p.Key.Contains("_Total")).Select(p => (At: p.Key.Split(',').Select(n => int.TryParse(n, out var i) ? i : 0).ToArray(), p.Value))
            .OrderBy(p => p.At[0]).ThenBy(p => p.At[^1]).Select(p => p.Value).ToArray();
        var clock = now.Cpu.Where(r => Name(r) == "_Total").Select(r => Value(r, 3)).FirstOrDefault();
        if (clock == 0) clock = now.Cpu.Select(r => Value(r, 3)).DefaultIfEmpty().Max();

        var memory = now.Memory.FirstOrDefault() ?? [];
        double.TryParse(now.Total, NumberStyles.Float, CultureInfo.InvariantCulture, out var total);
        var system = now.System.FirstOrDefault() ?? [];
        var frequency = Value(system, 4);

        var disks = Pairs(now.Disk, before.Disk, Name, 5).Where(p => Name(p.Now) != "_Total").Select(p =>
            new DiskUse(Name(p.Now), Percent(100 - Rate(p.Now, p.Before, 1, p.Seconds) / 1e5), Rate(p.Now, p.Before, 2, p.Seconds), Rate(p.Now, p.Before, 3, p.Seconds), Value(p.Now, 4)))
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        var networks = Pairs(now.Network, before.Network, Name, 4).Select(p =>
            new NetworkUse(Name(p.Now), Rate(p.Now, p.Before, 1, p.Seconds), Rate(p.Now, p.Before, 2, p.Seconds), Value(p.Now, 3)))
            .OrderByDescending(n => n.Received + n.Sent).ThenBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToArray();

        var count = Math.Max(1, cores.Length);
        // A number is given to a new process as soon as the old one has ended, so the name belongs to it.
        var processes = Pairs(now.Process, before.Process, r => (r.Length > 1 ? r[1] : "") + " " + Regex.Replace(Name(r), "#[0-9]+$", ""), 6)
            .Where(p => Value(p.Now, 1) > 0).Select(p => new ProcessUse(Regex.Replace(Name(p.Now), "#[0-9]+$", ""), (int)Value(p.Now, 1),
                Percent(Rate(p.Now, p.Before, 2, p.Seconds) / 1e5 / count), Value(p.Now, 3), Rate(p.Now, p.Before, 4, p.Seconds) + Rate(p.Now, p.Before, 5, p.Seconds)))
            .OrderByDescending(p => Math.Round(p.Cpu, 1)).ThenByDescending(p => p.Memory).ToArray();

        return new(at, processors.TryGetValue("_Total", out var all) ? all : cores.DefaultIfEmpty().Average(), cores, clock,
            Math.Max(0, total - Value(memory, 0)), total, Value(memory, 1), Value(memory, 2), Value(memory, 3), disks, networks, processes, (int)Value(system, 0), (int)Value(system, 1),
            frequency > 0 ? TimeSpan.FromSeconds(Math.Max(0, (Value(system, 3) - Value(system, 2)) / frequency)) : TimeSpan.Zero);
    }

    /// <summary>The measurements as a table that lands in Excel, one line for each moment.</summary>
    public static string Table(IEnumerable<ResourceReading> readings, IReadOnlyList<string> headings, CultureInfo culture) => string.Join(Environment.NewLine,
        readings.Select(r => string.Join('\t', new[] { r.At.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) }.Concat(
            new[] { r.Cpu, r.MemoryPercent, r.MemoryUsed / (1 << 30), r.DiskPercent, r.DiskRead / (1 << 20), r.DiskWrite / (1 << 20), r.Received * 8 / 1e6, r.Sent * 8 / 1e6 }.Select(v => v.ToString("0.##", culture)))))
            .Prepend(string.Join('\t', headings)));
}
