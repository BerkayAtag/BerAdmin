# Offline source checks. Rendering, focus, and actual event sequencing need Windows.
$ErrorActionPreference = 'Stop'
$desktop = Join-Path $PSScriptRoot '../src/BerAdmin.Desktop'
function Assert-Ui($ok, $label) {
    if (!$ok) { throw "FAIL $label" }
    Write-Output "PASS $label"
}
function Read-UiXml($path) {
    $xml = [xml]::new()
    $xml.Load((Resolve-Path $path).Path)
    return ,$xml
}
$keys = @{}
foreach ($language in @('TR','EN')) {
    $xml = Read-UiXml (Join-Path $desktop "Strings/$language.xaml")
    $entries = @{}
    foreach ($resource in $xml.DocumentElement.ChildNodes) {
        if ($resource.NodeType -ne 'Element') { continue }
        $key = $resource.GetAttribute('Key', 'http://schemas.microsoft.com/winfx/2006/xaml')
        if (!$key -or $entries.ContainsKey($key) -or [string]::IsNullOrWhiteSpace($resource.InnerText)) {
            throw "Invalid $language resource [$key]"
        }
        $entries[$key] = $resource.InnerText
    }
    $keys[$language] = $entries
}
Assert-Ui ((Compare-Object @($keys.TR.Keys) @($keys.EN.Keys)).Count -eq 0) 'TR and EN resource parity'
$view = Read-UiXml (Join-Path $desktop 'Views/TargetView.xaml')
$code = Get-Content (Join-Path $desktop 'Views/TargetView.xaml.cs') -Raw
foreach ($attribute in $view.SelectNodes('//@*')) {
    if ($attribute.LocalName -in @('Click','SelectionChanged','Checked','Unchecked','TextChanged')) {
        $handler = '\b' + [regex]::Escape($attribute.Value) + '\s*\('
        if ($code -notmatch $handler) { throw "Missing handler $($attribute.Value)" }
    }
}
Assert-Ui $true 'Wired event handlers'
$sections = $view.SelectSingleNode("//*[local-name()='TabControl']")
$tabs = @($sections.SelectNodes("*[local-name()='TabItem']") | ForEach-Object { $_.GetAttribute('Header') })
$expected = @('Overview','Services','Processes','Applications','Sessions','SystemEvents','ApplicationEvents','ConfigMgr','BigFix','BitLocker','Updates','ScheduledTasks','ComputerPolicy') | ForEach-Object { "{DynamicResource $_}" }
Assert-Ui (($tabs -join '|') -ceq ($expected -join '|')) 'All thirteen sections in dispatch order'
$selection = $sections.GetAttribute('SelectionChanged')
$pattern = '(?s)\b' + [regex]::Escape($selection) + '\([^)]*\)\s*\{[^}]*\bInvalidateCheck\(\)'
Assert-Ui ($code -match $pattern) 'Tab selection invalidates pending operation'
Assert-Ui ($code -match '(?s)void InvalidateCheck\(\).*?active = null;.*?Cancel\(\);.*?ClearResults\(\);') 'Invalidation cancels and clears results'
Assert-Ui ($code -match '(?s)await InventoryReader.ReadListAsync\(.*?if \(active != run\) return;\s*page = result;') 'Late list page has an identity guard'
$grid = $view.SelectSingleNode("//*[local-name()='DataGrid']")
Assert-Ui ($grid.IsReadOnly -eq 'True' -and $grid.CanUserAddRows -eq 'False' -and $grid.CanUserDeleteRows -eq 'False') 'Read-only list grid'
$light = Read-UiXml (Join-Path $desktop 'Theme/Light.xaml')
$dark = Read-UiXml (Join-Path $desktop 'Theme/Dark.xaml')
$brushes = { param($xml) @($xml.DocumentElement.ChildNodes | Where-Object NodeType -eq 'Element' | ForEach-Object { $_.GetAttribute('Key', 'http://schemas.microsoft.com/winfx/2006/xaml') } | Sort-Object) -join ',' }
Assert-Ui ((& $brushes $light) -ceq (& $brushes $dark)) 'Light and dark themes define the same brushes'
$app = Read-UiXml (Join-Path $desktop 'App.xaml')
Assert-Ui (@($app.SelectNodes("//*[@Source='Theme/Light.xaml']")).Count -eq 1) 'Light startup theme'

$styles = Read-UiXml (Join-Path $desktop 'Theme/Styles.xaml')
$known = @{}
foreach ($xml in $light, $styles) {
    foreach ($node in $xml.SelectNodes("//*[@*[local-name()='Key']]")) {
        $known[$node.GetAttribute('Key', 'http://schemas.microsoft.com/winfx/2006/xaml')] = $true
    }
}
foreach ($file in Get-ChildItem $desktop -Recurse -Filter *.xaml | Where-Object { $_.FullName -notmatch '[\/](bin|obj|Strings)[\/]' }) {
    $text = Get-Content $file.FullName -Raw
    foreach ($match in [regex]::Matches($text, '\{(?:Dynamic|Static)Resource ([A-Za-z_]+)\}')) {
        $key = $match.Groups[1].Value
        if (!$known.ContainsKey($key) -and !$keys.TR.ContainsKey($key)) { throw "Unresolved resource $key in $($file.Name)" }
    }
}
Assert-Ui $true 'Every view resource resolves'
# A string with the same key as a style or brush replaces it at run time and stops the window from loading.
$clash = @($known.Keys | Where-Object { $keys.TR.ContainsKey($_) })
Assert-Ui ($clash.Count -eq 0) "No string key hides a style or brush $($clash -join ', ')"
foreach ($mode in @('CheckClick','InventoryClick')) {
    $element = $view.SelectSingleNode("//*[@Click='$mode']")
    Assert-Ui ($element.IsEnabled -eq 'False') "Disabled until authorized: $mode"
}

foreach ($name in 'ComputerManagement','ServiceConsole') {
    $element = $view.SelectSingleNode("//*[@*[local-name()='Name']='$name']")
    Assert-Ui ($null -ne $element -and $element.GetAttribute('Click') -eq 'ClientClick') "Native console wired: $name"
}

$launcher = Get-Content (Join-Path $desktop 'WindowsClientLauncher.cs') -Raw
Assert-Ui ($launcher -match 'UseShellExecute\s*=\s*true' -and $launcher -notmatch 'UseShellExecute\s*=\s*(false|console)') 'every Windows client uses the Windows shell and standard UAC behavior'
