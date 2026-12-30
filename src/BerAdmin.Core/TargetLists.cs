using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BerAdmin.Core;

/// <param name="Key">The localized heading.</param>
/// <param name="Number">Sorted as a number.</param>
/// <param name="Id">A number that names something, so it is shown without separators.</param>
/// <param name="Detail">Too much for the list; shown when a row is opened.</param>
public sealed record ListColumn(string Key, double Width = 140, bool Number = false, bool Id = false, bool Detail = false);

/// <summary>A value that BerAdmin itself puts into a list, so it follows the language.</summary>
public sealed record Word(string Key)
{
    /// <summary>Set by the app, which has the texts.</summary>
    public static Func<string, string> Translate { get; set; } = key => key;
    public override string ToString() => Translate(Key);
}

/// <param name="Hidden">Shown only on request.</param>
public sealed record ListRow(object?[] Cells, bool Hidden = false)
{
    /// <summary>For the grid, which binds its columns by position.</summary>
    public object? this[int column] => Cells[column];
    /// <summary>The same for sorting: Windows' own texts and BerAdmin's words share a column, and only like can be compared with like.</summary>
    public SortKeys Sort => new(Cells);

    public readonly record struct SortKeys(object?[] Cells)
    {
        public object? this[int column] => Cells[column] is Word word ? word.ToString() : Cells[column];
    }
}

/// <summary>A complete answer and the target's name as it reports it itself.</summary>
/// <param name="Empty">The key of the message that explains why there is no row.</param>
/// <param name="Said">What Windows said about it.</param>
public sealed record Listing(string Machine, ListRow[] Rows, string? Empty = null, string Said = "");

/// <summary>Which entries of an event log are wanted.</summary>
public enum EventKind { Problems, Errors, All, AuditFailures }

/// <summary>
/// A list from the target. Reading it changes nothing there; what can be done with a row is in
/// <see cref="RowActions"/>. Only Windows PowerShell and what Windows itself keeps is asked.
/// </summary>
/// <param name="Read">Reads an answer that is not simply rows.</param>
public sealed record TargetList(string Id, ListColumn[] Columns, string Body, Func<string, Listing>? Read = null)
{
    private sealed record Answer(string Machine, string?[][] Rows);

    /// <summary>A cut or foreign answer is refused as a whole; a short list must never pass for the full one.</summary>
    public Listing Parse(string json)
    {
        if (Read is not null) return Read(json);
        Answer? answer;
        try { answer = JsonSerializer.Deserialize<Answer>(json, JsonSerializerOptions.Strict); }
        catch (JsonException e) { throw new FormatException("Invalid list.", e); }
        if (answer is null || string.IsNullOrWhiteSpace(answer.Machine) || answer.Rows is null || answer.Rows.Any(r => r?.Length != Columns.Length))
            throw new FormatException("Incomplete list.");
        return new(answer.Machine, answer.Rows.Select(row => new ListRow(row.Select((text, i) => Cell(text, Columns[i])).ToArray())).ToArray());
    }

    private static object? Cell(string? text, ListColumn column) => !column.Number ? text?.Trim() ?? ""
        : decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var number) ? number : null;

    /// <summary>Names and their values, one for each row. Opening one shows them all.</summary>
    public bool IsSheet => Columns is [{ Key: "ItemName" }, { Key: "ItemValue" }];

    /// <summary>What the list shows for a search text: every word must appear somewhere in the row.</summary>
    public static bool Matches(ListRow row, string search, bool hidden, CultureInfo culture) => (hidden || !row.Hidden) &&
        search.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word => row.Cells.Any(cell =>
            culture.CompareInfo.IndexOf(Convert.ToString(cell, culture) ?? "", word, CompareOptions.IgnoreCase) >= 0));
}

public static partial class TargetLists
{
    /// <summary>Each list calls Row once for a line; numbers are written the same way on every system language.</summary>
    private static string Body(string script) => Lines().Replace("""
        $ErrorActionPreference = 'Stop';
        $rows = New-Object System.Collections.ArrayList;
        function Row { [void]$rows.Add([object[]]@($args | ForEach-Object { [Convert]::ToString($_, [Globalization.CultureInfo]::InvariantCulture) })) };
        function Day($date) { if ($date) { $date.ToString('yyyy-MM-dd HH:mm') } else { '' } };

        """ + script + """

        ConvertTo-Json -Compress -Depth 3 -InputObject @{ Machine = [Environment]::MachineName; Rows = [object[]]$rows.ToArray() }
        """, " ").Trim();

    [GeneratedRegex(@"\s*\n\s*")]
    private static partial Regex Lines();

    private static ListColumn More(string key) => new(key, Detail: true);

    public static TargetList Applications { get; } = new("Applications",
        [new("ItemName", 270), new("Version", 110), new("Publisher", 170), new("InstallDate", 95), new("SizeMb", 85, true), new("Scope", 90), new("UninstallCommand", 420),
         More("QuietUninstall"), More("ChangeCommand"), More("InstallFolder"), More("InstallSource"), More("SupportLink"), More("Comments"), More("RegistryKey")],
        InstalledApps.Body, json => InstalledApps.Parse(json).ToListing());

    public static TargetList Processes { get; } = new("Processes",
        [new("ItemName", 220), new("ProcessId", 80, true, true), new("MemoryMb", 110, true), new("CpuSeconds", 110, true), new("Account", 190), new("StartedAt", 130), new("FilePath", 420),
         More("CommandLine"), More("ParentProcess"), More("SessionId"), More("Threads"), More("Handles"), More("FileDescription"), More("FileVersion"), More("Publisher")],
        Body("""
            $more = @{};
            Get-CimInstance Win32_Process -Property ProcessId, ExecutablePath, CommandLine, ParentProcessId, SessionId, ThreadCount, HandleCount, KernelModeTime, UserModeTime, CreationDate | ForEach-Object { $more[[int]$_.ProcessId] = $_ };
            $list = try { Get-Process -IncludeUserName } catch { Get-Process };
            $files = @{};
            $list | Sort-Object WorkingSet64 -Descending | ForEach-Object {
                $wmi = $more[$_.Id]; $path = [string]$wmi.ExecutablePath;
                $cpu = if ($wmi) { [Math]::Round(($wmi.KernelModeTime + $wmi.UserModeTime) / 1e7, 1) } else { '' };
                $start = Day $wmi.CreationDate;
                if ($path -and !$files.ContainsKey($path)) { $files[$path] = try { [Diagnostics.FileVersionInfo]::GetVersionInfo($path) } catch { $null } };
                $file = if ($path) { $files[$path] } else { $null };
                Row $_.ProcessName $_.Id ([Math]::Round($_.WorkingSet64 / 1MB, 1)) $cpu $_.UserName $start $path $wmi.CommandLine $wmi.ParentProcessId $wmi.SessionId $wmi.ThreadCount $wmi.HandleCount $file.FileDescription $file.FileVersion $file.CompanyName
            };
            """));

    public static TargetList Services { get; } = new("Services",
        [new("DisplayName", 300), new("ItemName", 190), new("ServiceState", 100), new("StartMode", 110), new("Account", 190), new("ProcessId", 80, true, true),
         More("Description"), More("FilePath"), More("ServiceType"), More("DelayedStart"), More("LastResult")],
        Body("""
            Get-CimInstance Win32_Service | Sort-Object DisplayName | ForEach-Object {
                Row $_.DisplayName $_.Name $_.State $_.StartMode $_.StartName $_.ProcessId $_.Description $_.PathName $_.ServiceType $_.DelayedAutoStart $_.ExitCode
            };
            """));

    public static TargetList Devices { get; } = new("Devices",
        [new("ItemName", 320), new("DeviceClass", 130), new("DeviceProblem", 90, true, true), new("Manufacturer", 180), new("DriverVersion", 130), new("DriverDate", 100), new("DeviceDriver", 120), new("DeviceId", 380),
         More("DriverProvider"), More("DriverInf"), More("DeviceStatus"), More("HardwareIds"), More("CompatibleIds"), More("ClassGuid")],
        Body("""
            $drivers = @{};
            try { Get-CimInstance Win32_PnPSignedDriver -Property DeviceID, DriverVersion, DriverDate, DriverProviderName, InfName | ForEach-Object { if ($_.DeviceID) { $drivers[$_.DeviceID] = $_ } } } catch { };
            Get-CimInstance Win32_PnPEntity | Sort-Object @{ e = { [int]($_.ConfigManagerErrorCode -eq 0) } }, PNPClass, Name | ForEach-Object {
                $driver = $drivers[[string]$_.DeviceID];
                $date = if ($driver.DriverDate) { $driver.DriverDate.ToString('yyyy-MM-dd') } else { '' };
                Row $_.Name $_.PNPClass $_.ConfigManagerErrorCode $_.Manufacturer $driver.DriverVersion $date $_.Service $_.DeviceID $driver.DriverProviderName $driver.InfName $_.Status ($_.HardwareID -join ', ') ($_.CompatibleID -join ', ') $_.ClassGuid
            };
            """));

    public static TargetList Disks { get; } = new("Disks",
        [new("Volume", 90), new("DiskNumber", 80, true, true), new("DiskModel", 230), new("VolumeLabel", 150), new("FileSystem", 90), new("SizeGb", 100, true), new("FreeGb", 100, true), new("DiskHealth", 110), new("PartitionType", 130),
         More("SerialNumber"), More("BusType"), More("MediaType"), More("PartitionStyle"), More("PartitionNumber"), More("DiskState"), More("Firmware"), More("VolumeId")],
        Body("""
            $volumes = @{}; $kinds = @{};
            Get-Volume | ForEach-Object { if ($_.UniqueId) { $volumes[$_.UniqueId] = $_ } };
            try { Get-PhysicalDisk | ForEach-Object { $kinds[[string]$_.DeviceId] = [string]$_.MediaType } } catch { };
            foreach ($disk in Get-Disk | Sort-Object Number) {
                $parts = @(Get-Partition -DiskNumber $disk.Number -ErrorAction SilentlyContinue);
                $kind = $kinds[[string]$disk.Number]; $serial = ([string]$disk.SerialNumber).Trim();
                if (!$parts) { Row '' $disk.Number $disk.FriendlyName '' '' ([Math]::Round($disk.Size / 1GB, 1)) '' $disk.HealthStatus $disk.OperationalStatus $serial $disk.BusType $kind $disk.PartitionStyle '' $disk.OperationalStatus $disk.FirmwareVersion '' };
                foreach ($part in $parts) {
                    $volume = $part.AccessPaths | Where-Object { $_ -and $volumes.ContainsKey($_) } | Select-Object -First 1 | ForEach-Object { $volumes[$_] };
                    $letter = if ([int]$part.DriveLetter) { [string]$part.DriveLetter + ':' } else { '' };
                    $free = if ($volume) { [Math]::Round($volume.SizeRemaining / 1GB, 1) } else { '' };
                    Row $letter $disk.Number $disk.FriendlyName $volume.FileSystemLabel $volume.FileSystem ([Math]::Round($part.Size / 1GB, 1)) $free $disk.HealthStatus $part.Type $serial $disk.BusType $kind $disk.PartitionStyle $part.PartitionNumber $disk.OperationalStatus $disk.FirmwareVersion $volume.UniqueId
                }
            };
            """));

    public static TargetList Adapters { get; } = new("Adapters",
        [new("ItemName", 190), new("AdapterModel", 270), new("ServiceState", 110), new("LinkSpeed", 100), new("IpAddress", 230), new("Gateway", 130), new("DnsServers", 200), new("MacAddress", 140), new("Dhcp", 70),
         More("SubnetMask"), More("DhcpServer"), More("LeaseObtained"), More("LeaseExpires"), More("DnsSuffix"), More("DriverVersion"), More("DriverDate"), More("Mtu"), More("InterfaceIndex")],
        Body("""
            $settings = @{};
            Get-CimInstance Win32_NetworkAdapterConfiguration | ForEach-Object { $settings[[int]$_.InterfaceIndex] = $_ };
            Get-NetAdapter | Sort-Object Status, Name | ForEach-Object {
                $ip = $settings[[int]$_.InterfaceIndex];
                Row $_.Name $_.InterfaceDescription $_.Status $_.LinkSpeed ($ip.IPAddress -join ', ') ($ip.DefaultIPGateway -join ', ') ($ip.DNSServerSearchOrder -join ', ') $_.MacAddress $ip.DHCPEnabled ($ip.IPSubnet -join ', ') $ip.DHCPServer (Day $ip.DHCPLeaseObtained) (Day $ip.DHCPLeaseExpires) $ip.DNSDomain $_.DriverVersion $_.DriverDate $_.MtuSize $_.InterfaceIndex
            };
            """));

    public static TargetList System { get; } = new("System",
        [new("ItemName", 260), new("ItemValue", 620)],
        Body("""
            $os = Get-CimInstance Win32_OperatingSystem; $pc = Get-CimInstance Win32_ComputerSystem; $bios = Get-CimInstance Win32_BIOS;
            $cpu = @(Get-CimInstance Win32_Processor); $version = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion';
            Row 'Computer' $pc.Name;
            Row 'Domain / workgroup' $pc.Domain;
            Row 'Domain member' $pc.PartOfDomain;
            Row 'Signed-in user' $pc.UserName;
            Row 'Windows' ($os.Caption + ' ' + $version.DisplayVersion);
            Row 'Build' ($os.BuildNumber + '.' + $version.UBR);
            Row 'Architecture' $os.OSArchitecture;
            Row 'Installed on' (Day $os.InstallDate);
            Row 'Last start' (Day $os.LastBootUpTime);
            Row 'Manufacturer' $pc.Manufacturer;
            Row 'Model' $pc.Model;
            Row 'Serial number' $bios.SerialNumber;
            Row 'BIOS' ($bios.SMBIOSBIOSVersion + ' ' + (Day $bios.ReleaseDate));
            Row 'Processor' (($cpu | ForEach-Object { $_.Name.Trim() }) -join ', ');
            Row 'Logical processors' $pc.NumberOfLogicalProcessors;
            Row 'Memory (GB)' ([Math]::Round($pc.TotalPhysicalMemory / 1GB, 1));
            Row 'Time zone' ([TimeZoneInfo]::Local.DisplayName);
            Row 'System language' ([Globalization.CultureInfo]::InstalledUICulture.Name);
            """));

    public static TargetList Firewall { get; } = new("Firewall",
        [new("ItemName", 330), new("Direction", 90), new("RuleAction", 90), new("Enabled", 80), new("Protocol", 90), new("LocalPorts", 130), new("RemoteAddresses", 150), new("Profiles", 160), new("FilePath", 300),
         More("Description"), More("RemotePorts"), More("LocalAddresses"), More("ServiceName"), More("InterfaceTypes"), More("RuleGroup")],
        Body("""
            $protocols = @{ 1 = 'ICMPv4'; 6 = 'TCP'; 17 = 'UDP'; 58 = 'ICMPv6'; 256 = '*' };
            $rules = (New-Object -ComObject HNetCfg.FwPolicy2).Rules;
            $rules | Sort-Object @{ e = { [int]!$_.Enabled } }, Direction, Name | ForEach-Object {
                $direction = if ($_.Direction -eq 1) { 'In' } else { 'Out' };
                $action = if ($_.Action -eq 1) { 'Allow' } else { 'Block' };
                $protocol = if ($protocols[[int]$_.Protocol]) { $protocols[[int]$_.Protocol] } else { $_.Protocol };
                $names = @(if ($_.Profiles -band 1) { 'Domain' }; if ($_.Profiles -band 2) { 'Private' }; if ($_.Profiles -band 4) { 'Public' }) -join ', ';
                Row $_.Name $direction $action $_.Enabled $protocol $_.LocalPorts $_.RemoteAddresses $names $_.ApplicationName $_.Description $_.RemotePorts $_.LocalAddresses $_.serviceName $_.InterfaceTypes $_.Grouping
            };
            """));

    public static TargetList Certificates { get; } = new("Certificates",
        [new("Subject", 320), new("Issuer", 280), new("ValidUntil", 130), new("DaysLeft", 90, true), new("PrivateKey", 90), new("Store", 80), new("Thumbprint", 320),
         More("FriendlyName"), More("DnsNames"), More("ValidFrom"), More("SerialNumber"), More("KeyUsage"), More("Signature"), More("PublicKey")],
        Body("""
            foreach ($store in 'My', 'Root', 'CA') {
                Get-ChildItem ('Cert:\LocalMachine\' + $store) | Sort-Object NotAfter | ForEach-Object {
                    $size = try { $_.PublicKey.Key.KeySize } catch { '' };
                    Row $_.Subject $_.Issuer (Day $_.NotAfter) ([Math]::Floor(($_.NotAfter - (Get-Date)).TotalDays)) $_.HasPrivateKey $store $_.Thumbprint $_.FriendlyName (@($_.DnsNameList | ForEach-Object { $_.Unicode }) -join ', ') (Day $_.NotBefore) $_.SerialNumber (@($_.EnhancedKeyUsageList | ForEach-Object { $_.FriendlyName + ' (' + $_.ObjectId + ')' }) -join ', ') $_.SignatureAlgorithm.FriendlyName ($_.PublicKey.Oid.FriendlyName + ' ' + $size)
                }
            };
            """));

    public static TargetList Tasks { get; } = new("Tasks",
        [new("ItemName", 280), new("TaskPath", 260), new("ServiceState", 90), new("LastRun", 130), new("NextRun", 130), new("LastResult", 100), new("Account", 160),
         More("TaskActions"), More("TaskTriggers"), More("Description"), More("Author"), More("RunLevel"), More("MissedRuns")],
        Body("""
            $states = 'Unknown', 'Disabled', 'Queued', 'Ready', 'Running';
            $kinds = 'Event', 'Once', 'Daily', 'Weekly', 'Monthly', 'Monthly', 'Idle', 'Registration', 'Startup', 'Logon', '', 'Session change', 'Custom';
            $service = New-Object -ComObject Schedule.Service; $service.Connect();
            function ReadTasks($folder) {
                foreach ($task in $folder.GetTasks(1)) {
                    $last = if ($task.LastRunTime.Year -gt 2000) { Day $task.LastRunTime } else { '' };
                    $next = if ($task.NextRunTime.Year -gt 2000) { Day $task.NextRunTime } else { '' };
                    $plan = $task.Definition;
                    $does = @($plan.Actions | ForEach-Object { if ($_.Type -eq 0) { ($_.Path + ' ' + $_.Arguments).Trim() } else { 'COM ' + $_.ClassId } }) -join '; ';
                    $when = @($plan.Triggers | ForEach-Object { ($kinds[[int]$_.Type] + ' ' + $_.StartBoundary).Trim() }) -join '; ';
                    $level = if ($plan.Principal.RunLevel -eq 1) { 'Highest' } else { 'Limited' };
                    Row $task.Name $folder.Path $states[$task.State] $last $next ('0x{0:X}' -f $task.LastTaskResult) $plan.Principal.UserId $does $when $plan.RegistrationInfo.Description $plan.RegistrationInfo.Author $level $task.NumberOfMissedRuns
                };
                foreach ($child in $folder.GetFolders(0)) { ReadTasks $child }
            };
            ReadTasks ($service.GetFolder('\'));
            """));

    /// <summary>The logs that hold something. Analytic and debug logs are left out: Windows reads them only once they are switched off.</summary>
    public static TargetList EventLogs { get; } = new("EventLogs",
        [new("EventLog", 420), new("EventCount", 120, true), new("LastWrite", 140), new("LogSizeMb", 110, true), new("LogLimitMb", 110, true), new("LogMode", 110), new("Enabled", 80), new("FilePath", 420)],
        Body("""
            Get-WinEvent -ListLog * -ErrorAction SilentlyContinue | Where-Object { $_.RecordCount -and ('Analytical', 'Debug') -notcontains [string]$_.LogType } | Sort-Object LogName | ForEach-Object {
                Row $_.LogName $_.RecordCount (Day $_.LastWriteTime) ([Math]::Round($_.FileSize / 1MB, 1)) ([Math]::Round($_.MaximumSizeInBytes / 1MB, 1)) $_.LogMode $_.IsEnabled $_.LogFilePath
            };
            """));

    /// <summary>The newest entries of one log.</summary>
    /// <param name="log">A name that <see cref="EventLogs"/> has given, or one of Windows' own.</param>
    /// <param name="hours">How far back; 0 for everything that is kept.</param>
    public static TargetList Events(string log, EventKind kind, int hours) => new("Events",
        [new("TimeLocal", 130), new("EventLevel", 110), new("EventId", 80, true, true), new("EventSource", 230), new("EventMessage", 640),
         More("EventText"), More("EventTask"), More("Account"), More("RecordId"), More("ProcessNumber"), More("EventLog")],
        Body($$"""
            $names = @{ 1 = 'Critical'; 2 = 'Error'; 3 = 'Warning'; 5 = 'Verbose' };
            $wanted = @{ LogName = {{RemoteScript.Literal(log)}}{{(kind switch { EventKind.Problems => "; Level = 1, 2, 3", EventKind.Errors => "; Level = 1, 2", EventKind.AuditFailures => "; Keywords = 4503599627370496", _ => "" })}} };
            {{(hours > 0 ? $"$wanted.StartTime = (Get-Date).AddHours(-{hours.ToString(CultureInfo.InvariantCulture)});" : "")}}
            $events = try { Get-WinEvent -FilterHashtable $wanted -MaxEvents {{MostEvents}} }
                catch { if ($_.FullyQualifiedErrorId -notlike 'NoMatchingEventsFound*') { throw } };
            foreach ($entry in $events) {
                $full = [string]$entry.Message;
                if ($full.Length -gt 6000) { $full = $full.Substring(0, 6000) };
                $text = $full -replace '\s+', ' ';
                if ($text.Length -gt 400) { $text = $text.Substring(0, 400) };
                $user = if ($entry.UserId) { try { $entry.UserId.Translate([Security.Principal.NTAccount]).Value } catch { $entry.UserId.Value } } else { '' };
                $level = $names[[int]$entry.Level];
                if (!$level) { $level = if ([long]$entry.Keywords -band 0x10000000000000) { 'Audit failure' } elseif ([long]$entry.Keywords -band 0x20000000000000) { 'Audit success' } else { 'Information' } };
                Row (Day $entry.TimeCreated) $level $entry.Id $entry.ProviderName $text $full $entry.TaskDisplayName $user $entry.RecordId $entry.ProcessId $entry.LogName
            };
            """));

    /// <summary>More than this many are neither read nor sent.</summary>
    public const int MostEvents = 500;

    public static TargetList Users { get; } = new("Users",
        [new("ItemName", 190), new("FullName", 190), new("Enabled", 80), new("LockedOut", 80), new("LastLogon", 130), new("PasswordSet", 130), new("PasswordExpires", 130), new("Description", 320),
         More("AccountExpires"), More("PasswordRequired"), More("MayChangePassword"), More("AccountSource"), More("SecurityId")],
        Body("""
            $locked = @{};
            try { Get-CimInstance Win32_UserAccount -Filter 'LocalAccount=True' | ForEach-Object { $locked[$_.SID] = $_.Lockout } } catch { };
            Get-LocalUser | Sort-Object Name | ForEach-Object {
                Row $_.Name $_.FullName $_.Enabled $locked[$_.SID.Value] (Day $_.LastLogon) (Day $_.PasswordLastSet) (Day $_.PasswordExpires) $_.Description (Day $_.AccountExpires) $_.PasswordRequired $_.UserMayChangePassword $_.PrincipalSource $_.SID.Value
            };
            """));

    /// <summary>Read through ADSI: Windows' own command for the members stops at the first one whose account was deleted.</summary>
    public static TargetList Groups { get; } = new("Groups",
        [new("ItemName", 240), new("MemberCount", 80, true), new("GroupMembers", 420), new("Description", 380), More("SecurityId")],
        Body("""
            Get-LocalGroup | Sort-Object Name | ForEach-Object {
                $group = $_;
                $members = @(try { ([ADSI]('WinNT://./' + $group.Name + ',group')).psbase.Invoke('Members') | ForEach-Object {
                    $path = [string]$_.GetType().InvokeMember('ADsPath', 'GetProperty', $null, $_, $null);
                    (($path -replace '^WinNT://', '') -split '/' | Select-Object -Last 2) -join '\'
                } } catch { });
                Row $group.Name $members.Count ($members -join ', ') $group.Description $group.SID.Value
            };
            """));

    public static TargetList Shares { get; } = new("Shares",
        [new("ItemName", 170), new("FolderPath", 320), new("Description", 260), new("ShareUsers", 90, true), new("ShareAccess", 420), More("ShareType"), More("ShareCaching"), More("ShareEnumeration"), More("ShareEncrypted")],
        Body("""
            Get-SmbShare | Sort-Object Name | ForEach-Object {
                $access = @(Get-SmbShareAccess -Name $_.Name -ErrorAction SilentlyContinue | ForEach-Object { $_.AccountName + ': ' + $_.AccessRight }) -join ', ';
                Row $_.Name $_.Path $_.Description $_.CurrentUsers $access $_.ShareType $_.CachingMode $_.FolderEnumerationMode $_.EncryptData
            };
            """));

    public static TargetList ShareSessions { get; } = new("ShareSessions",
        [new("Account", 260), new("ClientComputer", 220), new("OpenFileCount", 110, true), new("ConnectedSeconds", 130, true), new("IdleSeconds", 110, true), More("SmbDialect"), More("SessionNumber")],
        Body("""
            Get-SmbSession | Sort-Object ClientUserName | ForEach-Object { Row $_.ClientUserName $_.ClientComputerName $_.NumOpens $_.SecondsExists $_.SecondsIdle $_.Dialect $_.SessionId };
            """));

    public static TargetList OpenFiles { get; } = new("OpenFiles",
        [new("FilePath", 480), new("Account", 240), new("ClientComputer", 200), new("FileLocks", 80, true), More("ShareRelativePath"), More("FileNumber"), More("SessionNumber")],
        Body("""
            Get-SmbOpenFile | Sort-Object Path | ForEach-Object { Row $_.Path $_.ClientUserName $_.ClientComputerName $_.Locks $_.ShareRelativePath $_.FileId $_.SessionId };
            """));

    public static TargetList Memory { get; } = new("Memory",
        [new("MemorySlot", 170), new("SizeGb", 100, true), new("MemoryType", 90), new("MemorySpeed", 120, true), new("Manufacturer", 180), new("PartNumber", 200), new("SerialNumber", 150), More("MemoryBank"), More("FormFactor"), More("MemoryConfigured")],
        Body("""
            $types = @{ 20 = 'DDR'; 21 = 'DDR2'; 24 = 'DDR3'; 26 = 'DDR4'; 34 = 'DDR5'; 30 = 'LPDDR4'; 35 = 'LPDDR5' };
            $forms = @{ 8 = 'DIMM'; 12 = 'SODIMM' };
            Get-CimInstance Win32_PhysicalMemory | ForEach-Object {
                $type = if ($types[[int]$_.SMBIOSMemoryType]) { $types[[int]$_.SMBIOSMemoryType] } else { $_.SMBIOSMemoryType };
                $form = if ($forms[[int]$_.FormFactor]) { $forms[[int]$_.FormFactor] } else { $_.FormFactor };
                Row $_.DeviceLocator ([Math]::Round($_.Capacity / 1GB, 1)) $type $_.Speed ([string]$_.Manufacturer).Trim() ([string]$_.PartNumber).Trim() ([string]$_.SerialNumber).Trim() $_.BankLabel $form $_.ConfiguredClockSpeed
            };
            """));

    public static TargetList Displays { get; } = new("Displays",
        [new("ItemName", 320), new("DisplayMode", 180), new("DriverVersion", 150), new("DriverDate", 100), new("DeviceStatus", 90), new("DeviceId", 420), More("Manufacturer"), More("DriverInf")],
        Body("""
            Get-CimInstance Win32_VideoController | ForEach-Object {
                $mode = if ($_.CurrentHorizontalResolution) { [string]$_.CurrentHorizontalResolution + ' x ' + $_.CurrentVerticalResolution + ', ' + $_.CurrentRefreshRate + ' Hz' } else { '' };
                $date = if ($_.DriverDate) { $_.DriverDate.ToString('yyyy-MM-dd') } else { '' };
                Row $_.Name $mode $_.DriverVersion $date $_.Status $_.PNPDeviceID $_.AdapterCompatibility $_.InfFilename
            };
            """));

    public static TargetList Printers { get; } = new("Printers",
        [new("ItemName", 300), new("PrinterDriver", 280), new("PrinterPort", 200), new("PrinterJobs", 90, true), new("PrinterDefault", 90), new("PrinterShared", 90), new("PrinterOffline", 100), More("ShareName"), More("PrinterPlace"), More("Description")],
        Body("""
            $jobs = @{};
            Get-CimInstance Win32_PrintJob | ForEach-Object { $jobs[($_.Name -split ', ')[0]] += 1 };
            Get-CimInstance Win32_Printer | Sort-Object Name | ForEach-Object { Row $_.Name $_.DriverName $_.PortName ([int]$jobs[$_.Name]) $_.Default $_.Shared $_.WorkOffline $_.ShareName $_.Location $_.Comment };
            """));

    public static TargetList Drivers { get; } = new("Drivers",
        [new("DisplayName", 320), new("ItemName", 170), new("ServiceState", 100), new("StartMode", 100), new("ServiceType", 150), new("FilePath", 480), More("Description"), More("ErrorControl")],
        Body("""
            Get-CimInstance Win32_SystemDriver | Sort-Object DisplayName | ForEach-Object { Row $_.DisplayName $_.Name $_.State $_.StartMode $_.ServiceType $_.PathName $_.Description $_.ErrorControl };
            """));

    public static TargetList Startup { get; } = new("Startup",
        [new("ItemName", 240), new("CommandLine", 520), new("Account", 200), new("StartupPlace", 420)],
        Body("""
            Get-CimInstance Win32_StartupCommand | Sort-Object Name | ForEach-Object { Row $_.Name $_.Command $_.User $_.Location };
            """));

    public static TargetList Variables { get; } = new("Variables",
        [new("ItemName", 240), new("VariableValue", 620), new("Account", 220)],
        Body("""
            Get-CimInstance Win32_Environment | Sort-Object UserName, Name | ForEach-Object { Row $_.Name $_.VariableValue $_.UserName };
            """));

    public static TargetList Updates { get; } = new("Updates",
        [new("UpdateId", 130), new("UpdateKind", 200), new("InstallDate", 120), new("Account", 260), More("SupportLink")],
        Body("""
            Get-HotFix | ForEach-Object {
                $on = try { ([datetime]$_.InstalledOn).ToString('yyyy-MM-dd') } catch { '' };
                [pscustomobject]@{ On = $on; Fix = $_ }
            } | Sort-Object On -Descending | ForEach-Object { Row $_.Fix.HotFixID $_.Fix.Description $_.On $_.Fix.InstalledBy $_.Fix.Caption };
            """));

    public static TargetList ComputerPolicies { get; } = new("ComputerPolicies",
        [new("PolicyName", 340), new("PolicyState", 100), new("PolicyValue", 260), new("PolicyObject", 200), new("PolicyCategory", 280), new("PolicyArea", 130), new("Precedence", 80, true, true),
         More("Description"), More("SupportedOn"), More("PolicyKey"), More("PolicyObjectId")],
        PolicyReport.Body(computer: true, users: false), json => PolicyReport.Parse(json).ToSettings(withAccount: false));

    public static TargetList UserPolicies { get; } = new("UserPolicies",
        [new("PolicyName", 320), new("PolicyState", 100), new("PolicyValue", 230), new("PolicyObject", 190), new("Account", 170), new("PolicyCategory", 260), new("PolicyArea", 120), new("Precedence", 80, true, true),
         More("Description"), More("SupportedOn"), More("PolicyKey"), More("PolicyObjectId")],
        PolicyReport.Body(computer: false, users: true), json => PolicyReport.Parse(json).ToSettings(withAccount: true));

    public static TargetList PolicyObjects { get; } = new("PolicyObjects",
        [new("PolicyObject", 280), new("PolicyScope", 200), new("PolicyResult", 210), new("PolicyLink", 260), new("AppliedOrder", 90, true, true), new("PolicyFilter", 200), new("PolicyAreas", 260),
         More("PolicyObjectId"), More("PolicyDomain"), More("LinkOrder"), More("LinkEnforced"), More("WmiFilter"), More("VersionDomain"), More("VersionShare")],
        PolicyReport.Body(computer: true, users: true), json => PolicyReport.Parse(json).ToObjects());

    public static IReadOnlyList<TargetList> All { get; } =
        [Applications, Processes, Services, Devices, Disks, Adapters, System, Firewall, Certificates, Tasks, EventLogs, ComputerPolicies, UserPolicies, PolicyObjects,
         Users, Groups, Shares, ShareSessions, OpenFiles, Memory, Displays, Printers, Drivers, Startup, Variables, Updates];

    public static TargetList Get(string id) => All.First(l => l.Id == id);

    /// <summary>What <see cref="EndProcess"/> ends with when Windows did not let the account end the process.</summary>
    public const int EndRefused = 5;

    /// <summary>Windows stops with a blue screen or signs everybody out when one of these ends.</summary>
    private static readonly string[] Critical = ["System", "Idle", "Registry", "Secure System", "Memory Compression", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "LsaIso"];
    public static bool IsCritical(string process) => Critical.Contains(process, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The processes of the same program for the same user session: a browser or an office program is many of them, and
    /// ending one leaves the program running. Session 0 is for services, which have nothing to do with each other.
    /// </summary>
    public static int[] SameProgram(IEnumerable<ListRow> processes, ListRow chosen)
    {
        int session = Array.FindIndex(Processes.Columns, c => c.Key == "SessionId"), path = Array.FindIndex(Processes.Columns, c => c.Key == "FilePath");
        var own = chosen.Cells[session] as string;
        return own is null or "" or "0" ? [Number(chosen)] : processes.Where(p => Equals(p.Cells[0], chosen.Cells[0]) && Equals(p.Cells[session], own) && Equals(p.Cells[path], chosen.Cells[path])).Select(Number).ToArray();
        static int Number(ListRow row) => (int)(decimal)row.Cells[1]!;
    }

    /// <summary>
    /// Whether the account may not look into other people's processes. A company can take the right to do so ("Debug
    /// programs") away from administrators; ending such a process is refused then as well.
    /// </summary>
    public static bool OwnersMissing(Listing processes)
    {
        int session = Array.FindIndex(Processes.Columns, c => c.Key == "SessionId"), account = Array.FindIndex(Processes.Columns, c => c.Key == "Account");
        var people = processes.Rows.Where(r => r.Cells[session] is string own && own is not ("" or "0")).ToArray();
        return people.Length > 0 && people.Count(r => r.Cells[account] is "") * 2 > people.Length;
    }

    /// <summary>Ends processes, each only while its number still belongs to the name that was on the list, and sees that they are gone.</summary>
    public static string EndProcess(IReadOnlyList<int> ids, string name) => Lines().Replace(string.Create(CultureInfo.InvariantCulture, $$"""
        $ErrorActionPreference = 'Stop'; $ids = @({{string.Join(", ", ids)}}); $name = {{RemoteScript.Literal(name)}};
        function Left { @(Get-Process -Id $ids -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -eq $name }) };
        $all = @(Get-Process -Id $ids -ErrorAction SilentlyContinue);
        if ($all.Count -and !(Left).Count) { throw 'Another process has this number now.' };
        $why = $null; Left | ForEach-Object { try { Stop-Process -Id $_.Id -Force } catch { $why = $_ } };
        for ($wait = 0; $wait -lt 25 -and (Left).Count; $wait++) { Start-Sleep -Milliseconds 200 };
        $still = Left;
        if ($still.Count) { $global:LASTEXITCODE = {{EndRefused}}; if ($why) { $why.Exception.Message } else { $name + ' (' + (@($still | ForEach-Object { $_.Id }) -join ', ') + ')' } }
        """), " ").Trim();
}
