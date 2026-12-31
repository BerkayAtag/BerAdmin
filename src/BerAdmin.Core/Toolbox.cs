namespace BerAdmin.Core;

public enum CommandCategory { Network, System, Disk, Identity, Repair, Security, Management, RemoteTarget }

/// <summary>A fixed command shipped with BerAdmin. Only the validated target name is ever inserted.</summary>
public sealed record ReadyCommand(string Id, CommandCategory Category, string Program, string[] Arguments,
    bool NeedsElevation = false, bool ChangesSystem = false)
{
    public const string TargetToken = "{target}";
    public bool NeedsTarget => Arguments.Any(a => a.Contains(TargetToken, StringComparison.Ordinal));
    public bool IsPowerShell => Program == "powershell.exe";
    /// <summary>BerAdmin's own. See <see cref="PortTest"/>.</summary>
    public bool IsPortTest => Program == PortTest.Name;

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
    public bool ShowsProgress => Category is CommandCategory.Repair or CommandCategory.Disk && !IsPowerShell;

    /// <summary>Looking through a whole disk or repairing Windows can take the better part of an hour.</summary>
    public bool TakesLong { get => field || Category is CommandCategory.Repair or CommandCategory.Disk; init; }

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
public enum ToolPanel { List, Files, Resources, Events, Registry, Script, Command }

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

    /// <summary>The rows of a table, as wide as an output is.</summary>
    private const string Table = " | Format-Table -AutoSize | Out-String -Width 160";

    /// <summary>Looks into an event log. Nothing found is an answer, a log that cannot be read is an error.</summary>
    /// <param name="wanted">What Get-WinEvent looks for.</param>
    /// <param name="show">What becomes of the events that were found, as $found.</param>
    private static string Events(string wanted, int most, string show, string none) =>
        "try { $found = @(Get-WinEvent -FilterHashtable @{" + wanted + "} -MaxEvents " + most + " -ErrorAction Stop) } catch { if ($_.FullyQualifiedErrorId -notlike 'NoMatching*') { throw }; $found = @() }; " +
        "if ($found) { " + show + " } else { '" + none + "' }";

    /// <summary>
    /// Has Defender do something and reads its state as $now. An update of Defender's own program starts its service anew,
    /// which cuts off whatever is being asked of it at that moment: the remote procedure call failed, or found nobody there.
    /// Then it is asked again. Any other error is one at once.
    /// </summary>
    private static string Defended(string work) =>
        "for ($i = 0; ; $i++) { try { " + work + " -ErrorAction Stop; $now = Get-MpComputerStatus -ErrorAction Stop; break } " +
        "catch { if ($i -ge 4 -or ($i -eq 0 -and $_.FullyQualifiedErrorId -notmatch '800706b[ae]')) { throw }; Start-Sleep 10 } }; ";

    /// <summary>What Windows itself does with drive C: after 'chkdsk C: /F' was answered with yes, also in a language that knows no Y.</summary>
    /// <param name="sectors">Looks at every sector as well, as /R does.</param>
    private static string Chkdsk(bool sectors) =>
        "$drive = Get-CimInstance Win32_Volume | Where-Object { $_.DriveLetter -eq 'C:' }; " +
        "$code = (Invoke-CimMethod -InputObject $drive -MethodName Chkdsk -Arguments @{FixErrors=$true;RecoverBadSectors=$" + (sectors ? "true" : "false") +
        ";VigorousIndexCheck=$true;SkipFolderCycle=$false;ForceDismount=$false;OkToRunAtBootUp=$true}).ReturnValue; " +
        "switch ($code) { 0 { 'Drive C: was checked and repaired.' } 1 { 'Drive C: will be checked and repaired at the next restart.' } default { throw ('Windows did not take the check of drive C: (code ' + $code + ').') } }";

    /// <summary>What Windows does before it starts, and how a check of one drive looks there.</summary>
    private const string PlannedCheck = "*autochk*\\??\\*", SessionManager = "HKLM:\\SYSTEM\\CurrentControlSet\\Control\\Session Manager";

    public static IReadOnlyList<ReadyCommand> Commands { get; } =
    [
        Cmd("IpConfig", CommandCategory.Network, "ipconfig.exe", "/all"),
        Cmd("FlushDns", CommandCategory.Network, "ipconfig.exe", "/flushdns", changes: true),
        Cmd("Netstat", CommandCategory.Network, "netstat.exe", "-ano"),
        Cmd("Routes", CommandCategory.Network, "route.exe", "print"),
        Cmd("Arp", CommandCategory.Network, "arp.exe", "-a"),
        Cmd("Proxy", CommandCategory.Network, "netsh.exe", "winhttp show proxy"),
        Cmd("Firewall", CommandCategory.Network, "netsh.exe", "advfirewall show allprofiles state"),
        Ps("ListeningPorts", CommandCategory.Network,
            "$names = @{}; Get-Process | ForEach-Object { $names[$_.Id] = $_.ProcessName }; Get-NetTCPConnection -State Listen | Sort-Object LocalPort,LocalAddress | " +
            "Select-Object LocalPort,LocalAddress,@{n='Id';e={$_.OwningProcess}},@{n='Program';e={$names[[int]$_.OwningProcess]}}" + Table),
        Cmd("Wifi", CommandCategory.Network, "netsh.exe", "wlan show interfaces"),
        Cmd("RegisterDns", CommandCategory.Network, "ipconfig.exe", "/registerdns", admin: true, changes: true),
        Cmd("WinsockReset", CommandCategory.Network, "netsh.exe", "winsock reset", admin: true, changes: true),

        Cmd("SystemInfo", CommandCategory.System, "systeminfo.exe", ""),
        Ps("PendingReboot", CommandCategory.System,
            "$why = @(); $session = Get-ItemProperty '" + SessionManager + "'; $name = 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\ComputerName\\'; " +
            "if (Test-Path 'HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Component Based Servicing\\RebootPending') { $why += 'Windows components' }; " +
            "if (Test-Path 'HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\WindowsUpdate\\Auto Update\\RebootRequired') { $why += 'Windows Update' }; " +
            "$files = @($session.PendingFileRenameOperations | Where-Object { $_ }).Count; if ($files) { $why += 'Files in use that will be replaced or deleted: ' + $files }; " +
            "if (@($session.BootExecute) -like '" + PlannedCheck + "') { $why += 'Disk check' }; " +
            "$next = (Get-ItemProperty ($name + 'ComputerName')).ComputerName; if ($next -ne (Get-ItemProperty ($name + 'ActiveComputerName')).ComputerName) { $why += 'New computer name: ' + $next }; " +
            "'Last start: ' + (Get-CimInstance Win32_OperatingSystem).LastBootUpTime; if ($why) { 'Waiting for a restart:'; $why | ForEach-Object { '  ' + $_ } } else { 'Nothing waits for a restart.' }"),
        Ps("BootHistory", CommandCategory.System, Events("LogName='System';ProviderName='EventLog','User32','Microsoft-Windows-Kernel-Power';Id=41,1074,6005,6006,6008;StartTime=(Get-Date).AddDays(-30)", 60,
            "$found | Select-Object TimeCreated,Id,@{n='Event';e={($_.Message -split '[\\r\\n]')[0]}} | Format-Table -AutoSize -Wrap | Out-String -Width 160", "No start or shutdown is recorded in the last 30 days.")),
        Ps("BlueScreens", CommandCategory.System, Events("LogName='System';ProviderName='Microsoft-Windows-WER-SystemErrorReporting';Id=1001", 20,
            "$found | Select-Object TimeCreated,@{n='Event';e={($_.Message -split '[\\r\\n]')[0]}} | Format-Table -AutoSize -Wrap | Out-String -Width 160", "The System log holds no blue screen.") +
            "; $dumps = @(Get-ChildItem ($env:SystemRoot + '\\Minidump') -Filter *.dmp -ErrorAction SilentlyContinue); if ($dumps) { $dumps | Sort-Object LastWriteTime -Descending | Select-Object LastWriteTime,Length,FullName" + Table + " }"),
        Ps("AppCrashes", CommandCategory.System, Events("LogName='Application';ProviderName='Application Error','Application Hang';Id=1000,1002;StartTime=(Get-Date).AddDays(-7)", 50,
            "$found | Select-Object TimeCreated,@{n='What';e={if ($_.Id -eq 1000) {'crashed'} else {'stopped responding'}}},@{n='Program';e={$_.Properties[0].Value}},@{n='Version';e={$_.Properties[1].Value}},@{n='Module';e={if ($_.Id -eq 1000) {$_.Properties[3].Value}}}" + Table, "No program has crashed or stopped responding in the last 7 days.")),
        Ps("ProblemDevices", CommandCategory.System,
            "$found = @(Get-CimInstance Win32_PnPEntity -Filter 'ConfigManagerErrorCode <> 0'); if ($found) { $found | Select-Object Name,@{n='Code';e={$_.ConfigManagerErrorCode}},PNPDeviceID" + Table + " } else { 'No device reports a problem.' }"),
        Ps("Activation", CommandCategory.System,
            "Get-CimInstance SoftwareLicensingProduct -Filter 'PartialProductKey IS NOT NULL' | Select-Object Name,Description,PartialProductKey," +
            "@{n='Status';e={('Unlicensed','Licensed','Grace period','Grace period','Not genuine','Notification','Grace period')[[int]$_.LicenseStatus]}},@{n='DaysLeft';e={[math]::Round($_.GracePeriodRemaining/1440)}} | Format-List | Out-String -Width 160"),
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

        Cmd("Restart", CommandCategory.System, "shutdown.exe", "/r /t 120", changes: true),
        Cmd("RestartCancel", CommandCategory.System, "shutdown.exe", "/a", changes: true),

        Ps("Volumes", CommandCategory.Disk,
            "Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3' | Select-Object DeviceID,VolumeName,@{n='SizeGB';e={[math]::Round($_.Size/1GB,1)}},@{n='FreeGB';e={[math]::Round($_.FreeSpace/1GB,1)}} | Format-Table -AutoSize | Out-String -Width 160"),
        Ps("DiskHealth", CommandCategory.Disk,
            "Get-PhysicalDisk | ForEach-Object { $more = $_ | Get-StorageReliabilityCounter -ErrorAction SilentlyContinue; $_ | Select-Object FriendlyName,MediaType,@{n='SizeGB';e={[math]::Round($_.Size/1GB)}},HealthStatus,OperationalStatus," +
            "@{n='WearPercent';e={$more.Wear}},@{n='TemperatureC';e={$more.Temperature}},@{n='PowerOnHours';e={$more.PowerOnHours}},@{n='ReadErrors';e={$more.ReadErrorsTotal}},@{n='WriteErrors';e={$more.WriteErrorsTotal}} } | Format-List | Out-String -Width 160", admin: true),
        Cmd("ChkdskScan", CommandCategory.Disk, "chkdsk.exe", "C: /scan", admin: true),
        Ps("ChkdskAll", CommandCategory.Disk,
            "Get-Volume | Where-Object { $_.DriveType -eq 'Fixed' -and $_.DriveLetter -and $_.FileSystem -eq 'NTFS' } | Sort-Object DriveLetter | ForEach-Object { [string]$_.DriveLetter + ': ' + (Repair-Volume -DriveLetter $_.DriveLetter -Scan) }", admin: true),
        Ps("ChkdskRepair", CommandCategory.Disk, Chkdsk(sectors: false), admin: true, changes: true),
        Ps("ChkdskSurface", CommandCategory.Disk, Chkdsk(sectors: true), admin: true, changes: true),
        Ps("ChkdskCancel", CommandCategory.Disk,
            "$key = '" + SessionManager + "'; $all = @((Get-ItemProperty $key).BootExecute); $keep = @($all | Where-Object { $_ -notlike '" + PlannedCheck + "' }); if ($keep.Count -eq $all.Count) { 'No disk check is planned.' } " +
            "else { if (-not $keep) { $keep = @('autocheck autochk *') }; Set-ItemProperty $key -Name BootExecute -Value ([string[]]$keep); 'The planned disk check was taken back.' }", admin: true, changes: true),
        Ps("ChkdskLog", CommandCategory.Disk, Events("LogName='Application';ProviderName='Chkdsk','Microsoft-Windows-Wininit';Id=1001,26212,26214,26226,26228", 3,
            "$found | ForEach-Object { [string]$_.TimeCreated; $_.Message; '' }", "The Application log holds no result of a disk check.")),

        Cmd("WhoAmI", CommandCategory.Identity, "whoami.exe", "/all"),
        Cmd("GpResult", CommandCategory.Identity, "gpresult.exe", "/r /scope user") with { TargetArguments = ["/r", "/scope", "computer"] },
        Cmd("GpUpdate", CommandCategory.Identity, "gpupdate.exe", "/force", changes: true) with { TargetArguments = ["/target:computer", "/force"] },
        // On a target these are the computer's own tickets (logon session 0x3e7). Purging them picks up new group memberships.
        Cmd("Klist", CommandCategory.Identity, "klist.exe", "") with { TargetArguments = ["-li", "0x3e7"], ReadsSystemsOwn = true },
        Cmd("KlistPurge", CommandCategory.Identity, "klist.exe", "purge", changes: true) with { TargetArguments = ["-li", "0x3e7", "purge"], ReadsSystemsOwn = true },
        Cmd("DsRegCmd", CommandCategory.Identity, "dsregcmd.exe", "/status"),
        Cmd("TimeSync", CommandCategory.Identity, "w32tm.exe", "/query /status"),

        Cmd("TimeResync", CommandCategory.Identity, "w32tm.exe", "/resync /rediscover", admin: true, changes: true),
        Ps("SecureChannel", CommandCategory.Identity,
            "$computer = Get-CimInstance Win32_ComputerSystem; if (-not $computer.PartOfDomain) { 'This computer belongs to no domain. Workgroup: ' + $computer.Domain } else { 'Domain: ' + $computer.Domain; " +
            "if (Test-ComputerSecureChannel) { 'The trust relationship with the domain works.' } else { 'The trust relationship with the domain is broken.' }; " +
            "Get-CimInstance Win32_NTDomain | Where-Object { $_.DomainControllerName } | Select-Object DomainName,DomainControllerName,DcSiteName,ClientSiteName | Format-List | Out-String }", admin: true),

        Cmd("SfcScan", CommandCategory.Repair, "sfc.exe", "/scannow", admin: true, changes: true) with { PrintsUnicode = true },
        Cmd("DismCheck", CommandCategory.Repair, "dism.exe", "/Online /Cleanup-Image /CheckHealth", admin: true),
        Cmd("DismScan", CommandCategory.Repair, "dism.exe", "/Online /Cleanup-Image /ScanHealth", admin: true),
        Cmd("DismRestore", CommandCategory.Repair, "dism.exe", "/Online /Cleanup-Image /RestoreHealth", admin: true, changes: true),
        Cmd("DismAnalyze", CommandCategory.Repair, "dism.exe", "/Online /Cleanup-Image /AnalyzeComponentStore", admin: true),
        Cmd("DismCleanup", CommandCategory.Repair, "dism.exe", "/Online /Cleanup-Image /StartComponentCleanup", admin: true, changes: true),
        Ps("RestartSpooler", CommandCategory.Repair, "Restart-Service -Name Spooler -Force; Get-Service -Name Spooler | Format-Table -AutoSize | Out-String", admin: true, changes: true),
        Ps("PrintQueueClear", CommandCategory.Repair,
            "$folder = (Get-ItemProperty 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\Print\\Printers').DefaultSpoolDirectory; if (-not $folder) { $folder = [Environment]::SystemDirectory + '\\spool\\PRINTERS' }; Stop-Service -Name Spooler -Force; " +
            "try { $files = @(Get-ChildItem -LiteralPath $folder -File -Force | Where-Object { '.SPL','.SHD','.TMP' -contains $_.Extension }); $files | Remove-Item -Force; 'Deleted from the print queue: ' + $files.Count + ' files' } finally { Start-Service -Name Spooler }; " +
            "Get-Service -Name Spooler | Format-Table -AutoSize | Out-String", admin: true, changes: true),
        Ps("PendingUpdates", CommandCategory.Repair,
            "$found = @((New-Object -ComObject Microsoft.Update.Session).CreateUpdateSearcher().Search('IsInstalled=0 and IsHidden=0').Updates | ForEach-Object { $_ }); " +
            "if ($found) { $found | Select-Object @{n='KB';e={@($_.KBArticleIDs | ForEach-Object { 'KB' + $_ }) -join ', '}},@{n='Downloaded';e={$_.IsDownloaded}},Title" + Table + " } else { 'Windows Update has nothing to install.' }"),
        Ps("UpdateReset", CommandCategory.Repair,
            "$folder = $env:SystemRoot + '\\SoftwareDistribution'; $aside = 'SoftwareDistribution.old-' + (Get-Date -Format yyyyMMddHHmmss); $ran = @(Get-Service -Name UsoSvc,wuauserv,BITS -ErrorAction SilentlyContinue | Where-Object { $_.Status -eq 'Running' }); " +
            // A service that has just ended still holds its files for a moment.
            "try { for ($i = 0; ; $i++) { try { Stop-Service -Name UsoSvc,wuauserv,BITS -Force -ErrorAction Stop; Rename-Item $folder $aside -ErrorAction Stop; break } catch { if ($i -ge 9) { throw }; Start-Sleep 2 } } } finally { $ran | Start-Service }; " +
            "'The store of Windows Update starts afresh. The old one can be deleted: ' + $env:SystemRoot + '\\' + $aside; Get-Service -Name wuauserv,BITS | Format-Table -AutoSize | Out-String", admin: true, changes: true),

        Cmd("BitLockerStatus", CommandCategory.Security, "manage-bde.exe", "-status", admin: true),
        Ps("Defender", CommandCategory.Security,
            "Get-MpComputerStatus | Select-Object AMServiceEnabled,RealTimeProtectionEnabled,AntivirusSignatureLastUpdated,QuickScanEndTime | Format-List | Out-String"),
        Ps("LocalAdmins", CommandCategory.Security,
            "Get-LocalGroupMember -SID 'S-1-5-32-544' | Select-Object Name,ObjectClass,PrincipalSource | Format-Table -AutoSize | Out-String -Width 160"),

        Ps("DefenderUpdate", CommandCategory.Security,
            Defended("Update-MpSignature") + "$now | Select-Object AntivirusSignatureVersion,AntivirusSignatureLastUpdated | Format-List | Out-String", admin: true, changes: true) with { TakesLong = true },
        Ps("DefenderScan", CommandCategory.Security,
            Defended("Start-MpScan -ScanType QuickScan") + "$now | Select-Object QuickScanStartTime,QuickScanEndTime | Format-List | Out-String; $found = @(Get-MpThreatDetection); " +
            "if ($found) { $found | Sort-Object InitialDetectionTime -Descending | Select-Object InitialDetectionTime,ActionSuccess,Resources | Format-List | Out-String -Width 160 } else { 'Defender has found no threat.' }", admin: true, changes: true) with { TakesLong = true },
        Ps("DeviceSecurity", CommandCategory.Security,
            "$tpm = Get-CimInstance Win32_Tpm -Namespace root/cimv2/Security/MicrosoftTpm -ErrorAction SilentlyContinue; if ($tpm) { 'TPM: version ' + ([string]$tpm.SpecVersion).Split(',')[0] + ', enabled ' + $tpm.IsEnabled_InitialValue + ', activated ' + $tpm.IsActivated_InitialValue } else { 'TPM: none' }; " +
            "$boot = Get-ItemProperty 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\SecureBoot\\State' -ErrorAction SilentlyContinue; 'Secure Boot: ' + $(if ($boot) { ('off','on')[[int]$boot.UEFISecureBootEnabled] } else { 'not offered by this firmware' }); " +
            "$guard = Get-CimInstance Win32_DeviceGuard -Namespace root/Microsoft/Windows/DeviceGuard -ErrorAction SilentlyContinue; if ($guard) { 'Virtualization-based security: ' + ('off','enabled, not running','running')[[int]$guard.VirtualizationBasedSecurityStatus]; " +
            "'Credential Guard: ' + ('off','running')[[int]($guard.SecurityServicesRunning -contains 1)]; 'Memory integrity: ' + ('off','running')[[int]($guard.SecurityServicesRunning -contains 2)] }", admin: true),
        Ps("FailedLogons", CommandCategory.Security,
            "$why = @{'C0000064'='no such account';'C000006A'='wrong password';'C0000234'='locked out';'C0000072'='disabled';'C0000071'='password expired';'C0000193'='account expired';'C0000224'='password must be changed';'C000015B'='this kind of logon is not granted'}; " +
            Events("LogName='Security';Id=4625;StartTime=(Get-Date).AddDays(-7)", 60,
                "$found | ForEach-Object { $p = $_.Properties; $code = '{0:X8}' -f $p[9].Value; if (-not $why[$code]) { $code = '{0:X8}' -f $p[7].Value }; $_ | Select-Object TimeCreated,@{n='Account';e={[string]$p[6].Value + '\\' + $p[5].Value}},@{n='From';e={([string]$p[13].Value + ' ' + $p[19].Value).Trim()}},@{n='Type';e={$p[10].Value}}," +
                "@{n='Reason';e={if ($why[$code]) { $why[$code] } else { $code }}} }" + Table, "No failed sign-in is recorded in the last 7 days."), admin: true),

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
        new("DiskTrouble", ["Volumes", "DiskHealth", "ChkdskScan", "ChkdskRepair", "ChkdskLog"]),
        new("Restarts", ["BootHistory", "BlueScreens", "AppCrashes", "ProblemDevices"]),
        new("Printer", ["StoppedServices", "RestartSpooler", "PrintQueueClear"]),
        new("GroupPolicy", ["TimeSync", "SecureChannel", "GpResult", "GpUpdate", "Klist"]),
        new("WindowsDamaged", ["DismCheck", "DismRestore", "SfcScan"]),
        new("WindowsUpdate", ["PendingReboot", "PendingUpdates", "UpdateReset"]),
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
        Tool("PowerShellIse", ToolPanel.Script),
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
