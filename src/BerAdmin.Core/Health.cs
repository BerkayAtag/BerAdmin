using System.Text.Json;
using System.Text.RegularExpressions;

namespace BerAdmin.Core;

public sealed record DiskVolume(string Name, ulong SizeBytes, ulong FreeBytes);

/// <param name="User">Who is signed in at the computer; empty when nobody is.</param>
/// <param name="Model">Maker, model and serial number.</param>
public sealed record HealthSnapshot(string ComputerName, string Windows, TimeSpan Uptime,
    ulong MemoryTotal, ulong MemoryFree, DiskVolume[] Disks, bool RebootPending, string User = "", string Model = "")
{
    /// <summary>Reads the same facts on a target. Being the first thing asked there, it also proves the connection.</summary>
    public static string TargetBody { get; } = Regex.Replace("""
        $ErrorActionPreference = 'Stop';
        $os = Get-CimInstance Win32_OperatingSystem; $pc = Get-CimInstance Win32_ComputerSystem; $bios = Get-CimInstance Win32_BIOS;
        $version = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion';
        $disks = @(Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3' | Where-Object { $_.Size } | ForEach-Object {
            @{ Name = $_.DeviceID; SizeBytes = $_.Size; FreeBytes = $_.FreeSpace } });
        $reboot = (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending') -or
            (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired');
        ConvertTo-Json -Compress -Depth 3 -InputObject @{ Machine = [Environment]::MachineName;
            Windows = $os.Caption + ' ' + $version.DisplayVersion + ' (' + $os.BuildNumber + ')';
            UptimeSeconds = [long]($os.LocalDateTime - $os.LastBootUpTime).TotalSeconds;
            MemoryTotal = 1024 * $os.TotalVisibleMemorySize; MemoryFree = 1024 * $os.FreePhysicalMemory;
            Disks = [object[]]$disks; RebootPending = [bool]$reboot; User = [string]$pc.UserName;
            Model = [string]::Join(' | ', @($pc.Manufacturer, $pc.Model, $bios.SerialNumber | Where-Object { $_ })) }
        """, @"\s*\n\s*", " ").Trim();

    private sealed record Answer(string Machine, string Windows, long UptimeSeconds, ulong MemoryTotal, ulong MemoryFree,
        DiskVolume[] Disks, bool RebootPending, string User, string Model);

    public static HealthSnapshot Parse(string json)
    {
        Answer? answer;
        try { answer = JsonSerializer.Deserialize<Answer>(json, JsonSerializerOptions.Strict); }
        catch (JsonException e) { throw new FormatException("Invalid overview.", e); }
        if (answer is null || string.IsNullOrWhiteSpace(answer.Machine) || string.IsNullOrWhiteSpace(answer.Windows) || answer.UptimeSeconds < 0 ||
            answer.MemoryTotal == 0 || answer.MemoryFree > answer.MemoryTotal || answer.User is null || answer.Model is null || answer.Disks is null ||
            answer.Disks.Any(d => d is null || string.IsNullOrWhiteSpace(d.Name) || d.FreeBytes > d.SizeBytes))
            throw new FormatException("Incomplete overview.");
        return new(answer.Machine, answer.Windows.Replace("  ", " "), TimeSpan.FromSeconds(answer.UptimeSeconds), answer.MemoryTotal, answer.MemoryFree,
            answer.Disks, answer.RebootPending, answer.User, answer.Model.Replace(" | ", " · "));
    }
}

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
