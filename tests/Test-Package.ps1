# Installs the setup for all users and for one user, starts what was installed, removes it, and starts the portable
# copy. Disposable CI machines only.
param([Parameter(Mandatory)][string]$Release)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Refusing to run outside a disposable CI machine.' }
$Release = (Resolve-Path $Release).Path
$setup = Join-Path $Release 'BerAdmin-Setup.exe'
$smoke = Join-Path $PSScriptRoot 'Test-DesktopSmoke.ps1'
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
    Assert-Package ((Get-ChildItem (Join-Path $scope.Folder 'licenses') -Recurse -File).Count -ge 3) 'licences installed'
    & $smoke -Exe $exe
    $remove = Start-Process (Join-Path $scope.Folder 'unins000.exe') -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait -PassThru
    Assert-Package ($remove.ExitCode -eq 0) "uninstall $($scope.Switch)"
    $traces = $scope.Folder, (Join-Path $scope.Menu 'BerAdmin.lnk'), (Join-Path $scope.Desktop 'BerAdmin.lnk')
    for ($i = 0; $i -lt 40 -and (Test-Path $traces) -contains $true; $i++) { Start-Sleep -Milliseconds 500 }
    $left = @($traces | Where-Object { Test-Path $_ })
    if ($left) {
        Get-ChildItem $left -Recurse -Force | Select-Object -First 20 -ExpandProperty FullName
        Get-Process | Where-Object { $_.Path -like "$($scope.Folder)*" -or $_.Name -match '^(_iu|unins)' } | ForEach-Object { "running: $($_.Name) $($_.Path)" }
    }
    Assert-Package (!$left) "nothing left behind: $($left -join ', ')"
}

$portable = Join-Path $env:RUNNER_TEMP 'portable'
Expand-Archive (Join-Path $Release 'BerAdmin-portable-x64.zip') $portable
& $smoke -Exe (Join-Path $portable 'BerAdmin/BerAdmin.Desktop.exe')
Write-Output 'PASS portable copy starts'
