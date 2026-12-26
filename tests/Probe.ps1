if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Refusing to run outside a disposable CI machine.' }
Add-Type -TypeDefinition @'
using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Text;
public static class Seen {
    delegate bool Visit(IntPtr w, IntPtr d);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visit v, IntPtr d);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w, out uint id);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr w, StringBuilder t, int n);
    public static string[] Now() { var f = new List<string>(); EnumWindows((w, d) => { if (IsWindowVisible(w)) { uint id; GetWindowThreadProcessId(w, out id); var t = new StringBuilder(200); GetWindowText(w, t, 200); f.Add(id + " '" + t + "'"); } return true; }, IntPtr.Zero); return f.ToArray(); }
}
'@
(Get-CimInstance Win32_OperatingSystem | Select-Object Caption, Version, BuildNumber | Format-List | Out-String).Trim()
Get-Process | Where-Object Name -match 'SystemSettings|ApplicationFrameHost|explorer|StartMenu' | ForEach-Object { "$($_.Id) $($_.Name)" }
$s = "$env:SystemRoot\System32"
$before = [Seen]::Now()
foreach ($try in @("$s\SystemPropertiesComputerName.exe",''), @("$s\SystemPropertiesAdvanced.exe",''), @("$s\control.exe","$s\sysdm.cpl"), @("$s\rundll32.exe","shell32.dll,Control_RunDLL $s\sysdm.cpl"), @("$s\control.exe",'system'), @('ms-settings:about','')) {
    "== $($try -join ' ')"
    $p = if ($try[1]) { Start-Process $try[0] -ArgumentList $try[1] -PassThru } else { Start-Process $try[0] -PassThru }
    $all = @()
    for ($i = 0; $i -lt 24; $i++) { Start-Sleep -Milliseconds 250; $all += [Seen]::Now() | Where-Object { $_ -notin $before } }
    "  exited: $($p.HasExited) code: $($p.ExitCode)"
    $all | Sort-Object -Unique | ForEach-Object { "  saw $_ ($((Get-Process -Id ([int]($_ -split ' ')[0]) -ErrorAction SilentlyContinue).Name))" }
}
Get-WinEvent -LogName Application -MaxEvents 30 | Where-Object LevelDisplayName -in 'Error','Warning' | Select-Object -First 6 | ForEach-Object { "$($_.TimeCreated) $($_.ProviderName) $($_.Message -replace '\s+',' ')".Substring(0,250) }
exit 0
