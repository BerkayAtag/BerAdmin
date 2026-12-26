param([Parameter(Mandatory)][string]$Name, [Parameter(Mandatory)][ipaddress]$ExpectedAddress,
      [ValidateSet('Overview','Services','Processes','Applications','Sessions','SystemEvents','ApplicationEvents','ConfigMgr','BigFix','BitLocker','Updates','ScheduledTasks','ComputerPolicy')][string]$Section = 'Overview')
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
$session = $null
try {
    # Recheck the absolute name at the native provider boundary.
    try { $answers = @([System.Net.Dns]::GetHostAddresses($Name + '.') | Sort-Object -Unique -Property IPAddressToString) }
    catch { exit 10 }
    if ($answers.Count -ne 1 -or !$ExpectedAddress.Equals($answers[0])) { exit 10 }
    # HTTPS first. Windows' default listener is used only when nothing accepts a connection on 5986, so a
    # certificate problem stays an error. Kerberos verifies the target and encrypts the traffic on both.
    $probe = [System.Net.Sockets.TcpClient]::new($ExpectedAddress.AddressFamily)
    try { $https = $probe.ConnectAsync($ExpectedAddress, 5986).Wait(2000) } catch { $https = $false } finally { $probe.Dispose() }
    $session = if ($https) {
        $options = New-CimSessionOption -UseSsl
        New-CimSession -ComputerName $Name -Port 5986 -SessionOption $options -Authentication Kerberos -OperationTimeoutSec 10
    } else {
        $options = New-CimSessionOption -Protocol Wsman
        New-CimSession -ComputerName $Name -Port 5985 -SessionOption $options -Authentication Kerberos -OperationTimeoutSec 10
    }
    $query = @{ CimSession = $session; Namespace = 'root/cimv2'; OperationTimeoutSec = 10 }
    if ($Section -ne 'Overview') {
        $limit = 100
        $rows = [System.Collections.Generic.List[object]]::new()
        $truncated = $false
        switch ($Section) {
            { $_ -in @('SystemEvents','ApplicationEvents') } {
                $channel = if ($Section -eq 'SystemEvents') { 'System' } else { 'Application' }
                $log = Get-CimInstance @query -ClassName Win32_NTEventlogFile -Filter "LogfileName = '$channel'" -Property LogfileName
                if ($null -eq $log) { exit 13 }
                $cutoff = [DateTime]::UtcNow.AddHours(-24).ToString('yyyyMMddHHmmss.ffffff', [Globalization.CultureInfo]::InvariantCulture) + '+000'
                $filter = "Logfile = '$channel' AND (EventType = 1 OR EventType = 2) AND TimeGenerated >= '$cutoff'"
                $events = @(Get-CimInstance @query -ClassName Win32_NTLogEvent -Filter $filter -Property TimeGenerated,SourceName,EventCode,EventType | Select-Object -First 101)
                foreach ($event in $events) {
                    if ($rows.Count -eq $limit) { $truncated = $true; break }
                    $rows.Add(@{ Name = $event.TimeGenerated.ToUniversalTime().ToString('o')
                        Detail = "$($event.SourceName) / $($event.EventCode)"; Extra = [string]$event.EventType })
                }
            }
            { $_ -in @('ConfigMgr','BigFix') } {
                $serviceName = if ($Section -eq 'ConfigMgr') { 'CcmExec' } else { 'BESClient' }
                $service = Get-CimInstance @query -ClassName Win32_Service -Filter "Name = '$serviceName'" -Property Name,State,StartMode
                if ($null -eq $service) { exit 11 }
                $rows.Add(@{ Name = $service.Name; Detail = [string]$service.State; Extra = [string]$service.StartMode })
            }
            BitLocker {
                $volumes = @(Get-CimInstance -CimSession $session -Namespace 'root/cimv2/Security/MicrosoftVolumeEncryption' -ClassName Win32_EncryptableVolume -Property DriveLetter,ProtectionStatus,ConversionStatus -OperationTimeoutSec 10 | Select-Object -First 101)
                foreach ($volume in $volumes) {
                    if ($rows.Count -eq $limit) { $truncated = $true; break }
                    $lock = Invoke-CimMethod -CimSession $session -InputObject $volume -MethodName GetLockStatus -OperationTimeoutSec 10
                    if ($lock.ReturnValue -in @(5,2147942405)) { exit 5 }
                    if ($null -eq $lock.ReturnValue -or $lock.ReturnValue -ne 0 -or $null -eq $lock.LockStatus -or
                        $null -eq $volume.ProtectionStatus -or $null -eq $volume.ConversionStatus) { exit 12 }
                    $drive = if ($volume.DriveLetter) { $volume.DriveLetter } else { '—' }
                    $rows.Add(@{ Name = $drive; Detail = "$($volume.ProtectionStatus) / $($volume.ConversionStatus)"
                        Extra = [string]$lock.LockStatus })
                }
            }
            Updates {
                $items = @(Get-CimInstance @query -ClassName Win32_QuickFixEngineering -Property HotFixID,InstalledOn | Select-Object -First 101)
                foreach ($item in $items) {
                    if ($rows.Count -eq $limit) { $truncated = $true; break }
                    $rows.Add(@{ Name = [string]$item.HotFixID; Detail = [string]$item.InstalledOn; Extra = '' })
                }
            }
            ScheduledTasks {
                $items = @(Get-ScheduledTask -CimSession $session | Select-Object -First 101)
                foreach ($item in $items) {
                    if ($rows.Count -eq $limit) { $truncated = $true; break }
                    $rows.Add(@{ Name = [string]$item.TaskName; Detail = [string]$item.TaskPath; Extra = [string]$item.State })
                }
            }
            ComputerPolicy {
                $items = @(Get-CimInstance -CimSession $session -Namespace 'root/RSOP/Computer' -ClassName RSOP_GPO -Property name,guidName,version -Filter 'enabled = TRUE AND accessDenied = FALSE AND filterAllowed = TRUE' -OperationTimeoutSec 10 | Select-Object -First 101)
                foreach ($item in $items) {
                    if ($rows.Count -eq $limit) { $truncated = $true; break }
                    $name = if ($item.name) { $item.name } else { $item.guidName }
                    $rows.Add(@{ Name = [string]$name; Detail = [string]$item.guidName; Extra = [string]$item.version })
                }
            }
            Services {
                $items = @(Get-CimInstance @query -ClassName Win32_Service -Property Name,State,StartMode | Select-Object -First 101)
                foreach ($item in $items) {
                    if ($rows.Count -eq $limit) { $truncated = $true; break }
                    $rows.Add(@{ Name = $item.Name; Detail = [string]$item.State; Extra = [string]$item.StartMode })
                }
            }
            Processes {
                $items = @(Get-CimInstance @query -ClassName Win32_Process -Property Name,ProcessId | Select-Object -First 101)
                foreach ($item in $items) {
                    if ($rows.Count -eq $limit) { $truncated = $true; break }
                    $rows.Add(@{ Name = $item.Name; Detail = [string]$item.ProcessId; Extra = '' })
                }
            }
            Sessions {
                $logons = @(Get-CimInstance @query -ClassName Win32_LogonSession -Property LogonId,LogonType -Filter 'LogonType = 2 OR LogonType = 10 OR LogonType = 11 OR LogonType = 12' | Select-Object -First 101)
                foreach ($logon in $logons) {
                    if ($rows.Count -eq $limit) { $truncated = $true; break }
                    $accounts = @(Get-CimAssociatedInstance -CimSession $session -InputObject $logon -Association Win32_LoggedOnUser -ResultClassName Win32_Account -OperationTimeoutSec 10 | Select-Object -First 101)
                    $names = @($accounts | ForEach-Object {
                        if ([string]::IsNullOrWhiteSpace($_.Name)) { throw 'Missing account name' }
                        if ($_.Domain) { $_.Domain + '\' + $_.Name } else { $_.Name }
                    })
                    # Keep an unassociated logon visible using its actual numeric identifier.
                    if ($names.Count -eq 0) { $names = @('—') }
                    foreach ($name in $names) {
                        if ($rows.Count -eq $limit) { $truncated = $true; break }
                        $rows.Add(@{ Name = $name; Detail = [string]$logon.LogonId; Extra = [string]$logon.LogonType })
                    }
                }
            }
            Applications {
                $reg = @{ CimSession = $session; Namespace = 'root/default'; ClassName = 'StdRegProv'; OperationTimeoutSec = 10 }
                $hklm = [uint32]2147483650
                $roots = @('SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall',
                           'SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall')
                $keys = @()
                foreach ($root in $roots) {
                    $result = Invoke-CimMethod @reg -MethodName EnumKey -Arguments @{ hDefKey = $hklm; sSubKeyName = $root }
                    if ($result.ReturnValue -eq 2) { $keys += ,@(); continue }
                    if ($result.ReturnValue -eq 5) { exit 5 }
                    if ($result.ReturnValue -ne 0) { exit 9 }
                    $keys += ,@($result.sNames | Where-Object { $_ } | Sort-Object)
                }
                # StdRegProv answers 1 for a value that is not there, 2 for a key that is not there and WBEM_E_TYPE_MISMATCH
                # for a value that is not text. Windows itself registers entries without a name, so none of these is an error.
                $absent = @(1, 2, 2147749893)
                # Alternate native and redirected entries so both views contribute to a limited page.
                $examined = 0
                :scan for ($i = 0; $i -lt [Math]::Max($keys[0].Count,$keys[1].Count); $i++) {
                    for ($v = 0; $v -lt 2; $v++) {
                        if ($i -ge $keys[$v].Count) { continue }
                        if (++$examined -gt 400) { $truncated = $true; break scan }
                        $argsMap = @{ hDefKey = $hklm; sSubKeyName = $roots[$v] + '\' + $keys[$v][$i]; sValueName = 'DisplayName' }
                        $nameValue = Invoke-CimMethod @reg -MethodName GetStringValue -Arguments $argsMap
                        if ($nameValue.ReturnValue -eq 5) { exit 5 }
                        if ($nameValue.ReturnValue -in $absent) { continue }
                        if ($nameValue.ReturnValue -ne 0) { exit 9 }
                        if ([string]::IsNullOrWhiteSpace($nameValue.sValue)) { continue }
                        if ($rows.Count -eq $limit) { $truncated = $true; break scan }
                        $argsMap.sValueName = 'DisplayVersion'
                        $version = Invoke-CimMethod @reg -MethodName GetStringValue -Arguments $argsMap
                        if ($version.ReturnValue -eq 5) { exit 5 }
                        if ($version.ReturnValue -ne 0 -and $version.ReturnValue -notin $absent) { exit 9 }
                        $view = if ($v -eq 0) { 'Native' } else { 'WOW64' }
                        $rows.Add(@{ Name = $nameValue.sValue; Detail = [string]$version.sValue; Extra = $view })
                    }
                }
            }
        }
        @{ Kind = $Section; Truncated = $truncated; Rows = $rows.ToArray() } | ConvertTo-Json -Compress -Depth 4
        return
    }
    $os = Get-CimInstance @query -ClassName Win32_OperatingSystem -Property Caption,Version,LastBootUpTime
    $system = Get-CimInstance @query -ClassName Win32_ComputerSystem -Property TotalPhysicalMemory
    $processors = @(Get-CimInstance @query -ClassName Win32_Processor -Property Name)
    $volumes = @(Get-CimInstance @query -ClassName Win32_LogicalDisk -Filter 'DriveType = 3' -Property DeviceID,Size,FreeSpace)
    $disks = @(foreach ($volume in $volumes) {
        if ($null -eq $volume.Size -or $null -eq $volume.FreeSpace) { throw 'Incomplete disk data' }
        @{ Name = $volume.DeviceID; SizeBytes = $volume.Size; FreeBytes = $volume.FreeSpace }
    })
    @{
        Windows = $os.Caption
        Version = $os.Version
        LastBootUtc = $os.LastBootUpTime.ToUniversalTime().ToString('o')
        Cpu = @($processors | ForEach-Object { $_.Name })
        RamBytes = $system.TotalPhysicalMemory
        Disks = $disks
    } | ConvertTo-Json -Depth 4 -Compress
} catch {
    if ($_.CategoryInfo.Category -eq 'PermissionDenied') { exit 5 }
    if ($_.CategoryInfo.Category -eq 'AuthenticationError') { exit 6 }
    if ($_.Exception -is [Microsoft.Management.Infrastructure.CimException]) {
        switch ($_.Exception.StatusCode.ToString()) {
            'AccessDenied' { exit 5 }
            'InvalidNamespace' { exit 9 }
            'InvalidClass' { exit 9 }
            'NotFound' { exit 9 }
            'NotSupported' { exit 9 }
            default { exit 7 }
        }
    }
    exit 8
} finally {
    if ($null -ne $session) { Remove-CimSession -CimSession $session -ErrorAction SilentlyContinue }
}
