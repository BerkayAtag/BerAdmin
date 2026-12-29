$ErrorActionPreference = 'Continue'
function Pol($file, $entries) {
  $b = New-Object Collections.Generic.List[byte]
  $b.AddRange([Text.Encoding]::ASCII.GetBytes('PReg')); $b.AddRange([BitConverter]::GetBytes(1))
  foreach ($e in $entries) {
    $u = [Text.Encoding]::Unicode
    $data = if ($e[2] -eq 4) { [BitConverter]::GetBytes([int]$e[3]) } else { $u.GetBytes($e[3] + "`0") }
    $b.AddRange($u.GetBytes('[' + $e[0] + "`0;" + $e[1] + "`0;")); $b.AddRange([BitConverter]::GetBytes([int]$e[2])); $b.AddRange($u.GetBytes(';'))
    $b.AddRange([BitConverter]::GetBytes([int]$data.Length)); $b.AddRange($u.GetBytes(';')); $b.AddRange([byte[]]$data); $b.AddRange($u.GetBytes(']'))
  }
  New-Item -ItemType Directory (Split-Path $file) -Force | Out-Null
  [IO.File]::WriteAllBytes($file, $b.ToArray())
}
$gp = "$env:SystemRoot\System32\GroupPolicy"
Pol "$gp\Machine\Registry.pol" @(@('Software\Policies\Microsoft\Windows\WindowsUpdate\AU', 'NoAutoUpdate', 4, 1), @('Software\Policies\Microsoft\Windows\Personalization', 'NoLockScreen', 4, 1), @('Software\Policies\BerAdmin', 'Example', 1, 'text'))
Pol "$gp\User\Registry.pol" @(@('Software\Policies\Microsoft\Windows\Explorer', 'DisableNotificationCenter', 4, 1), @('Software\Policies\Microsoft\Windows\Control Panel\Desktop', 'ScreenSaveTimeOut', 1, '900'), @('Software\Policies\Microsoft\Windows\Control Panel\Desktop', 'ScreenSaveActive', 1, '1'))
Set-Content "$gp\gpt.ini" "[General]`r`ngPCMachineExtensionNames=[{35378EAC-683F-11D2-A89A-00C04FBBCFA2}{D02B1F72-3407-48AE-BA88-E8213C6761F1}]`r`ngPCUserExtensionNames=[{35378EAC-683F-11D2-A89A-00C04FBBCFA2}{D02B1F73-3407-48AE-BA88-E8213C6761F1}]`r`nVersion=65537"
gpupdate /force
"---- why denied"
whoami /user /groups /fo list | Select-String 'Name|Label' | Out-String
gpresult /r /scope computer 2>&1 | Select-Object -First 25 | Out-String
foreach ($way in @('/x', "$env:TEMP\a.xml"), @('/h', "$env:TEMP\a.htm"), @('/x', "$env:SystemRoot\Temp\a.xml"), @('/x', 'C:\a.xml')) { "$way : " + (gpresult /scope computer $way[0] $way[1] /f 2>&1); Test-Path $way[1] }
Get-CimInstance Win32_ComputerSystem | Format-List Name, UserName, Domain | Out-String
Get-CimInstance Win32_UserProfile | Format-Table SID, Loaded, Special, LastUseTime | Out-String
try { $m = Get-WmiObject -Namespace root/rsop -List RsopLoggingModeProvider; $m | Format-List * | Out-String } catch { "$_" }
