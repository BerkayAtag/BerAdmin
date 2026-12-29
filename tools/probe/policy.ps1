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
foreach ($scope in 'computer', 'user') {
  $clock = [Diagnostics.Stopwatch]::StartNew()
  gpresult /scope $scope /x "$env:TEMP\$scope.xml" /f
  "$scope exit $LASTEXITCODE after $($clock.ElapsedMilliseconds) ms, $((Get-Item "$env:TEMP\$scope.xml").Length) bytes"
  $text = Get-Content "$env:TEMP\$scope.xml" -Raw
  [regex]::Replace($text, '(<q\d+:(Explain|Supported)>)[^<]{60,}(</q\d+:(Explain|Supported)>)', '$1...$3')
}
"---- named user"
gpresult /scope user /user "$env:USERDOMAIN\$env:USERNAME" /x "$env:TEMP\named.xml" /f; "exit $LASTEXITCODE"
gpresult /scope user /user "nobody" /x "$env:TEMP\nobody.xml" /f; "exit $LASTEXITCODE"
"---- HKU"
[Microsoft.Win32.Registry]::Users.GetSubKeyNames()
"---- rsop wmi"
Get-CimInstance -Namespace root/rsop/computer -ClassName RSOP_GPO | Format-List | Out-String
Get-CimInstance -Namespace root/rsop/computer -ClassName RSOP_RegistryPolicySetting | Select-Object -First 5 | Format-List | Out-String
Get-CimInstance -Namespace root/rsop/user -ClassName __NAMESPACE | Format-List | Out-String
