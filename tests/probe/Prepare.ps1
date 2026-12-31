# Temporary: how does Windows treat another account when a computer connects to itself?
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'CI only' }
$system = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System'
Get-ItemProperty $system | Select-Object EnableLUA, ConsentPromptBehaviorAdmin, LocalAccountTokenFilterPolicy, FilterAdministratorToken | Format-List | Out-String
New-ItemProperty $system -Name LocalAccountTokenFilterPolicy -Value 1 -PropertyType DWord -Force | Out-Null
$place = 'C:\probe'
New-Item -ItemType Directory "$place\out" -Force | Out-Null
icacls $place /grant '*S-1-1-0:(OI)(CI)F' | Out-Null
Copy-Item "$PSScriptRoot\*.ps1" $place
Invoke-WebRequest https://download.sysinternals.com/files/PSTools.zip -OutFile "$place\tools.zip"
Expand-Archive "$place\tools.zip" "$place\tools"
Copy-Item "$place\tools\PsExec64.exe" $place
$password = 'Test1!' + [guid]::NewGuid().ToString('N').Substring(0, 12)
Set-Content "$place\password.txt" $password -NoNewline
$secret = ConvertTo-SecureString $password -AsPlainText -Force
New-LocalUser plain -Password $secret | Out-Null
New-LocalUser boss -Password $secret | Out-Null
Add-LocalGroupMember -SID S-1-5-32-544 -Member boss
Set-Service RemoteRegistry -StartupType Manual
Start-Service RemoteRegistry
"addresses of ${env:COMPUTERNAME}: " + ([Net.Dns]::GetHostAddresses($env:COMPUTERNAME) -join ', ')
$plain = [pscredential]::new("$env:COMPUTERNAME\plain", $secret)
$run = Start-Process "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -ArgumentList '-NoProfile -ExecutionPolicy Bypass -File C:\probe\Probe.ps1' -Credential $plain -WorkingDirectory C:\probe -RedirectStandardOutput C:\probe\out\probe.txt -RedirectStandardError C:\probe\out\errors.txt -PassThru -WindowStyle Hidden
if (-not $run.WaitForExit(600000)) { 'too long'; $run.Kill() }
Get-Content C:\probe\out\probe.txt
'--- errors'
Get-Content C:\probe\out\errors.txt
Get-ChildItem C:\probe\out -Filter who-*.txt | ForEach-Object { "--- $($_.Name)"; Get-Content $_ }
