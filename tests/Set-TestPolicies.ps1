# Gives a disposable CI machine a few policies in its local Group Policy, for the computer and for the people who use it,
# so that the policy lists have something to show. Never run this on a computer you use.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Refusing to run outside a disposable CI machine.' }

# Registry.pol: "PReg", version 1, then [key;value;type;size;data] for each value, in UTF-16.
function Set-Policy([string]$File, [object[]]$Entries) {
    $text = [Text.Encoding]::Unicode
    $bytes = New-Object Collections.Generic.List[byte]
    $bytes.AddRange([Text.Encoding]::ASCII.GetBytes('PReg'))
    $bytes.AddRange([BitConverter]::GetBytes(1))
    foreach ($entry in $Entries) {
        [byte[]]$data = if ($entry[2] -eq 4) { [BitConverter]::GetBytes([int]$entry[3]) } else { $text.GetBytes($entry[3] + "`0") }
        $bytes.AddRange($text.GetBytes('[' + $entry[0] + "`0;" + $entry[1] + "`0;"))
        $bytes.AddRange([BitConverter]::GetBytes([int]$entry[2]))
        $bytes.AddRange($text.GetBytes(';'))
        $bytes.AddRange([BitConverter]::GetBytes([int]$data.Length))
        $bytes.AddRange($text.GetBytes(';'))
        $bytes.AddRange($data)
        $bytes.AddRange($text.GetBytes(']'))
    }
    New-Item -ItemType Directory (Split-Path $File) -Force | Out-Null
    [IO.File]::WriteAllBytes($File, $bytes.ToArray())
}
$place = "$env:SystemRoot\System32\GroupPolicy"
Set-Policy "$place\Machine\Registry.pol" @(
    @('Software\Policies\Microsoft\Windows\WindowsUpdate\AU', 'NoAutoUpdate', 4, 1),
    @('Software\Policies\Microsoft\Windows\Personalization', 'NoLockScreen', 4, 1),
    @('Software\Policies\BerAdmin', 'Example', 1, 'text'))
Set-Policy "$place\User\Registry.pol" @(
    @('Software\Policies\Microsoft\Windows\Explorer', 'DisableNotificationCenter', 4, 1),
    @('Software\Policies\Microsoft\Windows\Control Panel\Desktop', 'ScreenSaveActive', 1, '1'))
Set-Content "$place\gpt.ini" "[General]`r`ngPCMachineExtensionNames=[{35378EAC-683F-11D2-A89A-00C04FBBCFA2}{D02B1F72-3407-48AE-BA88-E8213C6761F1}]`r`ngPCUserExtensionNames=[{35378EAC-683F-11D2-A89A-00C04FBBCFA2}{D02B1F73-3407-48AE-BA88-E8213C6761F1}]`r`nVersion=65537"
gpupdate.exe /force
if ($LASTEXITCODE) { throw 'The test policies were not applied.' }
