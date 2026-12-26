namespace BerAdmin.Core;

public enum CommandCategory { Network, System, Identity, Repair, Security, Management, RemoteTarget }

/// <summary>A fixed command shipped with BerAdmin. Only the validated target name is ever inserted.</summary>
public sealed record ReadyCommand(string Id, CommandCategory Category, string Program, string[] Arguments,
    bool NeedsElevation = false, bool ChangesSystem = false)
{
    public const string TargetToken = "{target}";
    public bool NeedsTarget => Arguments.Any(a => a.Contains(TargetToken, StringComparison.Ordinal));
    public bool IsPowerShell => Program == "powershell.exe";

    /// <summary>Output is captured in the app; elevated commands open their own window instead.</summary>
    public bool CapturesOutput => !NeedsElevation;

    /// <summary>Kerberos and DNS tools need the name; network probes get the checked address.</summary>
    public bool KeepsTargetName { get; init; }

    /// <summary>For commands that run on this computer only.</summary>
    public CommandPlan Plan() => NeedsTarget
        ? throw new InvalidOperationException("A target command must go through PlanAsync.")
        : new(this, Arguments);

    /// <summary>
    /// Plans a command against a target. A name must resolve to exactly one private address,
    /// otherwise there is no plan and the state says why.
    /// </summary>
    public async Task<(CommandPlan? Plan, ProbeState State)> PlanAsync(string? targetInput, bool authorized,
        CancellationToken cancellation, ILabTransport? transport = null)
    {
        if (!NeedsTarget) throw new InvalidOperationException("This command takes no target.");
        var (address, state) = await LabAccess.ResolveAsync(targetInput ?? "", authorized, cancellation, transport);
        if (address is null) return (null, state);
        // Target.Parse limits names to letters, digits, '-', '.' and addresses to digits, hex and ':'.
        var value = KeepsTargetName ? LabAccess.Select(targetInput!)!.Host : address.ToString();
        var arguments = Arguments.Select(a => a.Replace(TargetToken, value, StringComparison.Ordinal)).ToArray();
        return (new(this, arguments), state);
    }
}

public sealed record CommandPlan(ReadyCommand Command, string[] Arguments)
{
    /// <summary>What the user sees and can copy. Windows PowerShell commands show the script itself.</summary>
    public string Display => Command.IsPowerShell
        ? Arguments[^1]
        : string.Join(" ", new[] { Path.GetFileNameWithoutExtension(Command.Program) }.Concat(Arguments));
}

/// <summary>A common support case: the ready commands to try, in order.</summary>
public sealed record Scenario(string Id, string[] CommandIds);

/// <summary>A built-in Windows console opened on this computer.</summary>
public sealed record LocalTool(string Id, string Program, string? Argument = null);

public static class Toolbox
{
    private static ReadyCommand Cmd(string id, CommandCategory category, string program, string arguments,
        bool admin = false, bool changes = false) =>
        new(id, category, program, arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries), admin, changes);

    private static ReadyCommand Ps(string id, CommandCategory category, string script, bool admin = false, bool changes = false) =>
        new(id, category, "powershell.exe", ["-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script], admin, changes);

    public static IReadOnlyList<ReadyCommand> Commands { get; } =
    [
        Cmd("IpConfig", CommandCategory.Network, "ipconfig.exe", "/all"),
        Cmd("FlushDns", CommandCategory.Network, "ipconfig.exe", "/flushdns", changes: true),
        Cmd("Netstat", CommandCategory.Network, "netstat.exe", "-ano"),
        Cmd("Routes", CommandCategory.Network, "route.exe", "print"),
        Cmd("Arp", CommandCategory.Network, "arp.exe", "-a"),
        Cmd("Proxy", CommandCategory.Network, "netsh.exe", "winhttp show proxy"),
        Cmd("Firewall", CommandCategory.Network, "netsh.exe", "advfirewall show allprofiles state"),
        Cmd("WinsockReset", CommandCategory.Network, "netsh.exe", "winsock reset", admin: true, changes: true),

        Cmd("SystemInfo", CommandCategory.System, "systeminfo.exe", ""),
        Ps("Volumes", CommandCategory.System,
            "Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3' | Select-Object DeviceID,VolumeName,@{n='SizeGB';e={[math]::Round($_.Size/1GB,1)}},@{n='FreeGB';e={[math]::Round($_.FreeSpace/1GB,1)}} | Format-Table -AutoSize | Out-String -Width 160"),
        Ps("TopProcesses", CommandCategory.System,
            "Get-Process | Sort-Object WorkingSet64 -Descending | Select-Object -First 15 Name,Id,@{n='MemoryMB';e={[math]::Round($_.WorkingSet64/1MB)}},CPU | Format-Table -AutoSize | Out-String -Width 160"),
        Ps("StoppedServices", CommandCategory.System,
            "Get-CimInstance Win32_Service -Filter \"StartMode='Auto' AND State<>'Running'\" | Select-Object Name,DisplayName,State | Format-Table -AutoSize | Out-String -Width 160"),
        Ps("RecentErrors", CommandCategory.System,
            "try { $found = @(Get-WinEvent -FilterHashtable @{LogName='System';Level=1,2;StartTime=(Get-Date).AddDays(-1)} -MaxEvents 40 -ErrorAction Stop) } catch { if ($_.FullyQualifiedErrorId -notlike 'NoMatchingEventsFound*') { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }; $found = @() }; if ($found) { $found | Select-Object TimeCreated,Id,ProviderName | Format-Table -AutoSize | Out-String -Width 160 } else { 'No critical or error events in the System log in the last 24 hours.' }; exit 0"),
        Ps("Updates", CommandCategory.System,
            "Get-HotFix | Sort-Object InstalledOn -Descending | Select-Object -First 25 HotFixID,Description,InstalledOn | Format-Table -AutoSize | Out-String -Width 160"),

        Cmd("WhoAmI", CommandCategory.Identity, "whoami.exe", "/all"),
        Cmd("GpResult", CommandCategory.Identity, "gpresult.exe", "/r /scope user"),
        Cmd("GpUpdate", CommandCategory.Identity, "gpupdate.exe", "/force", changes: true),
        Cmd("Klist", CommandCategory.Identity, "klist.exe", ""),
        Cmd("KlistPurge", CommandCategory.Identity, "klist.exe", "purge", changes: true),
        Cmd("DsRegCmd", CommandCategory.Identity, "dsregcmd.exe", "/status"),
        Cmd("TimeSync", CommandCategory.Identity, "w32tm.exe", "/query /status"),

        Cmd("SfcScan", CommandCategory.Repair, "sfc.exe", "/scannow", admin: true, changes: true),
        Cmd("DismCheck", CommandCategory.Repair, "dism.exe", "/Online /Cleanup-Image /CheckHealth", admin: true),
        Cmd("DismRestore", CommandCategory.Repair, "dism.exe", "/Online /Cleanup-Image /RestoreHealth", admin: true, changes: true),
        Cmd("ChkdskScan", CommandCategory.Repair, "chkdsk.exe", "C: /scan", admin: true),
        Ps("RestartSpooler", CommandCategory.Repair, "Restart-Service -Name Spooler -Force; Get-Service -Name Spooler", admin: true, changes: true),

        Cmd("BitLockerStatus", CommandCategory.Security, "manage-bde.exe", "-status", admin: true),
        Ps("Defender", CommandCategory.Security,
            "Get-MpComputerStatus | Select-Object AMServiceEnabled,RealTimeProtectionEnabled,AntivirusSignatureLastUpdated,QuickScanEndTime | Format-List | Out-String"),
        Ps("LocalAdmins", CommandCategory.Security,
            "Get-LocalGroupMember -SID 'S-1-5-32-544' | Select-Object Name,ObjectClass,PrincipalSource | Format-Table -AutoSize | Out-String -Width 160"),

        Ps("ClientServices", CommandCategory.Management,
            "Get-Service | Where-Object { 'CcmExec','BESClient','IntuneManagementExtension','wuauserv','BITS' -contains $_.Name } | Select-Object Name,Status,StartType | Format-Table -AutoSize | Out-String"),
        Ps("SccmMachinePolicy", CommandCategory.Management,
            "Invoke-CimMethod -Namespace 'root/ccm' -ClassName SMS_Client -MethodName TriggerSchedule -Arguments @{sScheduleID='{00000000-0000-0000-0000-000000000021}'}",
            admin: true, changes: true),
        Ps("RestartIntune", CommandCategory.Management,
            "Restart-Service -Name IntuneManagementExtension -Force; Get-Service -Name IntuneManagementExtension", admin: true, changes: true),

        Cmd("Ping", CommandCategory.RemoteTarget, "ping.exe", "-n 4 {target}"),
        Cmd("Tracert", CommandCategory.RemoteTarget, "tracert.exe", "-d -h 20 {target}"),
        Cmd("NsLookup", CommandCategory.RemoteTarget, "nslookup.exe", "{target}") with { KeepsTargetName = true },
        Ps("Ports", CommandCategory.RemoteTarget,
            "foreach ($port in 135,445,3389,5985,5986) { $c = New-Object System.Net.Sockets.TcpClient; try { $open = $c.ConnectAsync('{target}', $port).Wait(1500) } catch { $open = $false } finally { $c.Dispose() }; $state = if ($open) { 'open' } else { 'closed/filtered' }; \"TCP $port  $state\" }"),
        Cmd("RemoteUsers", CommandCategory.RemoteTarget, "quser.exe", "/server:{target}") with { KeepsTargetName = true }
    ];

    public static IReadOnlyList<Scenario> Scenarios { get; } =
    [
        new("NoNetwork", ["IpConfig", "Proxy", "FlushDns", "Routes"]),
        new("SlowComputer", ["TopProcesses", "Volumes", "StoppedServices", "RecentErrors"]),
        new("Printer", ["StoppedServices", "RestartSpooler"]),
        new("GroupPolicy", ["TimeSync", "GpResult", "GpUpdate", "Klist"]),
        new("WindowsDamaged", ["DismCheck", "DismRestore", "SfcScan"]),
        new("ManagementClient", ["ClientServices", "SccmMachinePolicy", "RestartIntune"])
    ];

    public static IReadOnlyList<LocalTool> Tools { get; } =
    [
        new("ComputerManagement", "mmc.exe", "compmgmt.msc"),
        new("Services", "mmc.exe", "services.msc"),
        new("EventViewer", "mmc.exe", "eventvwr.msc"),
        new("DeviceManager", "mmc.exe", "devmgmt.msc"),
        new("DiskManagement", "mmc.exe", "diskmgmt.msc"),
        new("TaskScheduler", "mmc.exe", "taskschd.msc"),
        new("LocalUsers", "mmc.exe", "lusrmgr.msc"),
        new("Certificates", "mmc.exe", "certmgr.msc"),
        new("GroupPolicy", "mmc.exe", "gpedit.msc"),
        new("Firewall", "mmc.exe", "wf.msc"),
        new("TaskManager", "taskmgr.exe"),
        new("ResourceMonitor", "resmon.exe"),
        new("SystemInformation", "msinfo32.exe"),
        new("Registry", "regedit.exe"),
        new("ProgramsAndFeatures", "control.exe", "appwiz.cpl"),
        new("NetworkConnections", "control.exe", "ncpa.cpl"),
        new("SystemProperties", "control.exe", "sysdm.cpl"),
        new("DiskCleanup", "cleanmgr.exe")
    ];

    public static ReadyCommand Command(string id) => Commands.First(c => c.Id == id);
}
