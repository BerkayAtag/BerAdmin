using System.Text.RegularExpressions;

namespace BerAdmin.Core;

/// <summary>What an action still has to be told.</summary>
public enum ActionInput
{
    None,
    /// <summary>The name of an account, for example DOMAIN\user.</summary>
    Account,
    /// <summary>One of the choices that the row offers.</summary>
    Choice,
    /// <summary>A new password. It goes to Windows directly and never into a script.</summary>
    Password
}

/// <summary>Something that can be done on the target with a row of a list.</summary>
/// <param name="Key">Names the button (Act_Key) and, when it asks first, the question (Act_Key_Ask).</param>
/// <param name="Fits">Whether it makes sense for the row as it is now.</param>
/// <param name="Script">What runs on the target, made from the row and what was entered.</param>
public sealed record RowAction(string Key, Func<ListRow, bool> Fits, Func<ListRow, string, string> Script)
{
    /// <summary>Ends, removes or cuts something off, so it asks first.</summary>
    public bool Asks { get; init; }
    public ActionInput Input { get; init; }
    /// <summary>For <see cref="ActionInput.Choice"/>.</summary>
    public Func<ListRow, string[]> Choices { get; init; } = _ => [];
    /// <summary>Actions of one group share a button with a menu.</summary>
    public string? Group { get; init; }
    /// <summary>Works on the computer as a whole, so no row has to be chosen.</summary>
    public bool ForAll { get; init; }
    /// <summary>BerAdmin itself reaches the target through this. Without it there is no connection any more.</summary>
    public Func<ListRow, bool> CutsOff { get; init; } = _ => false;
    /// <summary>The script ends with this code when Windows does not offer it for this row; nothing was changed then. Act_Key_Refused says why.</summary>
    public int Refusal { get; init; }
}

public static partial class RowActions
{
    /// <summary>What can be done with the rows of a list. Ending processes has a way of its own: <see cref="TargetLists.EndProcess"/>.</summary>
    public static IReadOnlyList<RowAction> For(TargetList list) => ByList.TryGetValue(list.Id, out var actions) ? actions : [];

    private static string Text(ListRow row, TargetList list, string column) => row.Cells[Array.FindIndex(list.Columns, c => c.Key == column)]?.ToString() ?? "";
    private static string Quoted(ListRow row, TargetList list, string column) => RemoteScript.Literal(Text(row, list, column));

    /// <summary>Errors of a cmdlet hide what Windows said inside them; this brings it out.</summary>
    private static string Do(string script) => Lines().Replace("$ErrorActionPreference = 'Stop'; try { " + script.Trim() +
        " } catch { $why = $_.Exception; while ($why.InnerException) { $why = $why.InnerException }; throw $why.Message }", " ").Trim();

    [GeneratedRegex(@"\s*\n\s*")]
    private static partial Regex Lines();

    // ----- Services.

    private static string Service(ListRow row, string script) => Do($$"""
        $name = {{Quoted(row, TargetLists.Services, "ItemName")}};
        $service = Get-Service | Where-Object { $_.Name -eq $name };
        if (!$service) { throw $name + ' ?' };
        {{script}}
        """);
    private static string State(ListRow row) => Text(row, TargetLists.Services, "ServiceState");
    private static string Mode(ListRow row) => Text(row, TargetLists.Services, "StartMode");
    private static bool Delayed(ListRow row) => Text(row, TargetLists.Services, "DelayedStart") == "True";
    /// <summary>Without these PsExec, WinRM and the file shares do not answer any more.</summary>
    private static bool CarriesUs(ListRow row) => Text(row, TargetLists.Services, "ItemName").ToUpperInvariant() is "LANMANSERVER" or "WINRM" or "RPCSS" or "RPCEPTMAPPER" or "DCOMLAUNCH" or "WINMGMT" or "SAMSS" or "NETLOGON";

    private const string Started = "$service.WaitForStatus('Running', [TimeSpan]::FromSeconds(45));";
    private static RowAction StartMode(string key, string mode, Func<ListRow, bool> fits, bool asks = false) => new(key, fits, (row, _) => Do($$"""
        & ([Environment]::SystemDirectory + '\sc.exe') config {{Quoted(row, TargetLists.Services, "ItemName")}} start= {{mode}}
        """)) { Group = "ServiceStartMode", Asks = asks, CutsOff = asks ? CarriesUs : _ => false };

    private static readonly RowAction[] Services =
    [
        new("ServiceStart", row => State(row) == "Stopped" && Mode(row) != "Disabled", (row, _) => Service(row, "Start-Service -InputObject $service; " + Started)),
        // What depends on it stops with it. Windows itself refuses to stop what it cannot do without.
        new("ServiceStop", row => State(row) == "Running", (row, _) => Service(row, "Stop-Service -InputObject $service -Force; $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(45));")) { Asks = true, CutsOff = CarriesUs },
        new("ServiceRestart", row => State(row) == "Running", (row, _) => Service(row, "Restart-Service -InputObject $service -Force; " + Started)) { Asks = true, CutsOff = CarriesUs },
        StartMode("ServiceAutomatic", "auto", row => Mode(row) != "Auto" || Delayed(row)),
        // A service that Windows starts at a fixed place in the order cannot wait. sc.exe would notice halfway.
        new("ServiceDelayed", row => Mode(row) != "Auto" || !Delayed(row), (row, _) => Do($$"""
            if ([Microsoft.Win32.Registry]::GetValue('HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\' + {{Quoted(row, TargetLists.Services, "ItemName")}}, 'Group', '')) { $global:LASTEXITCODE = 87 }
            else { & ([Environment]::SystemDirectory + '\sc.exe') config {{Quoted(row, TargetLists.Services, "ItemName")}} start= delayed-auto }
            """)) { Group = "ServiceStartMode", Refusal = 87 },
        StartMode("ServiceManual", "demand", row => Mode(row) != "Manual"),
        StartMode("ServiceDisabled", "disabled", row => Mode(row) != "Disabled", asks: true)
    ];

    // ----- Scheduled tasks.

    private static string Task(ListRow row, string script) => Do($$"""
        $service = New-Object -ComObject Schedule.Service; $service.Connect();
        $task = $service.GetFolder({{Quoted(row, TargetLists.Tasks, "TaskPath")}}).GetTask({{Quoted(row, TargetLists.Tasks, "ItemName")}});
        {{script}}
        """);
    private static string TaskState(ListRow row) => Text(row, TargetLists.Tasks, "ServiceState");

    private static readonly RowAction[] Tasks =
    [
        new("TaskRun", row => TaskState(row) is not ("Disabled" or "Running"), (row, _) => Task(row, "[void]$task.Run($null);")),
        new("TaskEnd", row => TaskState(row) == "Running", (row, _) => Task(row, "$task.Stop(0);")) { Asks = true },
        new("TaskEnable", row => TaskState(row) == "Disabled", (row, _) => Task(row, "$task.Enabled = $true;")),
        new("TaskDisable", row => TaskState(row) != "Disabled", (row, _) => Task(row, "$task.Enabled = $false;")) { Asks = true }
    ];

    // ----- Devices.

    /// <summary>Windows' number for a device that somebody has switched off.</summary>
    private static bool Off(ListRow row) => row.Cells[Array.FindIndex(TargetLists.Devices.Columns, c => c.Key == "DeviceProblem")] is 22m;
    private static bool Known(ListRow row) => Text(row, TargetLists.Devices, "DeviceId").Length > 0;
    private static string Device(ListRow row, string verb) => Do($"{verb}-PnpDevice -InstanceId {Quoted(row, TargetLists.Devices, "DeviceId")} -Confirm:$false;");

    private static readonly RowAction[] Devices =
    [
        new("DeviceEnable", row => Known(row) && Off(row), (row, _) => Device(row, "Enable")),
        new("DeviceDisable", row => Known(row) && !Off(row), (row, _) => Device(row, "Disable")) { Asks = true, CutsOff = row => Text(row, TargetLists.Devices, "DeviceClass") == "Net" },
        new("DeviceScan", _ => true, (_, _) => Do(@"& ([Environment]::SystemDirectory + '\pnputil.exe') /scan-devices")) { ForAll = true }
    ];

    // ----- Firewall.

    /// <summary>Several rules can have one name; the rest of the row tells them apart.</summary>
    private static string Rule(ListRow row, bool on) => Do($$"""
        $name = {{Quoted(row, TargetLists.Firewall, "ItemName")}}; $program = {{Quoted(row, TargetLists.Firewall, "FilePath")}}; $ports = {{Quoted(row, TargetLists.Firewall, "LocalPorts")}};
        $rules = @((New-Object -ComObject HNetCfg.FwPolicy2).Rules | Where-Object { $_.Name -eq $name -and $_.Direction -eq {{(Text(row, TargetLists.Firewall, "Direction") == "In" ? 1 : 2)}} -and
            ([string]$_.ApplicationName).Trim() -eq $program -and ([string]$_.LocalPorts).Trim() -eq $ports -and $_.Enabled -eq {{(on ? "$false" : "$true")}} });
        if (!$rules.Count) { throw $name + ' ?' };
        $rules | ForEach-Object { $_.Enabled = {{(on ? "$true" : "$false")}} };
        """);
    private static bool RuleOn(ListRow row) => Text(row, TargetLists.Firewall, "Enabled") == "True";

    private static readonly RowAction[] Firewall =
    [
        new("RuleEnable", row => !RuleOn(row), (row, _) => Rule(row, true)) { Asks = true },
        new("RuleDisable", RuleOn, (row, _) => Rule(row, false)) { Asks = true }
    ];

    // ----- Shares, and who uses them.

    private static readonly RowAction[] Shares =
    [
        // Windows sets up its own shares again, and BerAdmin needs them.
        new("ShareRemove", row => !Text(row, TargetLists.Shares, "ItemName").EndsWith('$'), (row, _) => Do($"Remove-SmbShare -Name {Quoted(row, TargetLists.Shares, "ItemName")} -Force;")) { Asks = true }
    ];
    private static readonly RowAction[] ShareSessions =
    [
        new("SessionClose", _ => true, (row, _) => Do($"Close-SmbSession -SessionId {Digits(Text(row, TargetLists.ShareSessions, "SessionNumber"))} -Force;")) { Asks = true }
    ];
    private static readonly RowAction[] OpenFiles =
    [
        new("OpenFileClose", _ => true, (row, _) => Do($"Close-SmbOpenFile -FileId {Digits(Text(row, TargetLists.OpenFiles, "FileNumber"))} -Force;")) { Asks = true }
    ];
    private static string Digits(string number) => number.Length > 0 && number.All(char.IsAsciiDigit) ? number : throw new FormatException("Not a number.");

    // ----- Local users and groups.

    private static bool UserOn(ListRow row) => Text(row, TargetLists.Users, "Enabled") == "True";
    private static string Sid(ListRow row, TargetList list) => Quoted(row, list, "SecurityId");

    private static readonly RowAction[] Users =
    [
        new("UserPassword", _ => true, (_, _) => throw new InvalidOperationException("A password never goes into a script.")) { Input = ActionInput.Password },
        new("UserEnable", row => !UserOn(row), (row, _) => Do($"Enable-LocalUser -SID {Sid(row, TargetLists.Users)};")),
        new("UserDisable", UserOn, (row, _) => Do($"Disable-LocalUser -SID {Sid(row, TargetLists.Users)};")) { Asks = true },
        new("UserUnlock", row => Text(row, TargetLists.Users, "LockedOut") == "True", (row, _) => Do(
            $"$user = [ADSI]('WinNT://./' + {Quoted(row, TargetLists.Users, "ItemName")} + ',user'); $user.psbase.InvokeSet('IsAccountLocked', $false); $user.psbase.CommitChanges();"))
    ];

    private static string[] Members(ListRow row) => Text(row, TargetLists.Groups, "GroupMembers").Split(", ", StringSplitOptions.RemoveEmptyEntries);
    /// <summary>In the list a member of this computer carries its name; an account that is gone is only a number.</summary>
    private static string Member(ListRow row, string verb, string member) => Do($"{verb}-LocalGroupMember -SID {Sid(row, TargetLists.Groups)} -Member {RemoteScript.Literal(member)};");

    private static readonly RowAction[] Groups =
    [
        new("GroupAdd", _ => true, (row, member) => Member(row, "Add", member)) { Input = ActionInput.Account },
        new("GroupRemove", row => Members(row).Length > 0, (row, member) => Member(row, "Remove", member)) { Input = ActionInput.Choice, Choices = Members, Asks = true }
    ];

    // ----- Policies.

    private static readonly RowAction[] Policies =
    [
        new("PolicyRefresh", _ => true, (_, _) => Toolbox.Command("GpUpdate").TargetBody) { ForAll = true }
    ];

    private static readonly Dictionary<string, RowAction[]> ByList = new()
    {
        ["Services"] = Services, ["Tasks"] = Tasks, ["Devices"] = Devices, ["Firewall"] = Firewall, ["Shares"] = Shares, ["ShareSessions"] = ShareSessions,
        ["OpenFiles"] = OpenFiles, ["Users"] = Users, ["Groups"] = Groups, ["ComputerPolicies"] = Policies, ["PolicyObjects"] = Policies
    };
    public static IEnumerable<RowAction> All => ByList.Values.SelectMany(a => a).Distinct();
}
