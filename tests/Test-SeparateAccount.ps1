# Runs BerAdmin's remote part as an ordinary user in a Windows container, towards the machine that hosts it. To the network
# these are two computers, so only the chosen administrator account opens the way. Disposable CI machines only.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Refusing to run outside a disposable CI machine.' }
$work = Join-Path $env:RUNNER_TEMP 'separate'
dotnet publish (Join-Path $PSScriptRoot 'BerAdmin.UiChecks') -c Release -r win-x64 --self-contained -o "$work\app"
if ($LASTEXITCODE) { throw 'Publish failed.' }
Invoke-WebRequest https://download.sysinternals.com/files/PSTools.zip -OutFile "$work\tools.zip"
Expand-Archive "$work\tools.zip" "$work\tools"
Copy-Item "$work\tools\PsExec64.exe" $work

$password = 'Test1!' + [guid]::NewGuid().ToString('N')
Set-Content "$work\password.txt" $password -NoNewline
$secret = ConvertTo-SecureString $password -AsPlainText -Force
foreach ($user in 'remoteadmin', 'remoteuser', 'remotedisabled') { New-LocalUser $user -Password $secret | Out-Null }
foreach ($user in 'remoteadmin', 'remotedisabled') { Add-LocalGroupMember -SID S-1-5-32-544 -Member $user }
Disable-LocalUser remotedisabled
New-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System' -Name LocalAccountTokenFilterPolicy -Value 1 -PropertyType DWord -Force | Out-Null
Set-NetFirewallProfile -All -Enabled False

$release = if ([Environment]::OSVersion.Version.Build -ge 26100) { 'ltsc2025' } else { 'ltsc2022' }
$image = "mcr.microsoft.com/windows/servercore:$release"
docker pull -q $image
if ($LASTEXITCODE) { throw 'No container image.' }
$address = (Get-NetIPAddress -AddressFamily IPv4 | Where-Object InterfaceAlias -like '*nat*' | Select-Object -First 1).IPAddress
docker run --rm --user ContainerUser --add-host "${env:COMPUTERNAME}:$address" -v "${work}:c:\work" $image c:\work\app\BerAdmin.UiChecks.exe separate $env:COMPUTERNAME c:\work\password.txt
if ($LASTEXITCODE) { throw "The checks in the container failed: $LASTEXITCODE" }
