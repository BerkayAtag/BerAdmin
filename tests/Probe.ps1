if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Refusing to run outside a disposable CI machine.' }
$reg = @{ Namespace = 'root/default'; ClassName = 'StdRegProv' }
$hklm = [uint32]2147483650
New-Item 'HKLM:\SOFTWARE\Probe' -Force | Out-Null
New-ItemProperty 'HKLM:\SOFTWARE\Probe' -Name Text -Value 'text' -PropertyType String -Force | Out-Null
New-ItemProperty 'HKLM:\SOFTWARE\Probe' -Name Expand -Value '%windir%\x' -PropertyType ExpandString -Force | Out-Null
New-ItemProperty 'HKLM:\SOFTWARE\Probe' -Name Number -Value 7 -PropertyType DWord -Force | Out-Null
New-ItemProperty 'HKLM:\SOFTWARE\Probe' -Name Empty -Value '' -PropertyType String -Force | Out-Null
foreach ($case in @(@('SOFTWARE\Probe','Text'),@('SOFTWARE\Probe','Expand'),@('SOFTWARE\Probe','Number'),@('SOFTWARE\Probe','Empty'),@('SOFTWARE\Probe','Missing'),@('SOFTWARE\NoSuchKey','Missing'))) {
    $r = Invoke-CimMethod @reg -MethodName GetStringValue -Arguments @{ hDefKey = $hklm; sSubKeyName = $case[0]; sValueName = $case[1] }
    "GetStringValue $($case -join ' : ') -> ReturnValue $($r.ReturnValue), value '$($r.sValue)'"
}
foreach ($key in 'SOFTWARE\NoSuchKey','SOFTWARE\Probe') {
    $r = Invoke-CimMethod @reg -MethodName EnumKey -Arguments @{ hDefKey = $hklm; sSubKeyName = $key }
    "EnumKey $key -> ReturnValue $($r.ReturnValue), $(@($r.sNames).Count) names"
}
foreach ($view in 'SOFTWARE\Microsoft','SOFTWARE\WOW6432Node\Microsoft') {
    foreach ($key in Get-ChildItem "HKLM:\$view\Windows\CurrentVersion\Uninstall") {
        foreach ($name in 'DisplayName','DisplayVersion') {
            $r = Invoke-CimMethod @reg -MethodName GetStringValue -Arguments @{ hDefKey = $hklm; sSubKeyName = $key.Name.Substring(19); sValueName = $name }
            if ($r.ReturnValue -ne 0) { "$($r.ReturnValue) $name $($key.PSChildName) kind: $(if ($key.GetValueNames() -contains $name) { $key.GetValueKind($name) } else { 'absent' })" }
        }
    }
}
$s = "$env:SystemRoot\System32"
Get-Item "$s\sysdm.cpl", "$s\SystemProperties*.exe" | ForEach-Object { "$($_.Name) $($_.Length)" }
foreach ($try in @("$s\control.exe","$s\sysdm.cpl"), @("$s\control.exe",'sysdm.cpl'), @("$s\SystemPropertiesComputerName.exe",''), @("$s\SystemPropertiesAdvanced.exe",'')) {
    $running = @(Get-Process | ForEach-Object Id)
    if ($try[1]) { Start-Process $try[0] -ArgumentList $try[1] } else { Start-Process $try[0] }
    Start-Sleep 5
    "== $($try -join ' ')"
    Get-CimInstance Win32_Process | Where-Object { $_.ProcessId -notin $running } | ForEach-Object { "  $($_.Name) <$($_.CommandLine)> title '$((Get-Process -Id $_.ProcessId -ErrorAction SilentlyContinue).MainWindowTitle)'" }
    Get-Process | Where-Object { $_.Id -notin $running -and $_.Name -match '^(rundll32|control|SystemProperties|SystemSettings)' } | Stop-Process -Force -ErrorAction SilentlyContinue
}
exit 0
