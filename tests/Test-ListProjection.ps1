# Run only the list projection in a test scope. All CIM command names are local test doubles.
param([ValidateSet('ConfigMgr','BigFix')][string]$MissingClient, [switch]$MissingChannel, [switch]$EmptyChannel)
$ErrorActionPreference = 'Stop'
$file = Join-Path $PSScriptRoot '../src/BerAdmin.Desktop/ReadInventory.ps1'
$errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile((Resolve-Path $file), [ref]$null, [ref]$errors)
if ($errors.Count) { throw 'Parse error' }
$branch = $ast.Find({param($n) $n -is [System.Management.Automation.Language.IfStatementAst] -and $n.Clauses[0].Item1.Extent.Text -eq '$Section -ne ''Overview'''},$true)
if (!$branch) { throw 'Missing section dispatch' }
$projection = [scriptblock]::Create($branch.Extent.Text)
function Get-CimInstance($ClassName,$Property,$Filter,$Namespace,$CimSession,$OperationTimeoutSec) {
    if ($ClassName -eq 'Win32_NTEventlogFile') {
        $log = if ($Section -eq 'SystemEvents') { 'System' } else { 'Application' }
        if (($Property -join ',') -ne 'LogfileName' -or $Filter -ne "LogfileName = '$log'") { throw 'Channel query scope' }
        if ($MissingChannel) { return }
        return [pscustomobject]@{ LogfileName = $log }
    } elseif ($ClassName -eq 'Win32_NTLogEvent') {
        if ($MissingChannel) { throw 'Missing channel was queried' }
        if ($EmptyChannel) { return }
        if ((($Property | Sort-Object) -join ',') -ne 'EventCode,EventType,SourceName,TimeGenerated') { throw 'Unexpected event fields' }
        $log = if ($Section -eq 'SystemEvents') { 'System' } else { 'Application' }
        if ($Filter -notmatch "Logfile\s*=\s*'$log'" -or $Filter -notmatch 'EventType\s*=\s*1' -or $Filter -notmatch 'EventType\s*=\s*2') { throw 'Event log or severity scope' }
        if ($Filter -notmatch "TimeGenerated\s*>=\s*'(\d{14})") { throw 'Missing event cutoff' }
        $cutoff = [datetime]::ParseExact($Matches[1], 'yyyyMMddHHmmss', [cultureinfo]::InvariantCulture)
        if ([Math]::Abs(($cutoff - [datetime]::UtcNow.AddHours(-24)).TotalMinutes) -gt 2) { throw 'Expected 24h UTC cutoff' }
        1..101 | ForEach-Object {
            [pscustomobject]@{ TimeGenerated = [datetime]::new(2026,1,1,1,2,3,[DateTimeKind]::Utc)
                SourceName = 'ExampleSource'; EventCode = 42; EventType = 2; Message = 'SENSITIVE-FIXTURE-NEVER-SERIALIZE' }
        }
    } elseif ($ClassName -eq 'Win32_QuickFixEngineering') {
        if (($Property -join ',') -ne 'HotFixID,InstalledOn') { throw 'QFE projection scope' }
        1..101 | ForEach-Object { [pscustomobject]@{ HotFixID="KB$_"; InstalledOn='11/12/2026'; InstalledBy='FIXTURE-PRIVATE' } }
    } elseif ($ClassName -eq 'RSOP_GPO') {
        if ($Namespace -ne 'root/RSOP/Computer' -or ($Property -join ',') -ne 'name,guidName,version' -or
            $Filter -ne 'enabled = TRUE AND accessDenied = FALSE AND filterAllowed = TRUE') { throw 'Computer policy query scope' }
        [pscustomobject]@{ name='Example policy'; guidName='{11111111-2222-3333-4444-555555555555}'; version=4; fileSystemPath='FIXTURE-PRIVATE' }

    } elseif ($ClassName -eq 'Win32_EncryptableVolume') {
        if ($Namespace -ne 'root/cimv2/Security/MicrosoftVolumeEncryption' -or
            (($Property | Sort-Object) -join ',') -ne 'ConversionStatus,DriveLetter,ProtectionStatus') { throw 'BitLocker query scope' }
        [pscustomobject]@{ DriveLetter='C:'; ProtectionStatus=1; ConversionStatus=3 }
        [pscustomobject]@{ DriveLetter=$null; ProtectionStatus=0; ConversionStatus=0 }
    } elseif ($ClassName -eq 'Win32_Service') {
        if ($Section -in @('ConfigMgr','BigFix')) {
            $service = if ($Section -eq 'ConfigMgr') { 'CcmExec' } else { 'BESClient' }
            if ($Filter -notmatch "^Name\s*=\s*'$service'$") { throw 'Client service query scope' }
            if ($MissingClient) { return }
            [pscustomobject]@{ Name=$service; State='Stopped'; StartMode='Manual' }
            return
        }
        1..101 | ForEach-Object { @{ Name = "service$_"; State = 'Running'; StartMode = 'Manual' } }
    } elseif ($ClassName -eq 'Win32_Process') {
        @{ Name = 'example'; ProcessId = 42 }
    } elseif ($ClassName -eq 'Win32_LogonSession') {
        $types = [regex]::Matches($Filter,'(?i)LogonType\s*=\s*(\d+)') | ForEach-Object { [int]$_.Groups[1].Value }
        if ((($types | Sort-Object) -join ',') -ne '2,10,11,12') { throw 'Interactive session filter' }
        [pscustomobject]@{ LogonId = '4096'; LogonType = 10 }
    } else { throw "Unexpected class: $ClassName" }
}
function Get-ScheduledTask($CimSession) {
    [pscustomobject]@{ TaskName='ExampleTask'; TaskPath='\Example\'; State='Ready'; Actions='FIXTURE-PRIVATE' }
}

function Get-CimAssociatedInstance($InputObject,$Association,$ResultClassName,$CimSession,$OperationTimeoutSec,$Namespace) {
    if ($InputObject.LogonId -ne '4096' -or $Association -ne 'Win32_LoggedOnUser' -or $ResultClassName -ne 'Win32_Account') {
        throw 'Unexpected session association'
    }
    [pscustomobject]@{ Name = 'sample'; Domain = 'LAB' }
}
function Invoke-CimMethod($ClassName,$Namespace,$CimSession,$OperationTimeoutSec,$MethodName,$Arguments,$InputObject) {
    if ($Section -eq 'BitLocker') {
        if ($MethodName -ne 'GetLockStatus' -or $null -eq $InputObject) { throw 'BitLocker method scope' }
        return @{ ReturnValue=0; LockStatus=1 }
    }
    if ($ClassName -ne 'StdRegProv' -or $Arguments.hDefKey -ne 2147483650) { throw 'Wrong registry scope' }
    if ($MethodName -eq 'EnumKey') { return @{ ReturnValue = 0; sNames = @('AddressBook', 'fixture') } }
    if ($MethodName -ne 'GetStringValue') { throw 'Unexpected registry method' }
    if ($Arguments.sValueName -notin 'DisplayName', 'DisplayVersion') { throw 'Unexpected registry value' }
    # Real Windows answers 1 for a value that is not there. AddressBook has no name on every Windows.
    if ($Arguments.sValueName -eq 'DisplayVersion' -or $Arguments.sSubKeyName -like '*\AddressBook') { return @{ ReturnValue = 1 } }
    return @{ ReturnValue = 0; sValue = 'sample' }
}
$query = @{}
if ($MissingClient) {
    $Section = $MissingClient
    & $projection
    exit $LASTEXITCODE
}
if ($MissingChannel -or $EmptyChannel) {
    $Section = 'SystemEvents'
    $body = & $projection
    if ($MissingChannel) { exit $LASTEXITCODE }
    if ($body -match 'FIXTURE-PRIVATE') { throw 'Unexpected private field in serialized output' }
    $page = $body | ConvertFrom-Json
    if ($null -eq $page -or $page.Rows.Count -ne 0 -or $page.Truncated) { throw 'Expected empty success' }
    exit 0
}
foreach ($Section in @('Services','Processes','Applications','Sessions','SystemEvents','ApplicationEvents','ConfigMgr','BigFix','BitLocker','Updates','ScheduledTasks','ComputerPolicy')) {
    $body = & $projection
    if ($body -match 'FIXTURE-PRIVATE') { throw 'Unexpected private field in serialized output' }
    $page = $body | ConvertFrom-Json
    if ($page.Kind -ne $Section) { throw 'Wrong module' }
    switch ($Section) {
        { $_ -in @('SystemEvents','ApplicationEvents') } {
            $row = $page.Rows[0]
            if ($page.Rows.Count -ne 100 -or !$page.Truncated -or $row.Extra -ne '2' -or ($page | ConvertTo-Json -Depth 5) -match 'SENSITIVE-FIXTURE' -or
                $body -notmatch '"Name"\s*:\s*"2026-01-01T01:02:03\.\d+Z"' -or $row.Detail -notmatch 'ExampleSource' -or
                $row.Detail -notmatch '42') { throw 'Event projection' }
        }
        { $_ -in @('ConfigMgr','BigFix') } {
            $service = if ($_ -eq 'ConfigMgr') { 'CcmExec' } else { 'BESClient' }
            if ($page.Rows.Count -ne 1 -or $page.Rows[0].Name -ne $service -or $page.Rows[0].Detail -ne 'Stopped' -or $page.Rows[0].Extra -ne 'Manual') { throw 'Client service projection' }
        }
        BitLocker {
            $row = $page.Rows[0]
            if ($page.Rows.Count -ne 2 -or $row.Name -ne 'C:' -or $row.Detail -notmatch '1.*3' -or $row.Extra -ne '1' -or $page.Rows[1].Name -ne ([string][char]0x2014)) { throw 'BitLocker projection' }
        }
        Updates {
            if ($page.Rows.Count -ne 100 -or !$page.Truncated -or $page.Rows[0].Name -ne 'KB1' -or $page.Rows[0].Detail -ne '11/12/2026') { throw 'QFE rows or truncated marker' }
        }
        ScheduledTasks {
            if ($page.Rows.Count -ne 1 -or $page.Rows[0].Name -ne 'ExampleTask' -or $page.Rows[0].Detail -ne '\Example\' -or $page.Rows[0].Extra -ne 'Ready') { throw 'Scheduled task projection' }
        }
        ComputerPolicy {
            if ($page.Rows.Count -ne 1 -or $page.Rows[0].Name -ne 'Example policy' -or $page.Rows[0].Detail -ne '{11111111-2222-3333-4444-555555555555}' -or $page.Rows[0].Extra -ne '4') { throw 'Computer policy projection' }
        }

        Services { if ($page.Rows.Count -ne 100 -or !$page.Truncated) { throw 'Service limit' } }
        Processes { if ($page.Rows.Count -ne 1 -or $page.Rows[0].Detail -ne '42') { throw 'PID projection' } }
        Sessions {
            if ($page.Rows.Count -ne 1 -or $page.Rows[0].Name -ne 'LAB\sample' -or $page.Rows[0].Detail -ne '4096' -or $page.Rows[0].Extra -ne '10') {
                throw 'Session account projection'
            }
        }
        Applications {
            if ($page.Rows.Count -ne 2 -or ($page.Rows.Extra -join ',') -ne 'Native,WOW64' -or $page.Rows[0].Detail -ne '') {
                throw 'Uninstall registry projection'
            }
        }
    }
    Write-Output "PASS local projection $Section"
}

foreach ($client in @('ConfigMgr','BigFix')) {
    & (Get-Process -Id $PID).Path -NoProfile -File $PSCommandPath -MissingClient $client
    if ($LASTEXITCODE -ne 11) { throw "Missing $client should produce exit 11, observed $LASTEXITCODE" }
    Write-Output "PASS absent client $client"
}

& (Get-Process -Id $PID).Path -NoProfile -File $PSCommandPath -MissingChannel
if ($LASTEXITCODE -ne 13) { throw "Missing event channel should produce exit 13, observed $LASTEXITCODE" }
Write-Output 'PASS absent event channel'
& (Get-Process -Id $PID).Path -NoProfile -File $PSCommandPath -EmptyChannel
if ($LASTEXITCODE -ne 0) { throw 'Existing empty channel failed' }
Write-Output 'PASS existing channel without matching events'
