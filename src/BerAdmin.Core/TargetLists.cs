using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BerAdmin.Core;

/// <param name="Key">The localized heading.</param>
/// <param name="Number">Sorted as a number.</param>
/// <param name="Id">A number that names something, so it is shown without separators.</param>
public sealed record ListColumn(string Key, double Width = 140, bool Number = false, bool Id = false);

/// <param name="Hidden">Shown only on request.</param>
public sealed record ListRow(object?[] Cells, bool Hidden = false)
{
    /// <summary>For the grid, which binds its columns by position.</summary>
    public object? this[int column] => Cells[column];
}

/// <summary>A complete answer and the target's name as it reports it itself.</summary>
public sealed record Listing(string Machine, ListRow[] Rows);

/// <summary>A read-only list from the target. Only Windows PowerShell and what Windows itself keeps is asked.</summary>
public sealed record TargetList(string Id, ListColumn[] Columns, string Body)
{
    private sealed record Answer(string Machine, string?[][] Rows);

    /// <summary>A cut or foreign answer is refused as a whole; a short list must never pass for the full one.</summary>
    public Listing Parse(string json)
    {
        if (Id == TargetLists.Applications.Id) return InstalledApps.Parse(json).ToListing();
        Answer? answer;
        try { answer = JsonSerializer.Deserialize<Answer>(json, JsonSerializerOptions.Strict); }
        catch (JsonException e) { throw new FormatException("Invalid list.", e); }
        if (answer is null || string.IsNullOrWhiteSpace(answer.Machine) || answer.Rows is null || answer.Rows.Any(r => r?.Length != Columns.Length))
            throw new FormatException("Incomplete list.");
        return new(answer.Machine, answer.Rows.Select(row => new ListRow(row.Select((text, i) => Cell(text, Columns[i])).ToArray())).ToArray());
    }

    private static object? Cell(string? text, ListColumn column) => !column.Number ? text?.Trim() ?? ""
        : decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var number) ? number : null;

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

    public static TargetList Applications { get; } = new("Applications",
        [new("ItemName", 270), new("Version", 110), new("Publisher", 170), new("InstallDate", 95), new("SizeMb", 85, true), new("Scope", 90), new("UninstallCommand", 420)],
        InstalledApps.Body);

    public static TargetList Processes { get; } = new("Processes",
        [new("ItemName", 220), new("ProcessId", 80, true, true), new("MemoryMb", 110, true), new("CpuSeconds", 110, true), new("Account", 190), new("StartedAt", 130), new("FilePath", 420)],
        Body("""
            $paths = @{};
            Get-CimInstance Win32_Process -Property ProcessId, ExecutablePath | ForEach-Object { $paths[[int]$_.ProcessId] = $_.ExecutablePath };
            $list = try { Get-Process -IncludeUserName } catch { Get-Process };
            $list | Sort-Object WorkingSet64 -Descending | ForEach-Object {
                $cpu = if ($_.CPU -ne $null) { [Math]::Round($_.CPU, 1) } else { '' };
                $start = try { Day $_.StartTime } catch { '' };
                Row $_.ProcessName $_.Id ([Math]::Round($_.WorkingSet64 / 1MB, 1)) $cpu $_.UserName $start $paths[$_.Id]
            };
            """));

    public static TargetList Services { get; } = new("Services",
        [new("DisplayName", 300), new("ItemName", 190), new("ServiceState", 100), new("StartMode", 110), new("Account", 190), new("ProcessId", 80, true, true)],
        Body("""
            Get-CimInstance Win32_Service | Sort-Object DisplayName | ForEach-Object { Row $_.DisplayName $_.Name $_.State $_.StartMode $_.StartName $_.ProcessId };
            """));

    public static TargetList Devices { get; } = new("Devices",
        [new("ItemName", 340), new("DeviceClass", 130), new("DeviceProblem", 100, true, true), new("Manufacturer", 200), new("DeviceDriver", 130), new("DeviceId", 380)],
        Body("""
            Get-CimInstance Win32_PnPEntity | Sort-Object @{ e = { [int]($_.ConfigManagerErrorCode -eq 0) } }, PNPClass, Name | ForEach-Object {
                Row $_.Name $_.PNPClass $_.ConfigManagerErrorCode $_.Manufacturer $_.Service $_.DeviceID
            };
            """));

    public static TargetList Disks { get; } = new("Disks",
        [new("Volume", 90), new("DiskNumber", 80, true, true), new("DiskModel", 230), new("VolumeLabel", 150), new("FileSystem", 90), new("SizeGb", 100, true), new("FreeGb", 100, true), new("DiskHealth", 110), new("PartitionType", 130)],
        Body("""
            $volumes = @{};
            Get-Volume | ForEach-Object { if ($_.UniqueId) { $volumes[$_.UniqueId] = $_ } };
            foreach ($disk in Get-Disk | Sort-Object Number) {
                $parts = @(Get-Partition -DiskNumber $disk.Number -ErrorAction SilentlyContinue);
                if (!$parts) { Row '' $disk.Number $disk.FriendlyName '' '' ([Math]::Round($disk.Size / 1GB, 1)) '' $disk.HealthStatus $disk.OperationalStatus };
                foreach ($part in $parts) {
                    $volume = $part.AccessPaths | Where-Object { $_ -and $volumes.ContainsKey($_) } | Select-Object -First 1 | ForEach-Object { $volumes[$_] };
                    $letter = if ([int]$part.DriveLetter) { [string]$part.DriveLetter + ':' } else { '' };
                    $free = if ($volume) { [Math]::Round($volume.SizeRemaining / 1GB, 1) } else { '' };
                    Row $letter $disk.Number $disk.FriendlyName $volume.FileSystemLabel $volume.FileSystem ([Math]::Round($part.Size / 1GB, 1)) $free $disk.HealthStatus $part.Type
                }
            };
            """));

    public static TargetList Adapters { get; } = new("Adapters",
        [new("ItemName", 190), new("AdapterModel", 270), new("ServiceState", 110), new("LinkSpeed", 100), new("IpAddress", 230), new("Gateway", 130), new("DnsServers", 200), new("MacAddress", 140), new("Dhcp", 70)],
        Body("""
            $settings = @{};
            Get-CimInstance Win32_NetworkAdapterConfiguration | ForEach-Object { $settings[[int]$_.InterfaceIndex] = $_ };
            Get-NetAdapter | Sort-Object Status, Name | ForEach-Object {
                $ip = $settings[[int]$_.InterfaceIndex];
                Row $_.Name $_.InterfaceDescription $_.Status $_.LinkSpeed ($ip.IPAddress -join ', ') ($ip.DefaultIPGateway -join ', ') ($ip.DNSServerSearchOrder -join ', ') $_.MacAddress $ip.DHCPEnabled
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

    public static TargetList Performance { get; } = new("Performance",
        [new("ItemName", 260), new("ItemValue", 140, true), new("Unit", 100)],
        Body("""
            $cpu = Get-CimInstance Win32_PerfFormattedData_PerfOS_Processor | Where-Object { $_.Name -eq '_Total' };
            $os = Get-CimInstance Win32_OperatingSystem;
            Row 'Processor' $cpu.PercentProcessorTime '%';
            Row 'Memory in use' ([Math]::Round(100 - 100 * $os.FreePhysicalMemory / $os.TotalVisibleMemorySize, 1)) '%';
            Row 'Memory free' ([Math]::Round($os.FreePhysicalMemory / 1MB, 1)) 'GB';
            Get-CimInstance Win32_PerfFormattedData_PerfDisk_PhysicalDisk | Where-Object { $_.Name -ne '_Total' } | ForEach-Object {
                Row ('Disk ' + $_.Name + ' active') ([Math]::Min(100, [double]$_.PercentDiskTime)) '%';
                Row ('Disk ' + $_.Name + ' queue') $_.CurrentDiskQueueLength '';
                Row ('Disk ' + $_.Name + ' transfer') ([Math]::Round($_.DiskBytesPersec / 1MB, 2)) 'MB/s'
            };
            Get-CimInstance Win32_PerfFormattedData_Tcpip_NetworkInterface | ForEach-Object { Row ('Network ' + $_.Name) ([Math]::Round($_.BytesTotalPersec / 1MB, 2)) 'MB/s' };
            $cores = [Math]::Max(1, [Environment]::ProcessorCount);
            Get-CimInstance Win32_PerfFormattedData_PerfProc_Process | Where-Object { $_.Name -notin '_Total', 'Idle' -and $_.PercentProcessorTime } |
                Sort-Object PercentProcessorTime -Descending | Select-Object -First 15 | ForEach-Object {
                    Row ('Process ' + $_.Name + ' (' + $_.IDProcess + ')') ([Math]::Round($_.PercentProcessorTime / $cores, 1)) '% CPU'
                };
            """));

    public static TargetList Firewall { get; } = new("Firewall",
        [new("ItemName", 330), new("Direction", 90), new("RuleAction", 90), new("Enabled", 80), new("Protocol", 90), new("LocalPorts", 130), new("RemoteAddresses", 150), new("Profiles", 160), new("FilePath", 300)],
        Body("""
            $protocols = @{ 1 = 'ICMPv4'; 6 = 'TCP'; 17 = 'UDP'; 58 = 'ICMPv6'; 256 = '*' };
            $rules = (New-Object -ComObject HNetCfg.FwPolicy2).Rules;
            $rules | Sort-Object @{ e = { [int]!$_.Enabled } }, Direction, Name | ForEach-Object {
                $direction = if ($_.Direction -eq 1) { 'In' } else { 'Out' };
                $action = if ($_.Action -eq 1) { 'Allow' } else { 'Block' };
                $protocol = if ($protocols[[int]$_.Protocol]) { $protocols[[int]$_.Protocol] } else { $_.Protocol };
                $names = @(if ($_.Profiles -band 1) { 'Domain' }; if ($_.Profiles -band 2) { 'Private' }; if ($_.Profiles -band 4) { 'Public' }) -join ', ';
                Row $_.Name $direction $action $_.Enabled $protocol $_.LocalPorts $_.RemoteAddresses $names $_.ApplicationName
            };
            """));

    public static TargetList Certificates { get; } = new("Certificates",
        [new("Subject", 320), new("Issuer", 280), new("ValidUntil", 130), new("DaysLeft", 90, true), new("PrivateKey", 90), new("Store", 80), new("Thumbprint", 320)],
        Body("""
            foreach ($store in 'My', 'Root', 'CA') {
                Get-ChildItem ('Cert:\LocalMachine\' + $store) | Sort-Object NotAfter | ForEach-Object {
                    Row $_.Subject $_.Issuer (Day $_.NotAfter) ([Math]::Floor(($_.NotAfter - (Get-Date)).TotalDays)) $_.HasPrivateKey $store $_.Thumbprint
                }
            };
            """));

    public static TargetList Tasks { get; } = new("Tasks",
        [new("ItemName", 280), new("TaskPath", 260), new("ServiceState", 90), new("LastRun", 130), new("NextRun", 130), new("LastResult", 100), new("Account", 160)],
        Body("""
            $states = 'Unknown', 'Disabled', 'Queued', 'Ready', 'Running';
            $service = New-Object -ComObject Schedule.Service; $service.Connect();
            function ReadTasks($folder) {
                foreach ($task in $folder.GetTasks(1)) {
                    $last = if ($task.LastRunTime.Year -gt 2000) { Day $task.LastRunTime } else { '' };
                    $next = if ($task.NextRunTime.Year -gt 2000) { Day $task.NextRunTime } else { '' };
                    Row $task.Name $folder.Path $states[$task.State] $last $next ('0x{0:X}' -f $task.LastTaskResult) $task.Definition.Principal.UserId
                };
                foreach ($child in $folder.GetFolders(0)) { ReadTasks $child }
            };
            ReadTasks ($service.GetFolder('\'));
            """));

    private static TargetList Events(string id, string log) => new(id,
        [new("TimeLocal", 130), new("EventLevel", 90), new("EventId", 80, true, true), new("EventSource", 230), new("EventMessage", 640)],
        Body($$"""
            $names = @{ 1 = 'Critical'; 2 = 'Error'; 3 = 'Warning' };
            $events = try { Get-WinEvent -FilterHashtable @{ LogName = '{{log}}'; Level = 1, 2, 3; StartTime = (Get-Date).AddDays(-7) } -MaxEvents 300 }
                catch { if ($_.FullyQualifiedErrorId -notlike 'NoMatchingEventsFound*') { throw } };
            foreach ($entry in $events) {
                $text = [string]$entry.Message -replace '\s+', ' ';
                if ($text.Length -gt 600) { $text = $text.Substring(0, 600) };
                Row (Day $entry.TimeCreated) $names[[int]$entry.Level] $entry.Id $entry.ProviderName $text
            };
            """));

    public static TargetList SystemEvents { get; } = Events("SystemEvents", "System");
    public static TargetList ApplicationEvents { get; } = Events("ApplicationEvents", "Application");

    public static IReadOnlyList<TargetList> All { get; } =
        [Applications, Processes, Services, Devices, Disks, Adapters, System, Performance, Firewall, Certificates, Tasks, SystemEvents, ApplicationEvents];

    public static TargetList Get(string id) => All.First(l => l.Id == id);

    /// <summary>Ends one process, and only while its number still belongs to the name that was on the list.</summary>
    public static string EndProcess(int id, string name) => string.Create(CultureInfo.InvariantCulture,
        $"$process = Get-Process -Id {id} -ErrorAction Stop; if ($process.ProcessName -ne {RemoteScript.Quote(name)}) {{ throw 'Another process has this number now.' }}; Stop-Process -Id {id} -Force -ErrorAction Stop");
}
