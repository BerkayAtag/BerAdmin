using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using BerAdmin.Core;
using Microsoft.Win32;

namespace BerAdmin.Desktop;

/// <summary>Reads this computer only; needs no administrator rights and changes nothing.</summary>
public static class HealthCollector
{
    public static HealthSnapshot Collect()
    {
        using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var version = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        var product = version?.GetValue("ProductName") as string ?? "Windows";
        var build = Environment.OSVersion.Version.Build;
        // ProductName still says Windows 10 on Windows 11 builds.
        if (build >= 22000) product = product.Replace("Windows 10", "Windows 11");
        var release = version?.GetValue("DisplayVersion") as string;
        var windows = $"{product} {release} ({build})".Replace("  ", " ");

        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref memory)) memory = default;

        var disks = DriveInfo.GetDrives()
            .Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
            .Select(d => new DiskVolume(d.Name.TrimEnd('\\'), (ulong)d.TotalSize, (ulong)d.TotalFreeSpace))
            .ToArray();

        bool Exists(string path)
        {
            using var key = hive.OpenSubKey(path);
            return key is not null;
        }
        var reboot = Exists(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending") ||
            Exists(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");

        return new(Environment.MachineName, windows, TimeSpan.FromMilliseconds(Environment.TickCount64),
            memory.TotalPhysical, memory.AvailablePhysical, disks, reboot);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile,
            TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
