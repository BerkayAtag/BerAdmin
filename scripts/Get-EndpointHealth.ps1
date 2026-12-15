<#
.SYNOPSIS
  Summarizes this Windows machine without changing settings or contacting another device.
.DESCRIPTION
  Shows OS build, memory, local fixed-disk capacity, and Windows Update/ConfigMgr/BigFix
  service status. No user name, serial number, IP addresses or recovery material.
  A stopped service is not necessarily faulty. Missing means its service entry was absent.
#>
[CmdletBinding()]
param([switch]$AsJson)
$ErrorActionPreference = 'Stop'
$os = Get-CimInstance -ClassName Win32_OperatingSystem -Property Caption,BuildNumber,LastBootUpTime,TotalVisibleMemorySize,FreePhysicalMemory
$disk = @(Get-CimInstance -ClassName Win32_LogicalDisk -Filter 'DriveType = 3' -Property DeviceID,Size,FreeSpace)
$all = @(Get-CimInstance -ClassName Win32_Service -Filter "Name = 'wuauserv' OR Name = 'BITS' OR Name = 'CcmExec' OR Name = 'BESClient'" -Property Name,State,StartMode)
$report = [pscustomobject]@{
    schemaVersion = 1
    collectedAtUtc = [DateTime]::UtcNow.ToString('o')
    os = [pscustomobject]@{ caption = $os.Caption; build = $os.BuildNumber; lastBootUtc = $os.LastBootUpTime.ToUniversalTime().ToString('o') }
    memory = [pscustomobject]@{ totalBytes = [int64]$os.TotalVisibleMemorySize * 1024; freeBytes = [int64]$os.FreePhysicalMemory * 1024 }
    disks = @($disk | Sort-Object DeviceID | ForEach-Object { [pscustomobject]@{ drive = $_.DeviceID; sizeBytes = $_.Size; freeBytes = $_.FreeSpace } })
    services = @('wuauserv','BITS','CcmExec','BESClient' | ForEach-Object {
        $name = $_
        $service = $all | Where-Object Name -eq $name | Select-Object -First 1
        if ($service) { [pscustomobject]@{ name = $name; state = $service.State; startMode = $service.StartMode } }
        else { [pscustomobject]@{ name = $name; state = 'Missing'; startMode = $null } }
    })
}
if ($AsJson) { $report | ConvertTo-Json -Depth 4 } else { $report }
