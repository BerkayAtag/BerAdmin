$ErrorActionPreference = 'Continue'
Add-Type -TypeDefinition @'
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class W {
  public delegate bool V(IntPtr w, IntPtr d);
  [DllImport("user32.dll")] public static extern bool EnumWindows(V v, IntPtr d);
  [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr p, V v, IntPtr d);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr w);
  [DllImport("user32.dll")] public static extern int GetDlgCtrlID(IntPtr w);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr w, out uint p);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr w, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr w, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr SendMessageTimeout(IntPtr w, uint m, IntPtr a, StringBuilder b, uint f, uint t, out IntPtr r);
  [DllImport("user32.dll", CharSet=CharSet.Unicode, EntryPoint="SendMessageTimeoutW")] public static extern IntPtr SendText(IntPtr w, uint m, IntPtr a, string b, uint f, uint t, out IntPtr r);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr w, uint m, IntPtr a, IntPtr b);
  [DllImport("user32.dll")] public static extern IntPtr GetMenu(IntPtr w);
  [DllImport("user32.dll")] public static extern IntPtr GetSubMenu(IntPtr m, int i);
  [DllImport("user32.dll")] public static extern int GetMenuItemCount(IntPtr m);
  [DllImport("user32.dll")] public static extern uint GetMenuItemID(IntPtr m, int i);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetMenuString(IntPtr m, uint i, StringBuilder s, int n, uint f);
  public static string Class(IntPtr w){var s=new StringBuilder(256);GetClassName(w,s,256);return s.ToString();}
  public static string Text(IntPtr w){var s=new StringBuilder(512);IntPtr r;SendMessageTimeout(w,0x0D,(IntPtr)512,s,2,1000,out r);return s.ToString();}
  public static IntPtr[] Tops(int pid){var l=new List<IntPtr>();EnumWindows((w,d)=>{uint p;GetWindowThreadProcessId(w,out p);if(p==pid&&IsWindowVisible(w))l.Add(w);return true;},IntPtr.Zero);return l.ToArray();}
  public static IntPtr[] Kids(IntPtr t){var l=new List<IntPtr>();EnumChildWindows(t,(w,d)=>{l.Add(w);return true;},IntPtr.Zero);return l.ToArray();}
}
'@
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
function Dump($id, $label) {
  Write-Output "-- $label"
  foreach ($top in [W]::Tops($id)) {
    Write-Output ("TOP {0:X} {1} '{2}'" -f [long]$top, [W]::Class($top), [W]::Text($top))
    foreach ($kid in [W]::Kids($top)) { Write-Output ("    {0:X} id={1} {2} '{3}' visible={4}" -f [long]$kid, [W]::GetDlgCtrlID($kid), [W]::Class($kid), [W]::Text($kid), [W]::IsWindowVisible($kid)) }
  }
}
function Tree($top) {
  $root = [Windows.Automation.AutomationElement]::FromHandle($top)
  $c = New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::TreeItem)
  foreach ($i in $root.FindAll('Descendants', $c)) { Write-Output "    item '$($i.Current.Name)'" }
}
$address = (Get-NetIPConfiguration | Where-Object { $_.IPv4DefaultGateway } | Select-Object -First 1).IPv4Address.IPAddress
$name = 'beradmin-target.lab.test'
Add-Content "$env:SystemRoot\System32\drivers\etc\hosts" "`r`n$address $name`r`n$address beradmin-target"
$lsa = 'HKLM:\SYSTEM\CurrentControlSet\Control\Lsa'
New-ItemProperty $lsa -Name DisableLoopbackCheck -Value 1 -PropertyType DWord -Force | Out-Null
New-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters' -Name DisableStrictNameChecking -Value 1 -PropertyType DWord -Force | Out-Null
Restart-Service LanmanServer -Force
Get-Service RemoteRegistry | Format-List Name, Status, StartType | Out-String
$was = (Get-Service RemoteRegistry).StartType
if ($was -eq 'Disabled') { Set-Service RemoteRegistry -StartupType Manual }
Start-Service RemoteRegistry
if ($was -eq 'Disabled') { Set-Service RemoteRegistry -StartupType Disabled }
Get-Service RemoteRegistry | Format-List Name, Status, StartType | Out-String
Get-ItemProperty HKLM:\SYSTEM\CurrentControlSet\Services\RemoteRegistry\Parameters, HKLM:\SYSTEM\CurrentControlSet\Services\RemoteRegistry | Out-String
foreach ($target in $env:COMPUTERNAME, 'beradmin-target', $name, $address, 'no-such-machine') {
  Write-Output "======== $target"
  $env:__COMPAT_LAYER = 'RunAsInvoker'
  $clock = [Diagnostics.Stopwatch]::StartNew()
  $p = Start-Process "$env:SystemRoot\regedit.exe" -ArgumentList '/m' -PassThru
  $main = [IntPtr]::Zero
  while ($clock.Elapsed.TotalSeconds -lt 15 -and $main -eq [IntPtr]::Zero) { Start-Sleep -Milliseconds 200; $main = [W]::Tops($p.Id) | Where-Object { [W]::Class($_) -eq 'RegEdit_RegEdit' } | Select-Object -First 1; if (!$main) { $main = [IntPtr]::Zero } }
  "main $main after $($clock.ElapsedMilliseconds) ms, exited $($p.HasExited)"
  if ($main -eq [IntPtr]::Zero) { Dump $p.Id 'no main'; continue }
  if ($target -eq $env:COMPUTERNAME) {
    $menu = [W]::GetMenu($main)
    for ($m = 0; $m -lt [W]::GetMenuItemCount($menu); $m++) { $sub = [W]::GetSubMenu($menu, $m)
      for ($i = 0; $i -lt [W]::GetMenuItemCount($sub); $i++) { $s = New-Object Text.StringBuilder 200; [void][W]::GetMenuString($sub, $i, $s, 200, 0x400); "menu $m/$i id=$([W]::GetMenuItemID($sub, $i)) '$s'" } }
  }
  $file = [W]::GetSubMenu([W]::GetMenu($main), 0)
  $id = 0
  for ($i = 0; $i -lt [W]::GetMenuItemCount($file); $i++) { $s = New-Object Text.StringBuilder 200; [void][W]::GetMenuString($file, $i, $s, 200, 0x400); if ("$s" -like '*Connect*' -and "$s" -notlike '*Dis*') { $id = [W]::GetMenuItemID($file, $i) } }
  "command $id"
  [void][W]::PostMessage($main, 0x111, [IntPtr][long]$id, [IntPtr]::Zero)
  $clock.Restart()
  $dialog = $null
  while ($clock.Elapsed.TotalSeconds -lt 15 -and !$dialog) { Start-Sleep -Milliseconds 200; $dialog = [W]::Tops($p.Id) | Where-Object { [W]::Class($_) -eq '#32770' } | Select-Object -First 1 }
  "dialog after $($clock.ElapsedMilliseconds) ms"
  if ($target -eq $env:COMPUTERNAME) { Dump $p.Id 'picker' }
  if (!$dialog) { Dump $p.Id 'no dialog'; Stop-Process $p -Force; continue }
  $edit = [W]::Kids($dialog) | Where-Object { [W]::Class($_) -like 'RICHEDIT*' } | Select-Object -First 1
  $r = [IntPtr]::Zero
  if ($edit) { [void][W]::SendText($edit, 0x0C, [IntPtr]::Zero, $target, 2, 2000, [ref]$r); "text now '$([W]::Text($edit))'" }
  $clock.Restart()
  [void][W]::PostMessage($dialog, 0x111, [IntPtr]1, [IntPtr]::Zero)
  $open = $true
  while ($clock.Elapsed.TotalSeconds -lt 20 -and $open) { Start-Sleep -Milliseconds 300; $open = @([W]::Tops($p.Id)).Count -gt 1 }
  "picker closed: $(!$open) after $($clock.ElapsedMilliseconds) ms"
  if ($open) { Dump $p.Id 'after OK' }
  Start-Sleep 1
  Tree $main
  Stop-Process $p -Force
}
