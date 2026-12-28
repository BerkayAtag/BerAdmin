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
$ip=(Get-NetIPAddress -InterfaceAlias '*nat*' -AddressFamily IPv4).IPAddress | Select-Object -First 1; "gateway $ip"
$script=@('powershell','-NoProfile','-ExecutionPolicy','Bypass','-File','c:\w\inside.ps1',$env:COMPUTERNAME)
foreach($policy in $null,1){
  if($policy -ne $null){ New-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System' LocalAccountTokenFilterPolicy -Value 1 -PropertyType DWord -Force | Out-Null }
  else { Remove-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System' LocalAccountTokenFilterPolicy -ErrorAction SilentlyContinue }
  foreach($user in 'ContainerAdministrator','ContainerUser'){ "######## policy $policy as $user"
    docker run --rm --user $user --add-host "target.lab.test:$ip" -v "${w}:c:\w" mcr.microsoft.com/windows/servercore:$tag @script }
}
exit 0
