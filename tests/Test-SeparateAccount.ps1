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

& "$PSScriptRoot/Set-TestPolicies.ps1"

$release = if ([Environment]::OSVersion.Version.Build -ge 26100) { 'ltsc2025' } else { 'ltsc2022' }
$image = "mcr.microsoft.com/windows/servercore:$release"
# The container service of a fresh machine may not be running yet.
$until = (Get-Date).AddMinutes(3)
while ($true) {
    Start-Service docker -ErrorAction Continue
    docker version *> $null
    if (-not $LASTEXITCODE) { break }
    if ((Get-Date) -gt $until) {
        Get-Service docker | Format-List Name, Status, StartType | Out-String
        Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'docker' } -MaxEvents 20 -ErrorAction SilentlyContinue | Format-List TimeCreated, Message | Out-String
        throw 'The container service does not answer.'
    }
    Start-Sleep 3
}
docker pull -q $image
if ($LASTEXITCODE) { throw 'No container image.' }
# Only now, because the network that containers use is set up on first use.
Set-NetFirewallRule -DisplayGroup 'File and Printer Sharing' -Enabled True
Set-NetFirewallProfile -All -Enabled False
$address = (Get-NetIPAddress -AddressFamily IPv4 | Where-Object InterfaceAlias -like '*nat*' | Select-Object -First 1).IPAddress
docker run -d --name separate --user ContainerAdministrator -v "${work}:c:\work" $image ping.exe -t 127.0.0.1 | Out-Null
if ($LASTEXITCODE) { throw 'The container did not start.' }
# The name leads to the address that containers reach this machine under. Docker's own --add-host has no effect here.
docker exec separate cmd.exe /c "(echo.& echo $address $env:COMPUTERNAME)>> %SystemRoot%\System32\drivers\etc\hosts"
docker exec --user ContainerUser separate powershell.exe -NoProfile -Command "'$env:COMPUTERNAME is ' + [Net.Dns]::GetHostAddresses('$env:COMPUTERNAME') + ', TCP 445 open: ' + [Net.Sockets.TcpClient]::new().ConnectAsync('$env:COMPUTERNAME', 445).Wait(5000)"

# What a company does: the ordinary user may not start Windows PowerShell on the own computer.
$rules = @'
$safer = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\Safer\CodeIdentifiers'
New-Item "$safer\0\Paths\{6d809377-6af0-444b-8957-a3773f02200e}" -Force | Out-Null
New-ItemProperty $safer -Name DefaultLevel -Value 0x40000 -PropertyType DWord -Force | Out-Null
New-ItemProperty $safer -Name TransparentEnabled -Value 1 -PropertyType DWord -Force | Out-Null
New-ItemProperty $safer -Name PolicyScope -Value 0 -PropertyType DWord -Force | Out-Null
$rule = "$safer\0\Paths\{6d809377-6af0-444b-8957-a3773f02200e}"
New-ItemProperty $rule -Name ItemData -Value 'C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe' -PropertyType String -Force | Out-Null
New-ItemProperty $rule -Name SaferFlags -Value 0 -PropertyType DWord -Force | Out-Null
New-Item 'HKLM:\SYSTEM\CurrentControlSet\Control\Srp\Gp' -Force | Out-Null
New-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Srp\Gp' -Name RuleCount -Value 0 -PropertyType DWord -Force | Out-Null
'@
Set-Content "$work\block.ps1" $rules
docker exec separate powershell.exe -NoProfile -ExecutionPolicy Bypass -File c:\work\block.ps1
docker exec --user ContainerUser separate cmd.exe /c "powershell.exe -NoProfile -Command 'still allowed'"
"PowerShell in the container: $LASTEXITCODE"
Get-MpComputerStatus -ErrorAction SilentlyContinue | Format-List AMRunningMode, RealTimeProtectionEnabled | Out-String
function Victims { ((1..2 | ForEach-Object { (Start-Process ping.exe -ArgumentList '-n 3000 127.0.0.77' -PassThru).Id }) -join ',') }
$v = Victims
"== with the debug right: $v"
docker exec --user ContainerUser -e BERADMIN_PROBE=$v separate c:\work\app\BerAdmin.UiChecks.exe separate $env:COMPUTERNAME c:\work\password.txt
secedit /export /cfg "$work\rights.inf" /areas USER_RIGHTS | Out-Null
(Get-Content "$work\rights.inf") | Where-Object { $_ -match 'SeDebug' }
(Get-Content "$work\rights.inf") -replace '^SeDebugPrivilege.*', 'SeDebugPrivilege =' | Set-Content "$work\rights2.inf" -Encoding Unicode
secedit /configure /db "$work\rights.sdb" /cfg "$work\rights2.inf" /areas USER_RIGHTS
$v = Victims
"== without the debug right: $v"
docker exec --user ContainerUser -e BERADMIN_PROBE=$v separate c:\work\app\BerAdmin.UiChecks.exe separate $env:COMPUTERNAME c:\work\password.txt
exit 0
