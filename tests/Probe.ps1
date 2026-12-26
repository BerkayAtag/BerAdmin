# Temporary: how PsExec behaves when its output is read and when commands are long.
$ErrorActionPreference = 'Continue'
$env:PSModulePath = $null
$dir = New-Item -ItemType Directory "$env:RUNNER_TEMP\ps" -Force
foreach ($u in 'https://download.sysinternals.com/files/PSTools.zip','https://live.sysinternals.com/PsExec64.exe') {
    $w = [Diagnostics.Stopwatch]::StartNew()
    try { Invoke-WebRequest $u -OutFile "$dir\$(Split-Path $u -Leaf)" -UseBasicParsing; "$u ok $($w.Elapsed.TotalSeconds) s $((Get-Item "$dir\$(Split-Path $u -Leaf)").Length)" } catch { "$u FAILED $_" }
}
Add-Type -A System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory("$dir\PSTools.zip", "$dir\z"); (Get-ChildItem "$dir\z").Name -join ' '
$exe = "$dir\z\PsExec64.exe"
Get-AuthenticodeSignature $exe | Format-List Status, @{n='Subject';e={$_.SignerCertificate.Subject}}, @{n='Issuer';e={$_.SignerCertificate.Issuer}}
[Diagnostics.FileVersionInfo]::GetVersionInfo($exe) | Format-List ProductName, OriginalFilename, InternalName, CompanyName, FileVersion
function Run([string]$arguments) {
    $s = [Diagnostics.ProcessStartInfo]::new($exe, $arguments); $s.UseShellExecute = $false; $s.CreateNoWindow = $true
    $s.RedirectStandardOutput = $true; $s.RedirectStandardError = $true; $s.RedirectStandardInput = $true
    $w = [Diagnostics.Stopwatch]::StartNew(); $p = [Diagnostics.Process]::Start($s); $p.StandardInput.Close()
    $e = $p.StandardError.ReadToEndAsync(); $o = $p.StandardOutput.ReadToEndAsync()
    if (!$p.WaitForExit(90000)) { $p.Kill(); "TIMEOUT" }
    [pscustomobject]@{ Exit = $p.ExitCode; Seconds = [math]::Round($w.Elapsed.TotalSeconds,1); Out = $o.Result; Err = $e.Result }
}
function Show($label, $r) { "== $label : exit $($r.Exit), $($r.Seconds) s, out $($r.Out.Length)"; "   out: " + $r.Out.Substring(0,[math]::Min(500,$r.Out.Length)).Trim(); "   err: " + $r.Err.Trim() }
$ip = (Get-NetIPConfiguration | Where-Object { $_.IPv4DefaultGateway } | Select-Object -First 1).IPv4Address.IPAddress
foreach ($t in 'beradmin-target','beradmin-target.lab.test',$ip,'no-such-machine.lab.test') {
    Show "cmd on $t" (Run "-accepteula -nobanner \\$t cmd.exe /c `"whoami & hostname & ver & exit 3`"")
}
Show 'timeout option' (Run "-accepteula -nobanner -n 10 \\10.255.255.1 cmd.exe /c ver")
Show 'powershell' (Run "-accepteula -nobanner \\beradmin-target powershell.exe -NoLogo -NoProfile -NonInteractive -Command `"'user ' + [Environment]::UserName + ' x64 ' + [Environment]::Is64BitProcess; [Console]::OutputEncoding.CodePage; Get-ExecutionPolicy`"")
foreach ($n in 1000, 4000, 8000, 16000) {
    $pad = 'x' * $n
    Show "command of $n" (Run "-accepteula -nobanner \\beradmin-target powershell.exe -NoProfile -NonInteractive -Command `"'$pad'.Length`"")
}
foreach ($i in 1..4) {
    $r = Run "-accepteula -nobanner \\beradmin-target powershell.exe -NoProfile -NonInteractive -Command `"'BEGIN'; 1..2000 | ForEach-Object { 'A' * 100 }; 'END'`""
    "== big $i : exit $($r.Exit), $($r.Seconds) s, length $($r.Out.Length) of about 204010, ends '$($r.Out.Substring([math]::Max(0,$r.Out.Length-10)).Trim())'"
}
Get-Service PSEXESVC -ErrorAction SilentlyContinue | Format-Table; Test-Path "$env:SystemRoot\PSEXESVC.exe"
reg query HKCU\Software\Sysinternals /s
exit 0
