# Installs the setup for all users and for one user, starts what was installed, removes it, and starts the portable
# copy. Disposable CI machines only.
param([Parameter(Mandatory)][string]$Release)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Refusing to run outside a disposable CI machine.' }
$Release = (Resolve-Path $Release).Path
$setup = Join-Path $Release 'BerAdmin-Setup.exe'
$smoke = Join-Path $PSScriptRoot 'Test-DesktopSmoke.ps1'
Add-Type -TypeDefinition @'
using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Text;
public static class LockHolders {
    [StructLayout(LayoutKind.Sequential)] struct Unique { public int Id; public long Started; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Info {
        public Unique Process; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string App;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Service; public int Type; public uint Status; public uint Session; public bool Restartable; }
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] static extern int RmStartSession(out uint handle, int flags, StringBuilder key);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] static extern int RmRegisterResources(uint handle, uint files, string[] names, uint apps, IntPtr a, uint services, IntPtr s);
    [DllImport("rstrtmgr.dll")] static extern int RmGetList(uint handle, out uint needed, ref uint count, [In, Out] Info[] list, ref uint reasons);
    [DllImport("rstrtmgr.dll")] static extern int RmEndSession(uint handle);
    public static string[] Of(string file) {
        uint handle, needed, count = 16, reasons = 0; var found = new List<string>(); var list = new Info[16];
        if (RmStartSession(out handle, 0, new StringBuilder(64)) != 0) return new[] { "unknown" };
        try {
            if (RmRegisterResources(handle, 1, new[] { file }, 0, IntPtr.Zero, 0, IntPtr.Zero) == 0 && RmGetList(handle, out needed, ref count, list, ref reasons) == 0)
                for (var i = 0; i < count; i++) found.Add(list[i].App + " (" + list[i].Service + ")");
        } finally { RmEndSession(handle); }
        return found.ToArray();
    }
}
'@
function Assert-Package($ok, $label) { if (!$ok) { throw "FAIL $label" }; Write-Output "PASS $label" }

foreach ($line in Get-Content (Join-Path $Release 'SHA256SUMS.txt')) {
    $hash, $name = $line -split '  ', 2
    Assert-Package ((Get-FileHash (Join-Path $Release $name) -Algorithm SHA256).Hash -eq $hash) "checksum $name"
}

foreach ($scope in @(
    @{ Switch='/ALLUSERS'; Folder="$env:ProgramFiles\BerAdmin"; Menu="$env:ProgramData\Microsoft\Windows\Start Menu\Programs"; Desktop="$env:PUBLIC\Desktop" },
    @{ Switch='/CURRENTUSER'; Folder="$env:LOCALAPPDATA\Programs\BerAdmin"; Menu="$env:APPDATA\Microsoft\Windows\Start Menu\Programs"; Desktop=[Environment]::GetFolderPath('Desktop') })) {
    $run = Start-Process $setup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/LANG=tr', '/TASKS=desktopicon', $scope.Switch -Wait -PassThru
    Assert-Package ($run.ExitCode -eq 0) "setup $($scope.Switch)"
    $exe = Join-Path $scope.Folder 'BerAdmin.Desktop.exe'
    Assert-Package (Test-Path $exe) "installed in $($scope.Folder)"
    foreach ($link in (Join-Path $scope.Menu 'BerAdmin.lnk'), (Join-Path $scope.Desktop 'BerAdmin.lnk')) {
        Assert-Package ((Test-Path $link) -and ((New-Object -ComObject WScript.Shell).CreateShortcut($link).TargetPath -eq $exe)) "shortcut $link"
    }
    Assert-Package ((Get-ChildItem (Join-Path $scope.Folder 'licenses') -Recurse -File).Count -ge 4 -and (Test-Path (Join-Path $scope.Folder 'licenses/AvalonEdit/LICENSE.txt')) -and (Test-Path (Join-Path $scope.Folder 'LICENSE.txt'))) 'licences installed'
    & $smoke -Exe $exe
    # Windows may still scan or, on ARM, translate the libraries of an app that has just ended.
    for ($i = 0; $i -lt 60; $i++) {
        $busy = @(Get-ChildItem $scope.Folder -Filter *.dll | Where-Object {
            try { [IO.File]::Open($_.FullName, 'Open', 'ReadWrite', 'None').Dispose(); $false } catch { $true } })
        if (!$busy) { break }
        if ($i -in 0, 5, 30) { "still open after $i s: $($busy.Count) libraries, $($busy[0].Name) by $([LockHolders]::Of($busy[0].FullName) -join ', ')" }
        Start-Sleep 1
    }
    $remove = Start-Process (Join-Path $scope.Folder 'unins000.exe') -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait -PassThru
    Assert-Package ($remove.ExitCode -eq 0) "uninstall $($scope.Switch)"
    $traces = $scope.Folder, (Join-Path $scope.Menu 'BerAdmin.lnk'), (Join-Path $scope.Desktop 'BerAdmin.lnk')
    for ($i = 0; $i -lt 40 -and (Test-Path $traces) -contains $true; $i++) { Start-Sleep -Milliseconds 500 }
    $left = @($traces | Where-Object { Test-Path $_ })
    if ($left) {
        Get-ChildItem $left -Recurse -Force | Select-Object -First 20 -ExpandProperty FullName
        foreach ($file in Get-ChildItem $left -Recurse -File -Force | Select-Object -First 3 -ExpandProperty FullName) { "held by $([LockHolders]::Of($file) -join ', '): $file" }
    }
    Assert-Package (!$left) "nothing left behind: $($left -join ', ')"
}

$portable = Join-Path $env:RUNNER_TEMP 'portable'
Expand-Archive (Join-Path $Release 'BerAdmin-portable-x64.zip') $portable
& $smoke -Exe (Join-Path $portable 'BerAdmin/BerAdmin.Desktop.exe')
Write-Output 'PASS portable copy starts'
