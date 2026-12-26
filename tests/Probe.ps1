param([string]$Name = 'beradmin-target.lab.test')
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Refusing to run outside a disposable CI machine.' }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$root = [System.Windows.Automation.AutomationElement]::RootElement
$all = [System.Windows.Automation.Condition]::TrueCondition
$tree = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::TreeItem)
$text = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
function Top { @($root.FindAll('Children', $all) | ForEach-Object { $_ }) }
function Try-It($label, $file, $arguments) {
    Write-Output "=== $label"
    $before = @(Top | ForEach-Object { $_.Current.NativeWindowHandle })
    $running = @(Get-Process | ForEach-Object Id)
    try { if ($arguments) { Start-Process $file -ArgumentList $arguments -ErrorAction Stop } else { Start-Process $file -ErrorAction Stop } } catch { Write-Output "  start failed: $_"; return }
    foreach ($wait in 4, 8) {
        Start-Sleep $wait
        $new = @(Get-CimInstance Win32_Process | Where-Object { $_.ProcessId -notin $running } | ForEach-Object { "$($_.Name) <$($_.CommandLine)>" })
        Write-Output "  processes: $($new -join ' ; ')"
        foreach ($w in Top | Where-Object { $_.Current.NativeWindowHandle -notin $before }) {
            $items = @($w.FindAll('Descendants', $tree) | Select-Object -First 6 | ForEach-Object { $_.Current.Name })
            $texts = @($w.FindAll('Descendants', $text) | Select-Object -First 12 | ForEach-Object { $_.Current.Name })
            Write-Output "  window '$($w.Current.Name)' [$($w.Current.ClassName)] tree: $($items -join ' / ') texts: $($texts -join ' / ')"
        }
    }
    Get-Process | Where-Object { $_.Id -notin $running -and $_.Name -match '^(mmc|rundll32|control|SystemProperties|SystemSettings|eventvwr)' } | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep 1
}
$s = "$env:SystemRoot\System32"
Try-It 'event viewer: /computer=' "$s\mmc.exe" @("$s\eventvwr.msc", "/computer=$Name")
Try-It 'event viewer: /computer:' "$s\mmc.exe" @("$s\eventvwr.msc", "/computer:$Name")
Try-It 'event viewer: eventvwr.exe NAME' "$s\eventvwr.exe" @($Name)
Try-It 'event viewer: eventvwr.exe unknown name' "$s\eventvwr.exe" @('no-such-machine.lab.test')
Try-It 'services: /computer=' "$s\mmc.exe" @("$s\services.msc", "/computer=$Name")
Try-It 'computer management: /computer=' "$s\mmc.exe" @("$s\compmgmt.msc", "/computer=$Name")
Try-It 'system properties: control + full path' "$s\control.exe" @("$s\sysdm.cpl")
Try-It 'system properties: control + name' "$s\control.exe" @('sysdm.cpl')
Try-It 'system properties: SystemPropertiesComputerName' "$s\SystemPropertiesComputerName.exe" @()
exit 0
