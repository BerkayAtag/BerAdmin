$env:TEMP = $env:TMP = 'C:\probe\tmp'
& {
"before: " + [Security.Principal.WindowsIdentity]::GetCurrent().Name + ' admin=' + ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators') + ' interactive=' + [Environment]::UserInteractive
try { $r = Start-Process cmd.exe -ArgumentList '/c whoami /all > C:\probe\out\who-raised.txt' -Verb RunAs -PassThru -WindowStyle Hidden; $r.WaitForExit(20000); 'exit ' + $r.ExitCode } catch { "failed: $_" }
} *> C:\probe\out\raise.txt
