# Temporary: how long the target must rest between two of its names.
$env:PSModulePath = $null
$dir = New-Item -ItemType Directory "$env:RUNNER_TEMP\ps" -Force
Invoke-WebRequest 'https://download.sysinternals.com/files/PSTools.zip' -OutFile "$dir\PSTools.zip" -UseBasicParsing
Add-Type -A System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory("$dir\PSTools.zip", "$dir\z")
$exe = "$dir\z\PsExec64.exe"
function Go([string]$name) {
    $s = [Diagnostics.ProcessStartInfo]::new($exe, "-accepteula -nobanner \\$name cmd.exe /c exit 7"); $s.UseShellExecute = $false; $s.CreateNoWindow = $true
    $s.RedirectStandardOutput = $true; $s.RedirectStandardError = $true; $s.RedirectStandardInput = $true
    $p = [Diagnostics.Process]::Start($s); $p.StandardInput.Close(); $e = $p.StandardError.ReadToEndAsync(); [void]$p.StandardOutput.ReadToEnd(); $p.WaitForExit()
    $p.ExitCode
}
function State { ((Get-ChildItem $env:SystemRoot -Filter PSEXE* | ForEach-Object { "$($_.Name) $($_.Length) $($_.LastWriteTime.ToString('HH:mm:ss.fff'))" }) -join ', ') + ' | open: ' + ((Get-SmbOpenFile | Where-Object Path -match 'PSEXE' | ForEach-Object { "$($_.Path) by $($_.ClientComputerName)" }) -join ', ') + ' | service: ' + (Get-Service PSEXESVC -ErrorAction SilentlyContinue).Status }
$a = 'beradmin-target.lab.test'; $b = 'beradmin-target'
foreach ($rest in 11, 14, 17, 20, 25, 35, 60) {
    "== first $(Go $a); state: $(State)"
    "   other at once $(Go $b); state: $(State)"
    Start-Sleep $rest
    "   state after the rest: $(State)"
    "   other after $rest s: $(Go $b)"
    Start-Sleep 60
}
'== share touched only'
"first $(Go $a)"; [void](Test-Path "\\$b\ADMIN$\Temp"); Start-Sleep 11; "other after touching and 11 s: $(Go $b)"; Start-Sleep 60
"first $(Go $a)"; Start-Sleep 11; "other: $(Go $b)"; Start-Sleep 11; "first: $(Go $a)"; Start-Sleep 11; "other: $(Go $b)"
exit 0
