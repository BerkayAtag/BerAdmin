$env:TEMP = $env:TMP = 'C:\probe\tmp'
. C:\probe\Native.ps1
$p = $env:COMPUTERNAME; $pw = Get-Content C:\probe\password.txt
& {
"connect=" + [W]::Connect("\\$p\IPC$", "$p\boss", $pw)
[W]::Reach($p)
& C:\probe\PsExec64.exe -accepteula -nobanner "\\$p" cmd.exe /c "whoami /all > C:\probe\out\who-explicit.txt" 2>&1 | ForEach-Object { "$_" }
"exit $LASTEXITCODE"
} *> C:\probe\out\inner.txt
