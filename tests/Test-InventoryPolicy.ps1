# Parse the shipped script without executing the provider or resolving a name.
$ErrorActionPreference = 'Stop'
$file = Join-Path $PSScriptRoot '../src/BerAdmin.Desktop/ReadInventory.ps1'
$errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile((Resolve-Path $file), [ref]$null, [ref]$errors)
if ($errors.Count) { throw 'Provider syntax error' }
$commands = $ast.FindAll({param($node) $node -is [System.Management.Automation.Language.CommandAst]}, $true)
function Assert-Command($name, $expected) {
    $calls = @($commands | Where-Object { $_.GetCommandName() -eq $name })
    if ($calls.Count -ne 1) { throw "Unexpected call count for $name" }
    $arguments = @($calls[0].CommandElements | ForEach-Object { $_.Extent.Text })
    if (($arguments -join ' ') -cne $expected) { throw "Unexpected arguments for $name" }
    Write-Output "PASS $name"
}
Assert-Command 'New-CimSessionOption' 'New-CimSessionOption -Protocol Wsman -UseSsl'
Assert-Command 'New-CimSession' 'New-CimSession -ComputerName $Name -Port 5986 -SessionOption $options -Authentication Kerberos -OperationTimeoutSec 10'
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
