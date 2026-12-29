using System.Globalization;
using System.Text.Json;
using BerAdmin.Core;

/// <summary>Two looks at Windows' counters, ten seconds apart.</summary>
internal static class ResourceChecks
{
    internal static void Run(Action<string, bool> check)
    {
        const long second = 10_000_000;
        static string Line(long time, long idle, long read, long received, long work, string[]? extra = null) => JsonSerializer.Serialize(new
        {
            Machine = "PC-07", Total = "17179869184",
            Cpu = new[] { new[] { "0,1", $"{idle}", $"{time}", "2400" }, ["0,0", $"{idle / 2}", $"{time}", "2400"], ["0,_Total", $"{idle}", $"{time}", "0"], ["_Total", $"{idle * 3 / 4}", $"{time}", "0"] },
            Memory = new[] { new[] { "4294967296", "10737418240", "21474836480", "1073741824" } },
            System = new[] { new[] { "210", "2100", "0", $"{90000 * 1000L}", "1000" } },
            Disk = new[] { new[] { "0 C:", $"{time / 4}", $"{read}", "0", "2", $"{time}" }, ["_Total", "0", "0", "0", "0", $"{time}"] },
            Network = new[] { new[] { "Intel[R] Ethernet", $"{received}", "0", "1000000000", $"{time}" } },
            Process = new[] { new[] { "Idle", "0", $"{time}", "0", "0", "0", $"{time}" }, ["chrome#1", "42", $"{work}", "104857600", "0", $"{read}", $"{time}"], extra ?? ["_Total", "0", "0", "0", "0", "0", $"{time}"] }
        });
        var meter = new ResourceMeter();
        var at = new DateTime(2026, 12, 29, 10, 0, 0);
        check("one look is only a start", meter.Next(Line(100 * second, 50 * second, 0, 5000, 0), at) is null);
        var now = meter.Next(Line(110 * second, 58 * second, 10 << 20, 5000 + 1250000, 4 * second, ["new", "77", "5", "1", "0", "0", "5"]), at.AddSeconds(10))!;
        check("processor", now.Cpu is > 39.9 and < 40.1 && now.Cores is [> 59.9 and < 60.1, > 19.9 and < 20.1] && now.Clock == 2400);
        check("memory", now.MemoryPercent == 75 && now.Committed == 10737418240 && now.CommitLimit == 21474836480 && now.Cached == 1073741824);
        check("disk", now.Disks is [{ Name: "0 C:", Used: > 74.9 and < 75.1, Read: 1048576, Write: 0, Queue: 2 }] && now.DiskPercent > 74);
        check("network", now.Networks is [{ Received: 125000, Sent: 0, Speed: 1e9 }] && now.Received == 125000);
        check("processes that were there both times, without the idle one", now.Processes is [{ Name: "chrome", Id: 42, Cpu: > 19.9 and < 20.1, Memory: 104857600, Transfer: 1048576 }]);
        check("counts and time since the start", now is { ProcessCount: 210, ThreadCount: 2100 } && now.Uptime == TimeSpan.FromHours(25));
        var after = meter.Next(Line(120 * second, 0, 0, 0, 0), at.AddSeconds(20))!;
        check("a counter that starts again is no negative rate", after.DiskRead == 0 && after.Received == 0 && after.Cpu == 100);
        meter.Restart();
        check("the next run has a start of its own", meter.Next(Line(500 * second, 0, 0, 0, 0), at) is null);

        var bare = new ResourceMeter();
        string empty = JsonSerializer.Serialize(new { Machine = "PC-07", Total = "1", Cpu = Array.Empty<string[]>(), Memory = Array.Empty<string[]>(), System = Array.Empty<string[]>(), Disk = Array.Empty<string[]>(), Network = Array.Empty<string[]>(), Process = Array.Empty<string[]>() });
        bare.Next(empty, at);
        check("counters that Windows does not offer leave a gap", bare.Next(empty, at) is { Cpu: 0, Cores.Length: 0, Disks.Length: 0, Processes.Length: 0, DiskPercent: 0 });
        foreach (var (name, text) in new[] { ("cut", empty[..^3]), ("without a machine", empty.Replace("PC-07", "")), ("empty", "") })
        {
            var refused = false;
            try { bare.Next(text, at); } catch (FormatException) { refused = true; }
            check("measurement refused: " + name, refused);
        }
        var table = ResourceMeter.Table([now], ["Time", "CPU", "a", "b", "c", "d", "e", "f", "g"], CultureInfo.GetCultureInfo("tr-TR")).Split(Environment.NewLine);
        check("measurements as a table", table is [_, var line] && line.StartsWith("2026-12-29 10:00:10\t40\t75\t12\t75\t1\t0\t1\t") && table[0].Split('\t').Length == line.Split('\t').Length);
    }
}
