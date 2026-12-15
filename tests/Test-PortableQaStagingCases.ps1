param(
    [Parameter(Mandatory)][string]$PackageDirectory,
    [Parameter(Mandatory)][ValidatePattern('\A[0-9a-fA-F]{64}\z')][string]$ExpectedZipSha256
)
$ErrorActionPreference = 'Stop'
$check = Join-Path $PSScriptRoot '..\tools\Test-PortableQaStaging.ps1'
$exe = (Get-Process -Id $PID).Path
$zipName = 'BerAdmin-QA-portable-win-x64-unsigned.zip'
$fixture = Join-Path $PackageDirectory ('test-fixture-' + [Guid]::NewGuid().ToString('N'))
function Invoke-Check($dir,$hash,$code,$pattern) {
    $output = & $exe -NoProfile -File $check -PackageDirectory $dir -ExpectedZipSha256 $hash
    if ($LASTEXITCODE -ne $code -or ($output -join "\n") -notmatch $pattern) { throw "Unexpected QA result: $output" }
    if ($code -ne 0 -and @(Get-ChildItem -LiteralPath $dir -Directory -Filter 'stage-*').Count) {
        throw 'Invalid archive created staging.'
    }
    Write-Output "PASS: $pattern"
}
# Confirm the original first. Only files from this known QA package are copied.
Invoke-Check $PackageDirectory $ExpectedZipSha256 0 '6/6 staged hashes match'
New-Item -ItemType Directory -Path $fixture | Out-Null
foreach ($name in @($zipName,'FILE-SHA256SUMS.txt','SHA256SUMS.txt')) {
    Copy-Item -LiteralPath (Join-Path $PackageDirectory $name) -Destination $fixture
}
$zipPath = Join-Path $fixture $zipName
$outer = Join-Path $fixture 'SHA256SUMS.txt'
$inner = Join-Path $fixture 'FILE-SHA256SUMS.txt'
$original = [IO.File]::ReadAllText($inner)
Invoke-Check $fixture ('0' * 64) 1 'ZIP manifest differs'
[IO.File]::WriteAllText($inner,($original -replace '(?m)^[A-Fa-f0-9]{64}',('0' * 64)))
Invoke-Check $fixture $ExpectedZipSha256 1 'Entry digest mismatch'
$line = ($original -split '\r?\n')[0]
[IO.File]::WriteAllText($inner,($original.TrimEnd() + [Environment]::NewLine + $line))
Invoke-Check $fixture $ExpectedZipSha256 1 'Unknown or duplicate manifest name'
[IO.File]::WriteAllText($inner,$original)
$f = [IO.File]::Open($zipPath,'Append')
try { $f.WriteByte(42) } finally { $f.Dispose() }
Invoke-Check $fixture $ExpectedZipSha256 1 'ZIP digest mismatch'
Copy-Item -LiteralPath (Join-Path $PackageDirectory $zipName) -Destination $zipPath -Force
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::Open($zipPath,'Update')
try {
    $zip.Entries[0].Delete()
    $bad = $zip.CreateEntry('../unexpected.txt')
    $s = $bad.Open()
    try { $s.WriteByte(42) } finally { $s.Dispose() }
} finally { $zip.Dispose() }
$modifiedHash = (Get-FileHash -LiteralPath $zipPath).Hash
[IO.File]::WriteAllText($outer,"$modifiedHash  $zipName")
Invoke-Check $fixture $modifiedHash 1 'Unknown or duplicate ZIP entry'
Write-Output "PASS: 6 scenarios. Test fixture retained at $fixture."
