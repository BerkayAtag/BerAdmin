# Temporary: what Remote Assistance does with an address, and what leaves its second process behind.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$address = (Get-NetIPConfiguration | Where-Object { $_.IPv4DefaultGateway } | Select-Object -First 1).IPv4Address.IPAddress
$other = ($address -replace '\d+$', '250')
foreach ($target in $address, 'beradmin-target', $address, $other, $address) {
    Get-Process msra -ErrorAction SilentlyContinue | ForEach-Object { "left over: $($_.Id)"; $_.Kill(); [void]$_.WaitForExit(5000) }
    "=== $target"
    Start-Process msra.exe -ArgumentList '/offerra', $target
    foreach ($wait in 2, 4, 8) {
        Start-Sleep $wait
        "-- after $wait s more"
        Get-CimInstance Win32_Process -Filter "Name='msra.exe' or Name='raserver.exe'" | ForEach-Object {
            $parent = Get-CimInstance Win32_Process -Filter "ProcessId=$($_.ParentProcessId)"
            "  $($_.ProcessId) [$($_.CommandLine)] parent $($parent.Name) [$($parent.CommandLine)] session $($_.SessionId) owner $((Invoke-CimMethod $_ -MethodName GetOwner).User)"
        }
        $root = [System.Windows.Automation.AutomationElement]::RootElement
        foreach ($p in Get-Process msra -ErrorAction SilentlyContinue) {
            $of = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $p.Id)
            foreach ($w in $root.FindAll('Children', $of)) {
                $texts = $w.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name } | Where-Object { $_ } | Select-Object -Unique -First 12
                "  $($p.Id) '$($w.Current.Name)': $($texts -join ' / ')"
            }
        }
    }
}
Get-WinEvent -LogName 'Microsoft-Windows-RemoteAssistance/Operational' -MaxEvents 20 -ErrorAction SilentlyContinue | ForEach-Object { "$($_.TimeCreated) $($_.Id) $($_.Message)" }
exit 0
