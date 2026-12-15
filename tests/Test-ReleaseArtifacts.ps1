# Synthetic local files only. Nothing here is launched or loaded.
$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot '../tools/Check-ReleaseArtifacts.ps1'
$root = Join-Path $PSScriptRoot ('.preflight-fixture-' + [guid]::NewGuid().ToString('N'))
$shell = (Get-Process -Id $PID).Path
$names = @('BerAdmin.Desktop.exe', 'BerAdmin.Desktop.dll', 'BerAdmin.Core.dll')
function Assert-That($ok, $label) {
    if (!$ok) { throw "FAIL $label`n$($script:output -join "`n")" }
    Write-Output "PASS $label"
}
function Invoke-Check($path) {
    $script:output = @(& $shell -NoProfile -NonInteractive -File $script -ReleasePath $path)
    $script:code = $LASTEXITCODE
    Write-Output "--- exit $script:code"
    $script:output | ForEach-Object { Write-Output "    $_" }
}
function Get-Line($name) { @($script:output | Where-Object { $_.StartsWith("$name |") }) -join '' }

if (!(Test-Path -LiteralPath $script)) { throw 'FAIL preflight script is missing' }
New-Item -ItemType Directory -Path $root | Out-Null
$oldTemp = $env:TEMP, $env:TMP
try {
    # Keep compiler scratch files inside the fixture folder.
    $env:TEMP = $root; $env:TMP = $root

    Invoke-Check $root
    Assert-That ($code -eq 2) 'Empty folder exits 2'
    foreach ($name in $names) { Assert-That ((Get-Line $name) -match '\| MISSING \|') "Missing reported: $name" }

    # A real unsigned PE image, compiled to disk and never loaded.
    $unsigned = Join-Path $root 'BerAdmin.Core.dll'
    Add-Type -TypeDefinition 'public class PreflightFixture {}' -OutputAssembly $unsigned -OutputType Library
    Invoke-Check $root
    $hash = (Get-FileHash -LiteralPath $unsigned -Algorithm SHA256).Hash
    Assert-That ($code -eq 2) 'Missing takes precedence over unsigned'
    Assert-That ((Get-Line 'BerAdmin.Core.dll') -match "\| UNSIGNED \| SHA256=$hash \| Authenticode=NotSigned$") 'Unsigned reported with hash'

    Copy-Item -LiteralPath $unsigned -Destination (Join-Path $root 'BerAdmin.Desktop.dll')
    Copy-Item -LiteralPath $unsigned -Destination (Join-Path $root 'BerAdmin.Desktop.exe')
    Invoke-Check $root
    Assert-That ($code -eq 3) 'All present but unsigned exits 3'
    Assert-That (@($output | Where-Object { $_ -match '\| UNSIGNED \|' }).Count -eq 3) 'Three unsigned files'

    # Not a PE image: signature status is neither Valid nor NotSigned.
    Set-Content -LiteralPath (Join-Path $root 'BerAdmin.Desktop.exe') -Value 'not an executable' -Encoding Ascii
    Invoke-Check $root
    Assert-That ($code -eq 3) 'Unverifiable file exits 3'
    Assert-That ((Get-Line 'BerAdmin.Desktop.exe') -match '\| INVALID_SIGNATURE \|') 'Invalid reported separately from unsigned'
    Assert-That (($output -join "`n") -match 'WDAC') 'WDAC and acceptance disclaimer printed'

    Invoke-Check (Join-Path $root 'no-such-folder')
    Assert-That ($code -eq 1) 'Unknown folder exits 1'
    Invoke-Check '\\server.invalid\share'
    Assert-That ($code -eq 1 -and ($output -join '') -match 'UNC') 'UNC path rejected without access'

    Invoke-Check 'HKLM:\SOFTWARE'
    Assert-That ($code -eq 1 -and ($output -join '') -match 'drive path') 'Non-filesystem provider path rejected'

    # Local junction inside the fixture. The child does not exist, so only the link itself can be the reason.
    New-Item -ItemType Directory -Path (Join-Path $root 'target') | Out-Null
    New-Item -ItemType Junction -Path (Join-Path $root 'link') -Target (Join-Path $root 'target') | Out-Null
    Invoke-Check (Join-Path $root 'link\child')
    Assert-That ($code -eq 1 -and ($output -join '') -match 'Reparse point') 'Junction ancestor rejected'
} finally {
    $env:TEMP, $env:TMP = $oldTemp
    # Remove only what this test created. No recursion: an unexpected leftover makes the delete fail.
    foreach ($name in $names) { [IO.File]::Delete((Join-Path $root $name)) }
    foreach ($dir in @((Join-Path $root 'link'), (Join-Path $root 'target'), $root)) {
        if (Test-Path -LiteralPath $dir) { [IO.Directory]::Delete($dir) }
    }
}
