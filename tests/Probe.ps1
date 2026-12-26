# Temporary: how PsExec behaves when its output is read, with different names, and in a window.
$ErrorActionPreference = 'Continue'
$env:PSModulePath = $null
$dir = New-Item -ItemType Directory "$env:RUNNER_TEMP\ps" -Force
Invoke-WebRequest 'https://download.sysinternals.com/files/PSTools.zip' -OutFile "$dir\PSTools.zip" -UseBasicParsing
Add-Type -A System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory("$dir\PSTools.zip", "$dir\z")
Get-Content "$dir\z\psversion.txt"
$exe = "$dir\z\PsExec64.exe"
$ip = (Get-NetIPConfiguration | Where-Object { $_.IPv4DefaultGateway } | Select-Object -First 1).IPv4Address.IPAddress

function Run([string]$arguments, [string]$stdin = 'closed', [string]$program = $exe) {
    $s = [Diagnostics.ProcessStartInfo]::new($program, '-accepteula -nobanner ' + $arguments); $s.UseShellExecute = $false; $s.CreateNoWindow = $true
    $s.RedirectStandardOutput = $true; $s.RedirectStandardError = $true; $s.RedirectStandardInput = $stdin -ne 'inherited'
    $w = [Diagnostics.Stopwatch]::StartNew(); $p = [Diagnostics.Process]::Start($s); if ($stdin -eq 'closed') { $p.StandardInput.Close() }
    $e = $p.StandardError.ReadToEndAsync(); $o = $p.StandardOutput.ReadToEndAsync()
    $late = ''
    if (!$p.WaitForExit(30000)) { $p.Kill(); $p.WaitForExit(); $late = 'TIMEOUT ' }
    [pscustomobject]@{ Exit = $late + $p.ExitCode; Seconds = [math]::Round($w.Elapsed.TotalSeconds,1); Out = $o.Result; Err = ($e.Result -split '[\r\n]+' | Where-Object { $_.Trim() } | Select-Object -Last 2) -join ' / ' }
}
function Show($label, $r) { "== $label : exit $($r.Exit), $($r.Seconds) s, out $($r.Out.Length) '" + $r.Out.Substring(0,[math]::Min(60,$r.Out.Length)).Trim() + "' err: " + $r.Err }

Add-Type -TypeDefinition @'
using System; using System.Text; using System.Runtime.InteropServices; using Microsoft.Win32.SafeHandles;
public static class Con {
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Explicit, CharSet = CharSet.Unicode, Size = 20)]
    struct Key { [FieldOffset(0)] public short Type; [FieldOffset(4)] public int Down; [FieldOffset(8)] public short Repeat; [FieldOffset(10)] public short Code; [FieldOffset(14)] public char Char; [FieldOffset(16)] public int State; }
    [StructLayout(LayoutKind.Sequential)] struct Info { public short W, H, X, Y, A, L, T, R, B, MW, MH; }
    [DllImport("kernel32.dll")] static extern bool FreeConsole();
    [DllImport("kernel32.dll")] static extern bool AttachConsole(int p);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr x, uint m, uint f, IntPtr t);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "WriteConsoleInputW")] static extern bool Write(SafeFileHandle c, ref Key k, int n, out int w);
    [DllImport("kernel32.dll")] static extern bool GetConsoleScreenBufferInfo(SafeFileHandle c, out Info i);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "ReadConsoleOutputCharacterW")] static extern bool Read(SafeFileHandle c, [Out] char[] t, int l, int p, out int r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "VkKeyScanW")] static extern short Scan(char c);
    public static void Type(int p, string line) {
        FreeConsole(); if (!AttachConsole(p)) return;
        using (var c = CreateFile("CONIN$", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            foreach (char ch in line + "\r") foreach (int d in new[] { 1, 0 }) { short s = Scan(ch); int w; var k = new Key { Type = 1, Down = d, Repeat = 1, Code = (short)(s & 255), Char = ch, State = (s & 0x100) != 0 ? 16 : 0 }; Write(c, ref k, 1, out w); }
        FreeConsole();
    }
    public static string Screen(int p) {
        FreeConsole(); if (!AttachConsole(p)) return "(gone)";
        var text = new StringBuilder();
        using (var c = CreateFile("CONOUT$", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) {
            Info i; if (GetConsoleScreenBufferInfo(c, out i)) for (int y = 0; y <= i.Y; y++) { var l = new char[i.W]; int r; Read(c, l, l.Length, y << 16, out r); text.AppendLine("   | " + new string(l, 0, r).TrimEnd()); }
        }
        FreeConsole(); return text.ToString();
    }
}
'@

function State { 'service: ' + (Get-Service PSEXESVC* -ErrorAction SilentlyContinue | ForEach-Object { $_.Name + ' ' + $_.Status }) + '; files: ' + (Get-ChildItem $env:SystemRoot -Filter PSEXE* | ForEach-Object Name) + '; shells: ' + @(Get-CimInstance Win32_Process -Filter "Name='cmd.exe' or Name='powershell.exe'" | ForEach-Object { $_.CommandLine } | Where-Object { $_ -match 'MARK' }).Count }
'---- waiting between two names'
foreach ($wait in 1, 5, 11, 16, 30) {
    Show "first name" (Run '\\beradmin-target.lab.test cmd.exe /c hostname' 'open'); State
    Start-Sleep $wait
    Show "other name after $wait s" (Run '\\beradmin-target cmd.exe /c hostname' 'open')
    Show "first name again" (Run '\\beradmin-target.lab.test cmd.exe /c hostname' 'open')
    Start-Sleep 40
}
'---- same name, output'
foreach ($i in 1..4) { Show "sleep at the end $i" (Run '\\beradmin-target.lab.test powershell.exe -NoProfile -NonInteractive -InputFormat None -Command "Start-Sleep 2; [Console]::Out.Write(''B'' + ''A'' * 200000 + ''E''); [Console]::Out.Flush(); Start-Sleep 2"' 'open') }
Show "cmd slow" (Run '\\beradmin-target.lab.test cmd.exe /c "ping -n 3 127.0.0.1 & hostname & ping -n 3 127.0.0.1"' 'open')
State
'---- windows'
foreach ($case in @(
    @('cmd', "cmd.exe /k 'prompt [%COMPUTERNAME%] `$P`$G& rem MARK'", @('echo %COMPUTERNAME% ${ğüşıöç}', 'dir /b C:\Windows\System32\drivers\etc', 'cd \Windows', 'exit')),
    @('cmd closed with X', "cmd.exe /k 'prompt [%COMPUTERNAME%] `$P`$G& rem MARK'", @('echo here')),
    @('cmd killed', "cmd.exe /k 'prompt [%COMPUTERNAME%] `$P`$G& rem MARK'", @('echo here')),
    @('powershell named prompt', "powershell.exe -NoLogo -NoProfile -NoExit -Command 'function prompt { [string]::Concat([char]91, [Environment]::MachineName, [char]93, [char]32, `$PWD.Path, [char]62, [char]32) } # MARK'", @('$x = 5', '$x * 7', 'cd \Windows', 'Get-Item C:\nothing', 'exit')))) {
    $p = Start-Process powershell.exe -PassThru -ArgumentList '-NoLogo','-NoProfile','-NoExit','-Command',"& '$exe' -accepteula -nobanner \\beradmin-target.lab.test $($case[1])"
    Start-Sleep 8
    foreach ($line in $case[2]) { [Con]::Type($p.Id, $line); Start-Sleep -Milliseconds 1500 }
    Start-Sleep 3
    "== window $($case[0])"; [Con]::Screen($p.Id); State
    if ($case[0] -match 'X') { $h = (Get-Process -Id $p.Id).MainWindowHandle; "handle $h"; [void][Con]::PostMessage($h, 16, 0, 0) }
    else { Stop-Process -Id $p.Id -Force; Get-Process PsExec64 -ErrorAction SilentlyContinue | Stop-Process -Force }
    Start-Sleep 6; 'after closing: ' + (State)
    if (Get-Process PsExec64 -ErrorAction SilentlyContinue) { 'PsExec64 still runs'; Get-Process PsExec64 | Stop-Process -Force }
    Start-Sleep 5
}
Start-Sleep 60; 'a minute later: ' + (State)
exit 0
