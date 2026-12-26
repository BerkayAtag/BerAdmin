# Parse the shipped script without executing the provider or resolving a name.
$ErrorActionPreference = 'Stop'
$file = Join-Path $PSScriptRoot '../src/BerAdmin.Desktop/ReadInventory.ps1'
$errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile((Resolve-Path $file), [ref]$null, [ref]$errors)
if ($errors.Count) { throw 'Provider syntax error' }
$commands = $ast.FindAll({param($node) $node -is [System.Management.Automation.Language.CommandAst]}, $true)
function Assert-Commands($name, [string[]]$expected) {
    $calls = @($commands | Where-Object { $_.GetCommandName() -eq $name } | ForEach-Object {
        @($_.CommandElements | ForEach-Object { $_.Extent.Text }) -join ' ' })
    if (($calls -join "`n") -cne ($expected -join "`n")) { throw "Unexpected calls of $name" }
    Write-Output "PASS $name"
}
# HTTPS, then the default listener; Kerberos on both, and encryption is never switched off.
Assert-Commands 'New-CimSessionOption' @('New-CimSessionOption -Protocol Wsman -UseSsl', 'New-CimSessionOption -Protocol Wsman')
Assert-Commands 'New-CimSession' @(5986, 5985 | ForEach-Object {
    'New-CimSession -ComputerName $Name -Port {0} -SessionOption $options -Authentication Kerberos -OperationTimeoutSec 10' -f $_ })
$allowedMethods = @('EnumKey', 'GetStringValue', 'GetLockStatus')
$calls = @($commands | Where-Object { $_.GetCommandName() -eq 'Invoke-CimMethod' })
$found = foreach ($call in $calls) {
    $elements = @($call.CommandElements | ForEach-Object { $_.Extent.Text })
    $index = $elements.IndexOf('-MethodName')
    if ($index -lt 0 -or $elements[$index + 1] -notin $allowedMethods) { throw 'Unexpected CIM method' }
    $elements[$index + 1]
}
if (@($found | Sort-Object -Unique).Count -ne $allowedMethods.Count) { throw 'Missing allowed CIM method' }
Write-Output 'PASS explicit read-only CIM method set'
