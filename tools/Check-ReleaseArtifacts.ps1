# Read-only preflight: presence, SHA-256 and Authenticode status. Never launches or loads the files.
# Exit: 0 all signatures Valid, 1 check could not run, 2 file missing, 3 unsigned or invalid.
param([Parameter(Mandatory)][string]$ReleasePath)
$ErrorActionPreference = 'Stop'
# Attributes of the entry itself (a link is not followed); $null if it does not exist.
function Get-LocalAttributes($path) {
    try { $attributes = [IO.File]::GetAttributes($path) }
    catch [IO.FileNotFoundException], [IO.DirectoryNotFoundException] { return $null }
    if ($attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Reparse point is not accepted: $path" }
    return $attributes
}
try {
    # Text checks come first: nothing touches the path until it names a fixed local drive.
    if ($ReleasePath -match '^[\\/]{2}') { throw 'UNC and device paths are not accepted. Give a local folder.' }
    if ($ReleasePath -notmatch '^[A-Za-z]:[\\/]') { throw 'Give an absolute drive path such as C:\folder.' }
    $parts = @($ReleasePath.Substring(3) -split '[\\/]' | Where-Object { $_ -ne '' })
    if ($parts -match '^[. ]+$|:') { throw 'The drive path must not contain ".", ".." or ":" segments.' }
    $folder = $ReleasePath.Substring(0, 1).ToUpperInvariant() + ':\'
    if ([IO.DriveInfo]::new($folder).DriveType -ne [IO.DriveType]::Fixed) { throw "Not a fixed local drive: $folder" }
    # Top-down, so no path is read through an ancestor that has not been checked.
    foreach ($part in $parts) {
        $folder = [IO.Path]::Combine($folder, $part)
        $attributes = Get-LocalAttributes $folder
        if ($null -eq $attributes -or !($attributes -band [IO.FileAttributes]::Directory)) { throw "Folder not found: $ReleasePath" }
    }
    # All three are checked before any of them is opened.
    $files = foreach ($name in @('BerAdmin.Desktop.exe', 'BerAdmin.Desktop.dll', 'BerAdmin.Core.dll')) {
        $file = [IO.Path]::Combine($folder, $name)
        $attributes = Get-LocalAttributes $file
        $present = $null -ne $attributes -and !($attributes -band [IO.FileAttributes]::Directory)
        [pscustomobject]@{ Name = $name; Path = $file; Present = $present }
    }
    Write-Output "Release folder: $folder"
    $missing = 0; $rejected = 0
    foreach ($entry in $files) {
        $name = $entry.Name; $file = $entry.Path
        if (!$entry.Present) {
            $missing++
            Write-Output "$name | MISSING | SHA256=- | Authenticode=-"
            continue
        }
        $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
        $status = [string](Get-AuthenticodeSignature -LiteralPath $file).Status
        $state = switch ($status) {
            'Valid' { 'SIGNATURE_VALID' }
            'NotSigned' { 'UNSIGNED' }
            default { 'INVALID_SIGNATURE' }
        }
        if ($status -ne 'Valid') { $rejected++ }
        Write-Output "$name | $state | SHA256=$hash | Authenticode=$status"
    }
    Write-Output "Summary: missing=$missing unsigned_or_invalid=$rejected"
    Write-Output 'NOTE: A Valid signature is not WDAC (App Control) authorization and is not an acceptance test.'
} catch {
    Write-Output "ERROR: $($_.Exception.Message)"
    exit 1
}
if ($missing) { exit 2 }
if ($rejected) { exit 3 }
exit 0
