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
    Select-Page 'Uzak bilgisayar'
    $console = Find 'Bilgisayar Yönetimi'
    if (!$console -or $console.Current.IsEnabled) { throw 'TR console missing or enabled without consent.' }
    Invoke-UiButton 'TR / EN'
    $console = Find 'Computer Management'
    $service = Find 'Service console'
    if (!$console -or !$service -or $console.Current.IsEnabled -or $service.Current.IsEnabled) { throw 'EN consoles missing or enabled without consent.' }
    [xml]$en = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../src/BerAdmin.Desktop/Strings/EN.xaml') -Raw -Encoding utf8
    $themeName=$en.SelectSingleNode("//*[@*[local-name()='Key']='Theme']").InnerText
    Invoke-UiButton $themeName
    if (!(Find 'Computer Management')) { throw 'Console missing after theme switch.' }
    Invoke-UiButton $themeName
    foreach ($page in 'Overview','Ready commands','Windows tools','Session log') { Select-Page $page }
    Write-Output 'PASS WPF startup, Turkish to English, disabled native console controls, theme action, page navigation'
    $p.CloseMainWindow() | Out-Null
    if (!$p.WaitForExit(20000)) { throw 'The app kept running after its window was closed.' }
    Write-Output 'PASS closing the window ends the app'
} finally {
    $p.Refresh()
    if (!$p.HasExited) { $p.Kill() }
    $p.Dispose()
}
