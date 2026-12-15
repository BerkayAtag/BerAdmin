$ErrorActionPreference = 'Stop'
$script = Join-Path (Split-Path -Parent $PSScriptRoot) 'scripts\Get-EndpointHealth.ps1'
$data = & $script -AsJson | ConvertFrom-Json
if ($data.schemaVersion -ne 1 -or !$data.os.build -or !($data.memory.totalBytes -gt 0) -or !$data.disks.Count) { throw 'Core local health fields missing.' }
$expected = 'wuauserv','BITS','CcmExec','BESClient'
if (($data.services.name -join ',') -cne ($expected -join ',')) { throw 'Unexpected service set.' }
foreach ($service in $data.services) { if ($service.state -notin 'Missing','Running','Stopped','Paused','Start Pending','Stop Pending','Continue Pending','Pause Pending','Unknown') { throw 'Unexpected service state.' } }
$keys = $data.PSObject.Properties.Name
if ($keys -contains 'username' -or $keys -contains 'hostname' -or $keys -contains 'serial') { throw 'Unexpected identifying fields.' }
Write-Output 'PASS local OS, memory, disks, service status and minimized JSON schema'
