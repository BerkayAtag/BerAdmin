# Turns a disposable CI machine into its own remote target: a name in the hosts file, WinRM on both ports,
# administrative shares and remote consoles under that name. Never run this on a computer you use.
param([string]$Name = 'beradmin-target.lab.test')
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Refusing to run outside a disposable CI machine.' }
$short = $Name.Split('.')[0]
$address = (Get-NetIPConfiguration | Where-Object { $_.IPv4DefaultGateway } | Select-Object -First 1).IPv4Address.IPAddress
Add-Content -Path "$env:SystemRoot\System32\drivers\etc\hosts" -Value "`r`n$address $Name`r`n$address $short"
Clear-DnsClientCache

# Windows refuses sign-in to itself under another name, and filters remote administrators, unless told otherwise.
$lsa = 'HKLM:\SYSTEM\CurrentControlSet\Control\Lsa'
New-ItemProperty $lsa -Name DisableLoopbackCheck -Value 1 -PropertyType DWord -Force | Out-Null
New-ItemProperty "$lsa\MSV1_0" -Name BackConnectionHostNames -Value @($Name, $short) -PropertyType MultiString -Force | Out-Null
New-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters' -Name DisableStrictNameChecking -Value 1 -PropertyType DWord -Force | Out-Null
New-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System' -Name LocalAccountTokenFilterPolicy -Value 1 -PropertyType DWord -Force | Out-Null
# A machine that has only just started may still be busy with the service.
for ($try = 1; ; $try++) {
    try { Restart-Service LanmanServer -Force; break }
    catch { if ($try -eq 6) { throw }; Write-Output "LanmanServer, try ${try}: $_"; Start-Sleep 10 }
}

Get-NetConnectionProfile | Set-NetConnectionProfile -NetworkCategory Private
Enable-PSRemoting -Force -SkipNetworkProfileCheck | Out-Null
$certificate = New-SelfSignedCertificate -DnsName $Name -CertStoreLocation Cert:\LocalMachine\My
$file = Join-Path $env:RUNNER_TEMP 'target.cer'
Export-Certificate -Cert $certificate -FilePath $file | Out-Null
Import-Certificate -FilePath $file -CertStoreLocation Cert:\LocalMachine\Root | Out-Null
Get-ChildItem WSMan:\localhost\Listener | Where-Object { $_.Keys -contains 'Transport=HTTPS' } | Remove-Item -Recurse
New-Item -Path WSMan:\localhost\Listener -Transport HTTPS -Address * -CertificateThumbPrint $certificate.Thumbprint -Force | Out-Null
# Without a domain there is no Kerberos, and Windows then wants to be told which computers it may sign in to.
Set-Item WSMan:\localhost\Client\TrustedHosts -Value "$Name,$short" -Force

Set-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server' -Name fDenyTSConnections -Value 0
Enable-NetFirewallRule -Group '@FirewallAPI.dll,-28752' -ErrorAction SilentlyContinue

# The administrator account that BerAdmin is given. Nobody signs in with it.
$password = 'Test1!' + [guid]::NewGuid().ToString('N')
New-LocalUser remoteadmin -Password (ConvertTo-SecureString $password -AsPlainText -Force) | Out-Null
Add-LocalGroupMember -SID S-1-5-32-544 -Member remoteadmin
Set-Content (Join-Path $env:RUNNER_TEMP 'remoteadmin.txt') $password -NoNewline

& "$PSScriptRoot/Set-TestPolicies.ps1"

# Back to what Windows ships with: no execution policy value at all.
& "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -Command {
    Set-ExecutionPolicy Undefined -Scope CurrentUser -Force -ErrorAction SilentlyContinue
    Set-ExecutionPolicy Undefined -Scope LocalMachine -Force -ErrorAction SilentlyContinue
    'Execution policy without a setting: ' + (Get-ExecutionPolicy)
}
Write-Output "Target $Name = $address"
exit 0
