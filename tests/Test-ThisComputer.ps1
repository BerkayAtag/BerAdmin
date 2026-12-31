# This computer as a chosen account: an ordinary user, who may not start PowerShell, sits here and works with an
# administrator account in BerAdmin. Windows' own prompt answers itself on these machines. Disposable CI machines only.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Refusing to run outside a disposable CI machine.' }
$work = 'C:\work'
New-Item -ItemType Directory "$work\out", "$work\tmp", "$work\shots" -Force | Out-Null
dotnet publish (Join-Path $PSScriptRoot 'BerAdmin.UiChecks') -c Release -r win-x64 --self-contained -o "$work\app"
if ($LASTEXITCODE) { throw 'Publish failed.' }
$system = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System'
Get-ItemProperty $system | Select-Object EnableLUA, ConsentPromptBehaviorAdmin, FilterAdministratorToken | Format-List | Out-String
if ((Get-ItemProperty $system).EnableLUA -ne 1) { throw 'Without user account control this machine shows nothing.' }

$password = 'Test1!' + [guid]::NewGuid().ToString('N')
Set-Content "$work\password.txt" $password -NoNewline
$secret = ConvertTo-SecureString $password -AsPlainText -Force
foreach ($user in 'ordinary', 'remoteadmin', 'remoteuser', 'remotedisabled') { New-LocalUser $user -Password $secret | Out-Null }
foreach ($user in 'remoteadmin', 'remotedisabled') { Add-LocalGroupMember -SID S-1-5-32-544 -Member $user }
Disable-LocalUser remotedisabled
icacls "$work\app" /grant '*S-1-5-32-545:(OI)(CI)RX' | Out-Null
icacls "$work\password.txt" /grant '*S-1-5-32-545:R' | Out-Null
foreach ($folder in 'out', 'tmp', 'shots') { icacls "$work\$folder" /grant '*S-1-5-32-545:(OI)(CI)M' | Out-Null }
New-Item -ItemType Directory C:\beradmin-closed | Out-Null
$closed = [Security.AccessControl.DirectorySecurity]::new()
$closed.SetSecurityDescriptorSddlForm('D:P(A;OICI;FA;;;BA)')
Set-Acl C:\beradmin-closed $closed
Set-Content 'C:\beradmin-closed\kapalı.txt' 'x'
icacls C:\beradmin-closed
# Windows 11 starts its clock service only when it is needed; two ready commands ask it.
Start-Service w32time

& "$PSScriptRoot/Set-TestPolicies.ps1"
# The rules of a company: only administrators may start Windows PowerShell, and they have no right to debug programs, which
# takes away their reach into other people's processes.
$safer = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\Safer\CodeIdentifiers'
$rule = "$safer\0\Paths\{6d809377-6af0-444b-8957-a3773f02200e}"
New-Item $rule -Force | Out-Null
New-ItemProperty $safer -Name DefaultLevel -Value 0x40000 -PropertyType DWord -Force | Out-Null
New-ItemProperty $safer -Name TransparentEnabled -Value 1 -PropertyType DWord -Force | Out-Null
New-ItemProperty $safer -Name PolicyScope -Value 1 -PropertyType DWord -Force | Out-Null
New-ItemProperty $rule -Name ItemData -Value "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -PropertyType String -Force | Out-Null
New-ItemProperty $rule -Name SaferFlags -Value 0 -PropertyType DWord -Force | Out-Null
# Windows looks at the rules only when Group Policy has counted them.
New-Item 'HKLM:\SYSTEM\CurrentControlSet\Control\Srp\Gp' -Force | Out-Null
New-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Srp\Gp' -Name RuleCount -Value 0 -PropertyType DWord -Force | Out-Null
secedit /export /cfg "$work\rights.inf" /areas USER_RIGHTS | Out-Null
(Get-Content "$work\rights.inf") -replace '^SeDebugPrivilege.*', 'SeDebugPrivilege =' | Set-Content "$work\without.inf" -Encoding Unicode
secedit /configure /db "$work\rights.sdb" /cfg "$work\without.inf" /areas USER_RIGHTS
if ($LASTEXITCODE) { throw 'The right was not taken away.' }

# A program of somebody else, in many processes.
$someone = [pscredential]::new("$env:COMPUTERNAME\remoteuser", $secret)
1..39 | ForEach-Object { Start-Process ping.exe -ArgumentList '-n 3000 127.0.0.77' -Credential $someone -WorkingDirectory C:\ -WindowStyle Hidden }
# Programs on one desktop may end each other. This one runs apart from it, which members of this group may have tasks do.
Add-LocalGroupMember -SID S-1-5-32-559 -Member remoteuser
Register-ScheduledTask 'BerAdmin check' -Action (New-ScheduledTaskAction -Execute ping.exe -Argument '-n 3000 127.0.0.77') -User "$env:COMPUTERNAME\remoteuser" -Password $password | Out-Null
Start-ScheduledTask 'BerAdmin check'
Start-Sleep 3
"Processes of the ordinary user, by session: " + (@(Get-Process -Name ping -IncludeUserName | Where-Object UserName -like '*\remoteuser' | Group-Object SessionId | ForEach-Object { "$($_.Name): $($_.Count)" }) -join ', ')

$ordinary = [pscredential]::new("$env:COMPUTERNAME\ordinary", $secret)
$env:TEMP = $env:TMP = "$work\tmp"
$env:BERADMIN_SHOTS = "$work\shots"
$script:failed = @()
function Invoke-Ordinary([string]$Name, [string]$Program, [string]$Arguments, [int]$Minutes) {
    Write-Output "== $Name"
    $run = Start-Process $Program -ArgumentList $Arguments -Credential $ordinary -LoadUserProfile -WorkingDirectory $work -RedirectStandardOutput "$work\out\$Name.txt" -RedirectStandardError "$work\out\$Name-errors.txt" -PassThru
    # Without the handle PowerShell forgets the exit code.
    $null = $run.Handle
    if (-not $run.WaitForExit($Minutes * 60000)) { $run.Kill($true); $script:failed += "$Name took too long" }
    Get-Content "$work\out\$Name.txt", "$work\out\$Name-errors.txt" -Encoding utf8
    if ($run.ExitCode -ne 0) { $script:failed += "$Name ended with $($run.ExitCode)" }
}
Invoke-Ordinary 'all' "$work\app\BerAdmin.UiChecks.exe" "here all $work\password.txt" 40

# BerAdmin in a folder of the ordinary user, which is closed to everybody else.
Invoke-Ordinary 'copy' "$env:SystemRoot\System32\cmd.exe" "/c robocopy $work\app C:\Users\ordinary\BerAdmin /E /NFL /NDL /NJH /NP & if errorlevel 8 (exit 8) else (exit 0)" 5
icacls C:\Users\ordinary
icacls C:\Users\ordinary\BerAdmin
Invoke-Ordinary 'private' 'C:\Users\ordinary\BerAdmin\BerAdmin.UiChecks.exe' "here start $work\password.txt" 5
icacls C:\Users\ordinary\BerAdmin

# Windows as it comes: it asks before a program gets the rights of an administrator.
New-ItemProperty $system -Name ConsentPromptBehaviorAdmin -Value 5 -PropertyType DWord -Force | Out-Null
Invoke-Ordinary 'prompt' "$work\app\BerAdmin.UiChecks.exe" "here prompt $work\password.txt" 8
if ($script:failed) { throw "Failed: $($script:failed -join ', ')" }
