# Portable QA integrity only. Does not trust, sign, install or execute artifacts.
param(
    [Parameter(Mandatory)][string]$PackageDirectory,
    [Parameter(Mandatory)][ValidatePattern('\A[0-9a-fA-F]{64}\z')][string]$ExpectedZipSha256
)
$ErrorActionPreference = 'Stop'
$names = @('BerAdmin.Core.dll','BerAdmin.Desktop.deps.json','BerAdmin.Desktop.dll',
    'BerAdmin.Desktop.exe','BerAdmin.Desktop.runtimeconfig.json','ReadInventory.ps1')
$zipName = 'BerAdmin-QA-portable-win-x64-unsigned.zip'
function Assert-LocalEntry([string]$path, [bool]$directory) {
    $attributes = [IO.File]::GetAttributes($path)
    if (($attributes -band [IO.FileAttributes]::ReparsePoint) -or
        ([bool]($attributes -band [IO.FileAttributes]::Directory) -ne $directory)) {
        throw "Unexpected file type: $path"
    }
}
function Read-Sums([string]$path, [string[]]$expected) {
    Assert-LocalEntry $path $false
    if ([IO.FileInfo]::new($path).Length -gt 8192) { throw 'Manifest exceeds 8 KiB.' }
    $map = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach ($line in [IO.File]::ReadAllLines($path)) {
        if ($line -cnotmatch '\A([0-9a-fA-F]{64})  ([A-Za-z0-9.-]+)\z') { throw 'Malformed manifest.' }
        $name = $Matches[2]; $hash = $Matches[1]
        if ($name -cnotin $expected -or $map.ContainsKey($name)) { throw "Unknown or duplicate manifest name: $name" }
        $map.Add($name, $hash)
    }
    if ($map.Count -ne $expected.Count) { throw 'Manifest is incomplete.' }
    return ,$map
}
try {
    if ($PackageDirectory -cnotmatch '\A[A-Za-z]:\\[^\r\n]+\z') { throw 'Use an absolute local drive path.' }
    $root = $PackageDirectory.Substring(0, 3)
    if ([IO.DriveInfo]::new($root).DriveType -ne [IO.DriveType]::Fixed) { throw 'Use a fixed drive.' }
    $folder = $root
    foreach ($part in $PackageDirectory.Substring(3).Split('\')) {
        if ($part -notmatch '\A[A-Za-z0-9_. -]+\z' -or $part -match '[. ]\z' -or
            $part -match '\A(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|\z)') {
            throw 'Unsupported path component.'
        }
        $folder = [IO.Path]::Combine($folder, $part)
        Assert-LocalEntry $folder $true
    }
    $archiveSums = Read-Sums ([IO.Path]::Combine($folder,'SHA256SUMS.txt')) @($zipName)
    $fileSums = Read-Sums ([IO.Path]::Combine($folder,'FILE-SHA256SUMS.txt')) $names
    if ($archiveSums[$zipName] -ne $ExpectedZipSha256) { throw 'ZIP manifest differs from expected digest.' }
    $zipPath = [IO.Path]::Combine($folder,$zipName)
    Assert-LocalEntry $zipPath $false
    Add-Type -AssemblyName System.IO.Compression
    $stream = [IO.File]::Open($zipPath,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
    $sha = [Security.Cryptography.SHA256]::Create()
    $payloads = [Collections.Generic.Dictionary[string,byte[]]]::new([StringComparer]::Ordinal)
    try {
        if ($stream.Length -gt 64MB) { throw 'ZIP exceeds 64 MiB.' }
        $hash = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','')
        if ($hash -ne $ExpectedZipSha256) { throw 'ZIP digest mismatch.' }
        $stream.Position = 0
        $zip = [IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Read,$true)
        try {
            if ($zip.Entries.Count -ne $names.Count) { throw 'Unexpected ZIP entry count.' }
            foreach ($entry in $zip.Entries) {
                $name = $entry.FullName
                if ($name -cnotin $names -or $payloads.ContainsKey($name)) { throw "Unknown or duplicate ZIP entry: $name" }
                if ($entry.Length -le 0 -or $entry.Length -gt 8MB) { throw "Unexpected size: $name" }
                $bytes = [byte[]]::new([int]$entry.Length)
                $from = $entry.Open()
                try {
                    $offset = 0
                    while ($offset -lt $bytes.Length) {
                        $count = $from.Read($bytes,$offset,$bytes.Length-$offset)
                        if ($count -eq 0) { throw "Truncated ZIP entry: $name" }
                        $offset += $count
                    }
                    if ($from.ReadByte() -ne -1) { throw "ZIP entry larger than declared: $name" }
                } finally { $from.Dispose() }
                $hash = [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-','')
                if ($hash -ne $fileSums[$name]) { throw "Entry digest mismatch: $name" }
                $payloads.Add($name,$bytes)
            }
        } finally { $zip.Dispose() }
    } finally { $sha.Dispose(); $stream.Dispose() }
    # No archive-directed paths, and no overwrites. Retain staging for independent inspection.
    $stage = [IO.Path]::Combine($folder,'stage-' + [Guid]::NewGuid().ToString('N'))
    Assert-LocalEntry $folder $true
    New-Item -ItemType Directory -Path $stage -ErrorAction Stop | Out-Null
    Assert-LocalEntry $stage $true
    foreach ($name in $names) {
        $file = [IO.Path]::Combine($stage,$name)
        $to = [IO.File]::Open($file,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
        try { $to.Write($payloads[$name],0,$payloads[$name].Length) } finally { $to.Dispose() }
        if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $fileSums[$name]) {
            throw "Staged digest mismatch: $name"
        }
    }
    if (@(Get-ChildItem -LiteralPath $stage -Force).Count -ne $names.Count) { throw 'Unexpected staged file count.' }
    Write-Output "PASS: $($names.Count)/$($names.Count) staged hashes match; ZIP SHA256=$ExpectedZipSha256"
    Write-Output "Staging: $stage"
    Write-Output 'No files executed. This is not signature or runtime acceptance.'
} catch {
    Write-Output "FAIL: $($_.Exception.Message)"
    exit 1
}
exit 0