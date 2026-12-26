namespace BerAdmin.Core;

public sealed record HealthSnapshot(string ComputerName, string Windows, TimeSpan Uptime,
    ulong MemoryTotal, ulong MemoryFree, DiskVolume[] Disks, bool RebootPending);

public enum Severity { Good, Warning, Critical }

/// <summary>Key names a localized message; Argument is the value placed into it.</summary>
public sealed record Finding(Severity Severity, string Key, string Argument = "");

public static class HealthRules
{
    public static IReadOnlyList<Finding> Assess(HealthSnapshot s)
    {
        List<Finding> findings = [];
        foreach (var disk in s.Disks.Where(d => d.SizeBytes > 0))
        {
            var free = 100d * disk.FreeBytes / disk.SizeBytes;
            if (free < 5) findings.Add(new(Severity.Critical, "FindingDisk", disk.Name));
            else if (free < 15) findings.Add(new(Severity.Warning, "FindingDisk", disk.Name));
        }
        if (s.MemoryTotal > 0 && 100d * s.MemoryFree / s.MemoryTotal < 10)
            findings.Add(new(Severity.Warning, "FindingMemory"));
        if (s.RebootPending) findings.Add(new(Severity.Warning, "FindingReboot"));
        if (s.Uptime.TotalDays >= 14)
            findings.Add(new(Severity.Warning, "FindingUptime", ((int)s.Uptime.TotalDays).ToString()));
        if (findings.Count == 0) findings.Add(new(Severity.Good, "FindingGood"));
        return findings.OrderByDescending(f => f.Severity).ToArray();
    }
}
