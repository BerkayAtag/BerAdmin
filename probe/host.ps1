$ErrorActionPreference='Continue'
$w="$env:RUNNER_TEMP\w"; New-Item -ItemType Directory $w -Force | Out-Null
Copy-Item probe/inside.ps1 $w
Invoke-WebRequest https://download.sysinternals.com/files/PSTools.zip -OutFile "$w\p.zip"; Expand-Archive "$w\p.zip" $w -Force; Remove-Item "$w\p.zip"
$pw='Pr0be!'+[guid]::NewGuid().ToString('N').Substring(0,12); Set-Content "$w\pw.txt" $pw -NoNewline
net user remoteadmin $pw /add /y | Out-Null; net localgroup Administrators remoteadmin /add | Out-Null
"host $env:COMPUTERNAME $([Environment]::OSVersion.Version)"; docker version --format '{{.Server.Version}} {{.Server.Os}}'
Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System' | Select-Object LocalAccountTokenFilterPolicy,EnableLUA | Format-List
Set-NetFirewallRule -DisplayGroup 'File and Printer Sharing' -Enabled True -ErrorAction Continue
Get-NetFirewallProfile | Format-Table Name,Enabled
$tag = if([Environment]::OSVersion.Version.Build -ge 26100){'ltsc2025'}else{'ltsc2022'}
$c=[Diagnostics.Stopwatch]::StartNew(); docker pull -q mcr.microsoft.com/windows/servercore:$tag; "pull $($c.Elapsed.TotalSeconds) s"
Set-NetFirewallProfile -All -Enabled False
$all=(Get-NetIPAddress -AddressFamily IPv4 | Where-Object IPAddress -ne '127.0.0.1'); $all | Format-Table InterfaceAlias,IPAddress
Get-NetTCPConnection -LocalPort 445 -State Listen | Format-Table LocalAddress
Get-NetAdapterBinding -ComponentID ms_server -AllBindings -ErrorAction SilentlyContinue | Format-Table Name,Enabled
Get-CimInstance Win32_ComputerSystem | Format-List HypervisorPresent,Model; (Get-WindowsFeature Hyper-V).InstallState; Get-Service vmms -ErrorAction SilentlyContinue | Format-List Status
$ips=$all.IPAddress -join ','; $ip=($all | Where-Object InterfaceAlias -like '*nat*').IPAddress | Select-Object -First 1
$image="mcr.microsoft.com/windows/servercore:$tag"
foreach($way in 'process','hyperv'){ foreach($user in 'ContainerAdministrator','ContainerUser'){ "######## $way as $user"
  docker run --rm --isolation=$way --user $user --add-host "target.lab.test:$ip" -v "${w}:c:\w" $image powershell -NoProfile -ExecutionPolicy Bypass -File c:\w\inside.ps1 $env:COMPUTERNAME $ips } }
"######## process, transparent"
docker network create -d transparent t1; docker run --rm --network t1 --add-host "target.lab.test:$ip" -v "${w}:c:\w" $image powershell -NoProfile -ExecutionPolicy Bypass -File c:\w\inside.ps1 $env:COMPUTERNAME $ips
exit 0
