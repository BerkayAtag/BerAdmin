if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Refusing to run outside a disposable CI machine.' }
Add-Type -ReferencedAssemblies Accessibility -TypeDefinition @'
using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Text; using Accessibility;
public static class Look {
    delegate bool Visit(IntPtr w, IntPtr d);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visit v, IntPtr d);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr p, Visit v, IntPtr d);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w, out uint id);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr w, StringBuilder t, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr w, uint m, IntPtr a, StringBuilder t, uint f, uint ms, out IntPtr r);
    [DllImport("oleacc.dll")] static extern int AccessibleObjectFromWindow(IntPtr w, uint id, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IAccessible o);
    static string Class(IntPtr w) { var t = new StringBuilder(100); GetClassName(w, t, 100); return t.ToString(); }
    static string Text(IntPtr w) { var t = new StringBuilder(300); IntPtr r; SendMessageTimeout(w, 13, (IntPtr)300, t, 2, 500, out r); return t.ToString(); }
    public static string[] At(uint process) {
        var found = new List<string>();
        EnumWindows((w, d) => { uint id; GetWindowThreadProcessId(w, out id); if (id == process) {
            found.Add("window '" + Text(w) + "' [" + Class(w) + "] visible=" + IsWindowVisible(w));
            EnumChildWindows(w, (c, e) => { var k = Class(c); if (k == "SysTreeView32") found.Add("  tree: " + Tree(c)); else if (IsWindowVisible(c) && Text(c).Length > 0) found.Add("  [" + k + "] " + Text(c)); return true; }, IntPtr.Zero); }
            return true; }, IntPtr.Zero);
        return found.ToArray();
    }
    static string Tree(IntPtr w) {
        try { var iid = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71"); IAccessible o; if (AccessibleObjectFromWindow(w, 0xFFFFFFFC, ref iid, out o) != 0) return "none";
            var names = new List<string>(); for (var i = 1; i <= Math.Min(o.accChildCount, 12); i++) names.Add(o.get_accName(i)); return o.accChildCount + " items: " + string.Join(" / ", names.ToArray()); }
        catch (Exception e) { return e.Message; }
    }
}
'@
$s = "$env:SystemRoot\System32"
$known = 'beradmin-target.lab.test'; $unknown = 'no-such-machine.lab.test'
function Try-It($seconds, $file, $arguments) {
    "=== $file $arguments"
    $running = @(Get-Process | ForEach-Object Id)
    if ($arguments) { Start-Process $file -ArgumentList $arguments } else { Start-Process $file }
    Start-Sleep $seconds
    foreach ($p in Get-Process | Where-Object { $_.Id -notin $running -and $_.Name -match '^(mmc|SystemProp|rundll32|control)' }) {
        "$($p.Name)"; [Look]::At($p.Id) | Select-Object -First 25
        $p.Kill()
    }
}
foreach ($console in 'eventvwr.msc','services.msc','compmgmt.msc') {
    foreach ($a in "/computer=$known","/computer=$unknown","/computer:$known","/computer:$unknown") { Try-It 6 "$s\mmc.exe" "$s\$console $a" }
}
Try-It 5 "$s\SystemPropertiesComputerName.exe"
Try-It 60 "$s\SystemPropertiesComputerName.exe"
Try-It 5 "$s\SystemPropertiesAdvanced.exe"
exit 0
