[CmdletBinding()]
param([Parameter(Mandatory)][string]$Exe)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
$exeFile = Get-Item -LiteralPath $Exe
if ($exeFile.Name -cne 'BerAdmin.Desktop.exe') { throw 'Expected BerAdmin apphost.' }
$p = Start-Process -FilePath $exeFile.FullName -PassThru -WindowStyle Normal
try {
    for($i=0;$i -lt 35;$i++){
        Start-Sleep -Milliseconds 400
        $p.Refresh()
        if ($p.HasExited -or $p.MainWindowTitle -eq 'BerAdmin') { break }
    }
    if ($p.HasExited -or $p.MainWindowTitle -ne 'BerAdmin') { throw "App did not open BerAdmin window: $($p.MainWindowTitle)" }
    $root = [Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
    $scope = [Windows.Automation.TreeScope]::Descendants
    function Find([string]$name) {
        $condition = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty,$name)
        $root.FindFirst($scope,$condition)
    }
    function Invoke-UiButton([string]$name) {
        $button = Find $name
        if (!$button) { throw "Missing button: $name" }
        $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 650
    }
    function Select-Page([string]$name) {
        $item = Find $name
        if (!$item) { throw "Missing page: $name" }
        $item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Start-Sleep -Milliseconds 650
    }
    foreach ($name in 'Bağlan', 'Hesap ekle') { if (!(Find $name)) { throw "The first page lacks: $name" } }
    if (Find 'Hazır komutlar') { throw 'Pages of a computer are offered before one was chosen.' }
    Invoke-UiButton 'TR / EN'
    foreach ($name in 'Connect', 'Add account') { if (!(Find $name)) { throw "Not in English: $name" } }
    [xml]$en = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../src/BerAdmin.Desktop/Strings/EN.xaml') -Raw -Encoding utf8
    $themeName=$en.SelectSingleNode("//*[@*[local-name()='Key']='Theme']").InnerText
    Invoke-UiButton $themeName
    if (!(Find 'Connect')) { throw 'Page missing after theme switch.' }
    Invoke-UiButton $themeName
    foreach ($page in 'Administrator accounts','Session log','Remote computer') { Select-Page $page }
    Invoke-UiButton 'Work on this computer'
    foreach ($page in 'Ready commands','Windows tools','Overview') { Select-Page $page }
    if (!(Find $env:COMPUTERNAME)) { throw 'The overview does not name this computer.' }
    Write-Output 'PASS WPF startup, Turkish to English, theme, accounts, session log, and the pages for this computer'
    $p.CloseMainWindow() | Out-Null
    if (!$p.WaitForExit(20000)) { throw 'The app kept running after its window was closed.' }
    Write-Output 'PASS closing the window ends the app'
} finally {
    $p.Refresh()
    if (!$p.HasExited) { $p.Kill() }
    $p.Dispose()
}
