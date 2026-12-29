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
$views = @(Get-ChildItem $desktop -Recurse -Filter *.xaml | Where-Object { $_.FullName -notmatch '[\\/](bin|obj|Strings|Theme)[\\/]' })
foreach ($file in $views) {
    $view = Read-UiXml $file.FullName
    $code = Get-Content "$($file.FullName).cs" -Raw
    foreach ($attribute in $view.SelectNodes('//@*')) {
        if ($attribute.LocalName -in @('Click','SelectionChanged','Checked','Unchecked','TextChanged','PasswordChanged')) {
            $handler = '\b' + [regex]::Escape($attribute.Value) + '\s*\('
            if ($code -notmatch $handler) { throw "Missing handler $($attribute.Value) in $($file.Name)" }
        }
    }
    foreach ($grid in $view.SelectNodes("//*[local-name()='DataGrid']")) {
        Assert-Ui ($grid.IsReadOnly -eq 'True' -and $grid.CanUserAddRows -eq 'False' -and $grid.CanUserDeleteRows -eq 'False') "Read-only list grid in $($file.Name)"
    }
}
Assert-Ui ($views.Count -ge 11) 'Wired event handlers in every view'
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
        # A page may keep a template that only it uses.
        if ($text.Contains("x:Key=`"$key`"")) { continue }
        if (!$known.ContainsKey($key) -and !$keys.TR.ContainsKey($key)) { throw "Unresolved resource $key in $($file.Name)" }
    }
}
Assert-Ui $true 'Every view resource resolves'
# A string with the same key as a style or brush replaces it at run time and stops the window from loading.
$clash = @($known.Keys | Where-Object { $keys.TR.ContainsKey($_) })
Assert-Ui ($clash.Count -eq 0) "No string key hides a style or brush $($clash -join ', ')"

# The rule that keeps a password out of sight: it goes to Windows itself, never into a line that a program or a log shows.
$code = @(Get-ChildItem $desktop, (Join-Path $PSScriptRoot '../src/BerAdmin.Core') -Recurse -Filter *.cs | Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' })
$uses = @($code | Select-String -Pattern 'password\(\)' -CaseSensitive)
Assert-Ui ($uses.Count -gt 0 -and @($uses | Where-Object Filename -ne 'Windows.cs').Count -eq 0) 'The password is handed to Windows in one place only'
Assert-Ui (@($code | Select-String -Pattern 'accepteula' | Where-Object { $_.Line -match '\s-(u|p)\s' }).Count -eq 0) 'PsExec gets no account on its command line'
