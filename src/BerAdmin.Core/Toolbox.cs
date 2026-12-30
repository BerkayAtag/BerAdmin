namespace BerAdmin.Core;

public enum CommandCategory { Network, System, Identity, Repair, Security, Management, RemoteTarget }

/// <summary>A fixed command shipped with BerAdmin. Only the validated target name is ever inserted.</summary>
public sealed record ReadyCommand(string Id, CommandCategory Category, string Program, string[] Arguments,
    bool NeedsElevation = false, bool ChangesSystem = false)
{
    public const string TargetToken = "{target}";
    public bool NeedsTarget => Arguments.Any(a => a.Contains(TargetToken, StringComparison.Ordinal));
    public bool IsPowerShell => Program == "powershell.exe";
    /// <summary>BerAdmin's own. See <see cref="PortTest"/>.</summary>
    public bool IsPortTest => Program == PortTest.Name;

    /// <summary>Output is captured in the app; elevated commands open their own window instead.</summary>
    public bool CapturesOutput => !NeedsElevation;

    /// <summary>Kerberos and DNS tools need the name; network probes get the checked address.</summary>
    public bool KeepsTargetName { get; init; }

    /// <summary>Other arguments on a target, where the command runs for the computer and not for somebody's session.</summary>
    public string[]? TargetArguments { get; init; }

    /// <summary>
    /// Asks a target for something that belongs to its SYSTEM account. An administrator gets at it only with the right to
    /// "debug programs", which a company can take away; SYSTEM itself always does.
    /// </summary>
    public bool ReadsSystemsOwn { get; init; }

    /// <summary>Prints in UTF-16 when a program reads it.</summary>
    public bool PrintsUnicode { get; init; }

    /// <summary>Shows a percentage that counts up.</summary>
    public bool ShowsProgress => Category == CommandCategory.Repair && !IsPowerShell;

    /// <summary>What runs on a connected target. See <see cref="RemoteScript"/>.</summary>
    public string TargetBody => NeedsTarget ? throw new InvalidOperationException("This command runs here, towards the target.")
        : IsPowerShell ? Arguments[^1] : RemoteScript.Program(Program, TargetArguments ?? Arguments);

    /// <summary>The same command with the arguments it gets on a connected target.</summary>
    public CommandPlan TargetPlan() => new(this, NeedsTarget ? throw new InvalidOperationException("This command runs here, towards the target.") : TargetArguments ?? Arguments);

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

/// <summary>
/// Tries the ports of a target from this computer. BerAdmin does it itself: Windows' own way is PowerShell, which a company
/// can forbid to the user who sits here.
/// </summary>
public static class PortTest
{
    public const string Name = "TCP";

    /// <param name="arguments">The address and the ports.</param>
    public static async Task<string> RunAsync(string[] arguments, CancellationToken cancellation)
    {
        var address = System.Net.IPAddress.Parse(arguments[0]);
        var states = await Task.WhenAll(arguments.Skip(1).Select(async port =>
        {
            using var client = new System.Net.Sockets.TcpClient(address.AddressFamily);
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            budget.CancelAfter(TimeSpan.FromSeconds(3));
            var open = true;
            try { await client.ConnectAsync(address, int.Parse(port), budget.Token); }
            catch (Exception e) when (e is System.Net.Sockets.SocketException or OperationCanceledException && !cancellation.IsCancellationRequested) { open = false; }
            return $"TCP {port,-5} {(open ? "open" : "closed/filtered")}";
        }));
        return string.Join(Environment.NewLine, states);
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

/// <summary>One thing that a window of BerAdmin can show.</summary>
/// <param name="Name">The key of its name.</param>
/// <param name="List">A list of <see cref="TargetLists"/>. Without one the app has a panel for it.</param>
public sealed record ToolView(string Name, ToolPanel Panel = ToolPanel.List, string? List = null);

/// <summary>What the app shows it with.</summary>
public enum ToolPanel { List, Files, Resources, Events, Registry, Command }

/// <summary>A tool that opens in a window of BerAdmin. Everything in it is read and done through the connection, as the chosen account.</summary>
/// <param name="Views">With more than one, the window lists them on its left side. With none, only Windows' own window can do it.</param>
/// <param name="Command">The ready command that does the work of a <see cref="ToolPanel.Command"/>.</param>
/// <param name="Console">Windows' own tool for the same, where it can be pointed at another computer. The window offers it as well.</param>
public sealed record TargetTool(string Id, ToolView[] Views, string? Command = null, HandoffKind? Console = null);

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
            // Get-Process leaves out the processor time of what belongs to somebody else.
            "Get-CimInstance Win32_Process | Sort-Object WorkingSetSize -Descending | Select-Object -First 15 Name,@{n='Id';e={$_.ProcessId}},@{n='MemoryMB';e={[math]::Round($_.WorkingSetSize/1MB)}},@{n='CPU';e={[math]::Round(($_.KernelModeTime+$_.UserModeTime)/1e7,1)}} | Format-Table -AutoSize | Out-String -Width 160"),
        Ps("StoppedServices", CommandCategory.System,
            "Get-CimInstance Win32_Service | Where-Object { $_.StartMode -eq 'Auto' -and $_.State -ne 'Running' } | Select-Object Name,DisplayName,State | Format-Table -AutoSize | Out-String -Width 160"),
        Ps("RecentErrors", CommandCategory.System,
            "try { $found = @(Get-WinEvent -FilterHashtable @{LogName='System';Level=1,2;StartTime=(Get-Date).AddDays(-1)} -MaxEvents 40 -ErrorAction Stop) } catch { if ($_.FullyQualifiedErrorId -notlike 'NoMatchingEventsFound*') { throw }; $found = @() }; if ($found) { $found | Select-Object TimeCreated,Id,ProviderName | Format-Table -AutoSize | Out-String -Width 160 } else { 'No critical or error events in the System log in the last 24 hours.' }"),
        Cmd("Users", CommandCategory.System, "quser.exe", ""),
        Ps("Updates", CommandCategory.System,
            "Get-HotFix | Sort-Object InstalledOn -Descending | Select-Object -First 25 HotFixID,Description,InstalledOn | Format-Table -AutoSize | Out-String -Width 160"),

        Cmd("WhoAmI", CommandCategory.Identity, "whoami.exe", "/all"),
        Cmd("GpResult", CommandCategory.Identity, "gpresult.exe", "/r /scope user") with { TargetArguments = ["/r", "/scope", "computer"] },
        Cmd("GpUpdate", CommandCategory.Identity, "gpupdate.exe", "/force", changes: true) with { TargetArguments = ["/target:computer", "/force"] },
        // On a target these are the computer's own tickets (logon session 0x3e7). Purging them picks up new group memberships.
        Cmd("Klist", CommandCategory.Identity, "klist.exe", "") with { TargetArguments = ["-li", "0x3e7"], ReadsSystemsOwn = true },
        Cmd("KlistPurge", CommandCategory.Identity, "klist.exe", "purge", changes: true) with { TargetArguments = ["-li", "0x3e7", "purge"], ReadsSystemsOwn = true },
        Cmd("DsRegCmd", CommandCategory.Identity, "dsregcmd.exe", "/status"),
        Cmd("TimeSync", CommandCategory.Identity, "w32tm.exe", "/query /status"),

        Cmd("SfcScan", CommandCategory.Repair, "sfc.exe", "/scannow", admin: true, changes: true) with { PrintsUnicode = true },
        Cmd("DismCheck", CommandCategory.Repair, "dism.exe", "/Online /Cleanup-Image /CheckHealth", admin: true),
        Cmd("DismRestore", CommandCategory.Repair, "dism.exe", "/Online /Cleanup-Image /RestoreHealth", admin: true, changes: true),
        Cmd("DismCleanup", CommandCategory.Repair, "dism.exe", "/Online /Cleanup-Image /StartComponentCleanup", admin: true, changes: true),
        Cmd("ChkdskScan", CommandCategory.Repair, "chkdsk.exe", "C: /scan", admin: true),
        Ps("RestartSpooler", CommandCategory.Repair, "Restart-Service -Name Spooler -Force; Get-Service -Name Spooler | Format-Table -AutoSize | Out-String", admin: true, changes: true),

        Cmd("BitLockerStatus", CommandCategory.Security, "manage-bde.exe", "-status", admin: true),
        Ps("Defender", CommandCategory.Security,
            "Get-MpComputerStatus | Select-Object AMServiceEnabled,RealTimeProtectionEnabled,AntivirusSignatureLastUpdated,QuickScanEndTime | Format-List | Out-String"),
        Ps("LocalAdmins", CommandCategory.Security,
            "Get-LocalGroupMember -SID 'S-1-5-32-544' | Select-Object Name,ObjectClass,PrincipalSource | Format-Table -AutoSize | Out-String -Width 160"),

        Ps("ClientServices", CommandCategory.Management,
            "Get-Service | Where-Object { 'CcmExec','BESClient','IntuneManagementExtension','wuauserv','BITS' -contains $_.Name } | Select-Object Name,Status,StartType | Format-Table -AutoSize | Out-String"),
        Ps("SccmMachinePolicy", CommandCategory.Management,
            "Invoke-CimMethod -Namespace 'root/ccm' -ClassName SMS_Client -MethodName TriggerSchedule -Arguments @{sScheduleID='{00000000-0000-0000-0000-000000000021}'} | Format-List | Out-String",
            admin: true, changes: true),
        Ps("RestartIntune", CommandCategory.Management,
            "Restart-Service -Name IntuneManagementExtension -Force; Get-Service -Name IntuneManagementExtension | Format-Table -AutoSize | Out-String", admin: true, changes: true),

        Cmd("Ping", CommandCategory.RemoteTarget, "ping.exe", "-n 4 {target}"),
        Cmd("Tracert", CommandCategory.RemoteTarget, "tracert.exe", "-d -h 20 {target}"),
        Cmd("NsLookup", CommandCategory.RemoteTarget, "nslookup.exe", "{target}") with { KeepsTargetName = true },
        Cmd("Ports", CommandCategory.RemoteTarget, PortTest.Name, "{target} 135 445 3389 5985 5986")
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
        new("SystemProperties", "control.exe", "system"),
        new("DiskCleanup", "cleanmgr.exe")
    ];

    private static ToolView List(string name, string list) => new(name, List: list);
    private static TargetTool Tool(string id, string list, HandoffKind? console = null) => new(id, [List("Tool_" + id, list)], Console: console);
    private static TargetTool Tool(string id, ToolPanel panel, HandoffKind? console = null, string? command = null) => new(id, [new("Tool_" + id, panel)], command, console);

    private static readonly ToolView[] UserViews = [List("View_Users", "Users"), List("View_Groups", "Groups")];

    /// <summary>Every tool above, in a window of BerAdmin, and what makes sense only on a connected target.</summary>
    public static IReadOnlyList<TargetTool> TargetTools { get; } =
    [
        new("ComputerManagement",
        [
            List("Tool_TaskScheduler", "Tasks"), new("Tool_EventViewer", ToolPanel.Events),
            List("View_Shares", "Shares"), List("View_ShareSessions", "ShareSessions"), List("View_OpenFiles", "OpenFiles"), .. UserViews,
            new("Tool_ResourceMonitor", ToolPanel.Resources), List("Tool_DeviceManager", "Devices"), List("Tool_DiskManagement", "Disks"), List("Tool_Services", "Services")
        ], Console: HandoffKind.ComputerManagement),
        Tool("Services", "Services", HandoffKind.ServiceConsole),
        Tool("EventViewer", ToolPanel.Events, HandoffKind.EventViewer),
        Tool("TaskScheduler", "Tasks"),
        Tool("Registry", ToolPanel.Registry, HandoffKind.Registry),
        new("LocalUsers", UserViews, Console: HandoffKind.LocalUsers),
        Tool("ProgramsAndFeatures", "Applications"),
        Tool("TaskManager", "Processes"),
        Tool("ResourceMonitor", ToolPanel.Resources),
        Tool("Files", ToolPanel.Files),
        Tool("DeviceManager", "Devices"),
        Tool("DiskManagement", "Disks"),
        Tool("NetworkConnections", "Adapters"),
        Tool("Firewall", "Firewall"),
        Tool("Certificates", "Certificates"),
        new("GroupPolicy", [List("Tool_ComputerPolicies", "ComputerPolicies"), List("Tool_UserPolicies", "UserPolicies"), List("Tool_PolicyObjects", "PolicyObjects")], Console: HandoffKind.GroupPolicy),
        new("SystemInformation",
        [
            List("View_Summary", "System"), List("View_Memory", "Memory"), List("View_Displays", "Displays"), List("Tool_DiskManagement", "Disks"), List("Tool_NetworkConnections", "Adapters"),
            List("View_Printers", "Printers"), List("Tool_DeviceManager", "Devices"), List("View_Drivers", "Drivers"), List("Tool_Services", "Services"), List("Tool_TaskManager", "Processes"),
            List("View_Startup", "Startup"), List("View_Variables", "Variables"), List("View_Updates", "Updates")
        ], Console: HandoffKind.SystemInformation),
        Tool("SystemProperties", "System"),
        Tool("DiskCleanup", ToolPanel.Command, command: "DismCleanup"),
        // Windows offers no way to show this one inside another program.
        new("RemoteAssistance", [], Console: HandoffKind.RemoteAssistance)
    ];

    public static TargetTool TargetTool(string id) => TargetTools.First(t => t.Id == id);

    public static ReadyCommand Command(string id) => Commands.First(c => c.Id == id);
}
