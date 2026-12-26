# No provider execution or network.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$desktop = Join-Path $root 'src/BerAdmin.Desktop'
$view = [xml]::new()
$view.Load((Join-Path $desktop 'Views/TargetView.xaml'))
$code = [IO.File]::ReadAllText((Join-Path $desktop 'Views/TargetView.xaml.cs'))
$script = Join-Path $desktop 'ReadInventory.ps1'
$parseErrors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($script,[ref]$null,[ref]$parseErrors)
if ($parseErrors.Count) { throw 'Provider parse failed' }
$commands = @($ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] }, $true) |
    ForEach-Object { $_.Extent.Text })
$cases = @(
    @{ Key='Updates'; Index=10; Query='Get-CimInstance @query -ClassName Win32_QuickFixEngineering -Property HotFixID,InstalledOn' },
    @{ Key='ScheduledTasks'; Index=11; Query='Get-ScheduledTask -CimSession $session' },
    @{ Key='ComputerPolicy'; Index=12; Query='Get-CimInstance -CimSession $session -Namespace ''root/RSOP/Computer'' -ClassName RSOP_GPO -Property name,guidName,version -Filter ''enabled = TRUE AND accessDenied = FALSE AND filterAllowed = TRUE'' -OperationTimeoutSec 10' }
)
$tabs = @($view.SelectNodes("//*[local-name()='TabControl']/*[local-name()='TabItem']"))
foreach ($case in $cases) {
    $k = $case.Key
    if ($tabs.Count -le $case.Index -or $tabs[$case.Index].GetAttribute('Header') -cne "{DynamicResource $k}") {
        throw "Missing tab $k at $($case.Index)"
    }
    if (!$code.Contains("$($case.Index) => ListKind.$k") -or !$code.Contains(('ListKind.{0} => "{0}Help"' -f $k))) { throw "Missing route/help $k" }
    if ($case.Query -cnotin $commands) { throw "Missing fixed read query for $k" }
    if (![IO.File]::ReadAllText($script).Contains("'$k'")) { throw "Missing section allowlist entry $k" }
    "PASS $k tab, route, help and fixed query"
}