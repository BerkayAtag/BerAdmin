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

'---- names'
foreach ($round in 1,2) { foreach ($t in 'beradmin-target.lab.test', $ip, 'beradmin-target', $env:COMPUTERNAME) { Show "name $t" (Run "\\$t cmd.exe /c hostname" 'open'); Start-Sleep 2 } }
Show 'name fqdn 32 bit' (Run '\\beradmin-target.lab.test cmd.exe /c hostname' 'open' "$dir\z\PsExec.exe")
Show 'name fqdn -i' (Run '-i \\beradmin-target.lab.test cmd.exe /c hostname' 'open')
Show 'name fqdn -s' (Run '-s \\beradmin-target.lab.test cmd.exe /c hostname' 'open')
Show 'name fqdn -h' (Run '-h \\beradmin-target.lab.test cmd.exe /c hostname' 'open')

'---- reading output'
$small = '"''hello '' + [Environment]::MachineName"'
$big = '"''BEGIN''; 1..2000 | ForEach-Object { ''A'' * 100 }; ''END''"'
$one = '"[Console]::Out.Write(''B'' + ''A'' * 200000 + ''E'')"'
$slow = '"[Console]::Out.Write(''B'' + ''A'' * 200000 + ''E''); [Console]::Out.Flush(); Start-Sleep 2"'
foreach ($switch in '', '-i ', '-s ', '-h ') {
    foreach ($stdin in 'closed','open','inherited') {
        foreach ($pair in @{small=$small}, @{big=$big}, @{one=$one}, @{slow=$slow}) {
            $n = @($pair.Keys)[0]
            Show "[$switch] $stdin $n" (Run "$switch\\beradmin-target powershell.exe -NoProfile -NonInteractive -InputFormat None -Command $($pair[$n])" $stdin)
        }
    }
}
foreach ($i in 1..6) { Show "repeat open one $i" (Run "\\beradmin-target powershell.exe -NoProfile -NonInteractive -InputFormat None -Command $one" 'open') }

'---- windows'
Add-Type -TypeDefinition @'
using System; using System.Text; using System.Runtime.InteropServices; using Microsoft.Win32.SafeHandles;
public static class Con {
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
foreach ($case in @(
    @('cmd', '', "cmd.exe /k 'prompt [%COMPUTERNAME%] `$P`$G'", @('echo %COMPUTERNAME% %SESSIONNAME%', 'dir /b C:\Windows\System32\drivers\etc', 'exit')),
    @('cmd -i', '-i', "cmd.exe /k 'prompt [%COMPUTERNAME%] `$P`$G'", @('echo %COMPUTERNAME% %SESSIONNAME%', 'dir /b C:\Windows\System32\drivers\etc', 'exit')),
    @('powershell', '', 'powershell.exe -NoLogo -NoProfile', @('$x = 5', '$x * 7', 'Get-Service Winmgmt', 'foreach ($i in 1..2) {', '$i', '}', '', 'Get-Item C:\nothing', 'exit')),
    @('powershell -i', '-i', 'powershell.exe -NoLogo -NoProfile', @('$x = 5', '$x * 7', 'exit')),
    @('powershell -File -', '', 'powershell.exe -NoLogo -NoProfile -File -', @('$x = 5', '$x * 7', 'Get-Service Winmgmt', 'foreach ($i in 1..2) {', '$i', '}', '', 'exit')))) {
    $p = Start-Process powershell.exe -PassThru -ArgumentList '-NoLogo','-NoProfile','-NoExit','-Command',"& '$exe' -accepteula -nobanner $($case[1]) \\beradmin-target $($case[2])"
    Start-Sleep 8
    foreach ($line in $case[3]) { [Con]::Type($p.Id, $line); Start-Sleep -Milliseconds 1500 }
    Start-Sleep 3
    "== window $($case[0])"; [Con]::Screen($p.Id)
    Stop-Process -Id $p.Id -Force; Get-Process PsExec64 -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2
    'service after closing: ' + (Get-Service PSEXESVC* -ErrorAction SilentlyContinue | ForEach-Object { $_.Name + ' ' + $_.Status })
}
(Get-ChildItem $env:SystemRoot -Filter PSEXE*).Name
exit 0
