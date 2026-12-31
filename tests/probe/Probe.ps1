New-Item -ItemType Directory C:\probe\tmp -Force | Out-Null; $env:TEMP = $env:TMP = 'C:\probe\tmp'
. C:\probe\Native.ps1
$p = $env:COMPUTERNAME; $pw = Get-Content C:\probe\password.txt
"who: " + (whoami) + ' admin=' + ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators')
$ip = ([Net.Dns]::GetHostAddresses($p) | Where-Object AddressFamily -eq InterNetwork | Select-Object -First 1).ToString()
foreach ($h in $p, 'localhost', '127.0.0.1', $ip) {
  "$h self:               " + [W]::Reach($h)
  "$h netonly:            " + [W]::As($h, $p, 'boss', $pw, $null, $null)
  "$h netonly wrong:      " + [W]::As($h, $p, 'boss', 'wrong', $null, $null)
  "$h explicit:           " + [W]::As($h, $p, 'boss', $pw, "$p\boss", $pw)
  "$h explicit wrong:     " + [W]::As($h, $p, 'boss', 'wrong', "$p\boss", 'wrong')
}
"self again: " + [W]::Reach($p)
'psexec -u -p'
& C:\probe\PsExec64.exe -accepteula -nobanner "\\$p" -u "$p\boss" -p $pw cmd.exe /c "whoami /all > C:\probe\out\who-userpass.txt" 2>&1 | ForEach-Object { "$_" }
"exit $LASTEXITCODE"
Start-Sleep 15
'psexec in a netonly process'
[W]::Start('boss', $p, $pw, 2, "C:\probe\PsExec64.exe -accepteula -nobanner \\$p cmd.exe /c ""whoami /all > C:\probe\out\who-netonly.txt""")
Start-Sleep 15
'psexec after an explicit connection in a netonly process'
[W]::Start('boss', $p, $pw, 2, "powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\probe\Inner.ps1")
Get-Content C:\probe\out\inner.txt
Start-Sleep 15
'as the account itself'
[W]::Start('boss', $p, $pw, 1, "cmd.exe /c ""whoami /all > C:\probe\out\who-account.txt""")
Start-Sleep 3
'as the account itself, asking for its full rights'
[W]::Start('boss', $p, $pw, 1, "powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\probe\Raise.ps1")
Get-Content C:\probe\out\raise.txt
'winrs'
& winrs.exe "-r:http://${p}:5985" "-u:$p\boss" "-p:$pw" whoami 2>&1 | ForEach-Object { "$_" }
