using System.IO.Compression;
using System.Text;
using System.Text.Json;
using BerAdmin.Core;

/// <summary>Reports as gpresult writes them, and the records that take their place where it refuses.</summary>
internal static class PolicyChecks
{
    private const string Types = "xmlns=\"http://www.microsoft.com/GroupPolicy/Types\"", Settings = "xmlns=\"http://www.microsoft.com/GroupPolicy/Settings\"";

    private static string Setting(string kind, string gpo, int precedence, string content) =>
        $"""<q1:{kind}><GPO xmlns="http://www.microsoft.com/GroupPolicy/Settings/Base"><Identifier {Types}>{gpo}</Identifier><Domain {Types}>corp.example</Domain></GPO><Precedence xmlns="http://www.microsoft.com/GroupPolicy/Settings/Base">{precedence}</Precedence>{content}</q1:{kind}>""";

    private static string Extension(string name, string space, params string[] settings) =>
        $"""<ExtensionData><Extension xmlns:q1="http://www.microsoft.com/GroupPolicy/Settings/{space}" {Settings}>{string.Concat(settings)}<q1:Blocked>false</q1:Blocked></Extension><Name {Settings}>{name}</Name></ExtensionData>""";

    private static string Gpo(string id, string name, string link, string rest = "", int version = 3, string enabled = "true", string denied = "false", string allowed = "true") =>
        $"""<GPO><Name>{name}</Name><Path><Identifier {Types}>{id}</Identifier><Domain {Types}>corp.example</Domain></Path><VersionDirectory>{version}</VersionDirectory><VersionSysvol>{version}</VersionSysvol><Enabled>{enabled}</Enabled><IsValid>true</IsValid><FilterAllowed>{allowed}</FilterAllowed><AccessDenied>{denied}</AccessDenied>{link}{rest}</GPO>""";

    private static string Link(string place, int applied, int order, string enforced = "false", string enabled = "true") =>
        $"<Link><SOMPath>{place}</SOMPath><SOMOrder>1</SOMOrder><AppliedOrder>{applied}</AppliedOrder><LinkOrder>{order}</LinkOrder><Enabled>{enabled}</Enabled><NoOverride>{enforced}</NoOverride></Link>";

    private static string Report(string results, string content) =>
        $"""<?xml version="1.0" encoding="utf-16"?><Rsop xmlns="http://www.microsoft.com/GroupPolicy/Rsop"><ReadTime>2026-12-29T09:48:10Z</ReadTime><DataType>LoggedData</DataType><{results}><Name>PC-07</Name><SecurityGroup><Name {Types}>Everyone</Name></SecurityGroup>{content}<EventsDetails /></{results}></Rsop>""";

    private static object Part(string account, string xml, string said = "", string[][]? found = null)
    {
        var packed = "";
        if (xml.Length > 0)
        {
            var memory = new MemoryStream();
            using (var zip = new GZipStream(memory, CompressionMode.Compress)) zip.Write([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(xml)]);
            packed = Convert.ToBase64String(memory.ToArray());
        }
        return new { Account = account, Xml = packed, Said = said, Found = found ?? [] };
    }

    private static string Answer(params object[] parts) => JsonSerializer.Serialize(new { Machine = "PC-07", Reports = parts });

    internal static void Run(Action<string, bool> check)
    {
        const string domain = "{31B2F340-016D-11D2-945F-00C04FB984F9}", desk = "{6AC1786C-016F-11D2-945F-00C04FB984F9}";
        var computer = Report("ComputerResults",
            Gpo(domain, "Default Domain Policy", Link("corp.example", 1, 1), "<SecurityFilter>NT AUTHORITY\\Authenticated Users</SecurityFilter><ExtensionName>Registry</ExtensionName><ExtensionName>Security</ExtensionName>") +
            Gpo(desk, "Masaüstü ayarları", Link("corp.example/Bilgisayarlar", 2, 3, enforced: "true")) +
            Gpo("{3}", "Yalnız sunucular", Link("corp.example", 0, 2), "<FilterID>{9}</FilterID><FilterName>Sunucu mu</FilterName>", allowed: "false") +
            Gpo("{4}", "Reddedilen", Link("corp.example", 0, 4), denied: "true") + Gpo("{5}", "Boş", Link("corp.example", 0, 5), version: 0) +
            Gpo("{6}", "Kapalı bağlantı", Link("corp.example", 0, 6, enabled: "false")) + Gpo("{7}", "Kapalı", Link("corp.example", 0, 7), enabled: "false") +
            Extension("Registry", "Registry",
                Setting("Policy", desk, 1, "<q1:Name>Configure Automatic Updates</q1:Name><q1:State>Enabled</q1:State><q1:Explain>Specifies whether.</q1:Explain><q1:Supported>Windows XP</q1:Supported><q1:Category>Windows Components/Windows Update</q1:Category>" +
                    "<q1:DropDownList><q1:Name>Configure automatic updating:</q1:Name><q1:State>Enabled</q1:State><q1:Value><q1:Name>4 - Auto download</q1:Name></q1:Value></q1:DropDownList>" +
                    "<q1:Text><q1:Name>The following settings are only required for 4.</q1:Name></q1:Text><q1:Checkbox><q1:Name>Install during maintenance</q1:Name><q1:State>Disabled</q1:State></q1:Checkbox>" +
                    "<q1:Numeric><q1:Name>Days</q1:Name><q1:State>Enabled</q1:State><q1:Value>7</q1:Value></q1:Numeric>" +
                    "<q1:ListBox><q1:Name>Sites</q1:Name><q1:State>Enabled</q1:State><q1:ExplicitValue>true</q1:ExplicitValue><q1:Additive>false</q1:Additive><q1:Value><q1:Element><q1:Name>a</q1:Name><q1:Data>1</q1:Data></q1:Element><q1:Element><q1:Name>b</q1:Name><q1:Data>2</q1:Data></q1:Element></q1:Value></q1:ListBox>"),
                Setting("Policy", domain, 2, "<q1:Name>Configure Automatic Updates</q1:Name><q1:State>Disabled</q1:State><q1:Category>Windows Components/Windows Update</q1:Category>"),
                Setting("RegistrySetting", domain, 1, "<q1:KeyPath>Software\\Policies\\BerAdmin</q1:KeyPath><q1:AdmSetting>false</q1:AdmSetting>"),
                Setting("RegistrySetting", domain, 1, "<q1:KeyPath>Software\\Policies\\BerAdmin</q1:KeyPath><q1:AdmSetting>false</q1:AdmSetting><q1:Value><q1:Name>Example</q1:Name><q1:String>text</q1:String></q1:Value>")) +
            Extension("Security", "Security",
                Setting("Account", domain, 1, "<q1:Name>MinimumPasswordLength</q1:Name><q1:SettingNumber>12</q1:SettingNumber><q1:Type>Password</q1:Type>"),
                Setting("UserRightsAssignment", domain, 1, $"<q1:Name>SeBackupPrivilege</q1:Name><q1:Member><SID {Types}>S-1-5-32-544</SID><Name {Types}>BUILTIN\\Administrators</Name></q1:Member><q1:Member><Name {Types}>CORP\\yedek</Name></q1:Member>"),
                Setting("SecurityOptions", domain, 1, "<q1:KeyName>MACHINE\\System\\X</q1:KeyName><q1:SettingNumber>1</q1:SettingNumber><q1:Display><q1:Name>Accounts: Limit blank passwords</q1:Name><q1:Units /><q1:DisplayBoolean>true</q1:DisplayBoolean></q1:Display>")));
        var user = Report("UserResults", Gpo(domain, "Default Domain Policy", Link("corp.example", 1, 1)) +
            Extension("Drive Maps", "DriveMaps", "<q1:DriveMapSettings clsid=\"{8}\">" + Setting("Drive", domain, 1, "<q1:GPOSettingOrder>1</q1:GPOSettingOrder><q1:Properties action=\"U\" path=\"\\\\srv\\ortak\" letter=\"S\" /><q1:Filters />").Replace("<q1:Drive>", "<q1:Drive name=\"S:\" clsid=\"{8}\">") + "</q1:DriveMapSettings>"));

        var policies = TargetLists.ComputerPolicies.Parse(Answer(Part("", computer)));
        ListRow Row(Listing from, string name, bool hidden = false) => from.Rows.Single(r => (string?)r[0] == name && r.Hidden == hidden);
        int At(TargetList list, string key) => Array.FindIndex(list.Columns, c => c.Key == key);
        object? Cell(string name, string key, bool hidden = false) => Row(policies, name, hidden)[At(TargetLists.ComputerPolicies, key)];
        check("policies: one row for each setting", policies.Machine == "PC-07" && policies.Rows.Length == 6 && policies.Rows.All(r => r.Cells.Length == TargetLists.ComputerPolicies.Columns.Length));
        const string updates = "Configure Automatic Updates";
        check("a policy with its state, object and category", Equals(Cell(updates, "PolicyState"), new Word("StateEnabled")) && (string?)Cell(updates, "PolicyObject") == "Masaüstü ayarları" &&
            (string?)Cell(updates, "PolicyCategory") == "Windows Components/Windows Update" && (string?)Cell(updates, "Description") == "Specifies whether." && Equals(Cell(updates, "Precedence"), 1m));
        check("the fields of a policy", (string?)Cell(updates, "PolicyValue") == "Configure automatic updating: 4 - Auto download; Install during maintenance: Disabled; Days: 7; Sites: a: 1; b: 2");
        check("an overruled policy is shown on request", Equals(Cell(updates, "PolicyState", hidden: true), new Word("StateDisabled")) && Equals(Cell(updates, "Precedence", hidden: true), 2m));
        check("a registry value without a policy name", (string?)Cell("Example", "PolicyValue") == "text" && (string?)Cell("Example", "PolicyCategory") == @"Software\Policies\BerAdmin");
        check("security settings", (string?)Cell("MinimumPasswordLength", "PolicyCategory") == "Account: Password" && (string?)Cell("SeBackupPrivilege", "PolicyValue") == @"BUILTIN\Administrators; CORP\yedek" &&
            (string?)Cell("Accounts: Limit blank passwords", "PolicyValue") == "true");
        check("the length of a password is a value", (string?)Cell("MinimumPasswordLength", "PolicyValue") == "12");

        var people = TargetLists.UserPolicies.Parse(Answer(Part(@"CORP\ayse", user), Part(@"CORP\ali", "", "Access Denied.")));
        check("user policies name the person", people.Rows is [var drive] && (string?)drive[At(TargetLists.UserPolicies, "Account")] == @"CORP\ayse" && (string?)drive[0] == "S:" &&
            ((string)drive[2]!).Contains(@"path: \\srv\ortak") && drive.Cells.Length == TargetLists.UserPolicies.Columns.Length);

        var objects = TargetLists.PolicyObjects.Parse(Answer(Part("", computer), Part(@"CORP\ayse", user)));
        string Result(string name) => ((Word)objects.Rows.First(r => (string?)r[0] == name)[2]!).Key;
        check("every object says what became of it", objects.Rows.Length == 8 && objects.Rows.All(r => r.Cells.Length == TargetLists.PolicyObjects.Columns.Length) &&
            Result("Default Domain Policy") == "GpoApplied" && Result("Yalnız sunucular") == "GpoFiltered" && Result("Reddedilen") == "GpoDenied" && Result("Boş") == "GpoEmpty" &&
            Result("Kapalı bağlantı") == "GpoLinkDisabled" && Result("Kapalı") == "GpoDisabled");
        check("objects in the order in which they were applied", (string?)objects.Rows[0][0] == "Default Domain Policy" && (string?)objects.Rows[1][0] == "Masaüstü ayarları" && Equals(objects.Rows[0][1], new Word("ScopeComputer")) &&
            objects.Rows.Any(r => (r[1] as string) == @"CORP\ayse"));
        check("every column of every kind can be sorted", new[] { policies.Rows, objects.Rows }.All(rows => rows.Length > 1 && Enumerable.Range(0, rows[0].Cells.Length).All(i => rows.Select(r => r.Sort[i]).Order().ToArray().Length == rows.Length)));
        check("link, filter and areas of an object", (string?)objects.Rows[0][3] == "corp.example" && (string?)objects.Rows[0][5] == @"NT AUTHORITY\Authenticated Users" && (string?)objects.Rows[0][6] == "Registry, Security" &&
            Equals(objects.Rows[1][At(TargetLists.PolicyObjects, "LinkEnforced")], new Word("AnswerYes")));

        string[][] records = [
            ["class=RSOP_GPO", "path=RSOP_GPO.id=\"LocalGPO\"", "id=LocalGPO", "name=Local Group Policy", "enabled=True", "accessDenied=False", "filterAllowed=True", "version=131073"],
            ["class=RSOP_GPO", "path=RSOP_GPO.id=\"Other\"", "id=Other", "name=Other", "enabled=True", "accessDenied=True", "filterAllowed=True", "version=3"],
            ["class=RSOP_GPLink", "path=x", "GPO=RSOP_GPO.id=\"LocalGPO\"", "SOM=RSOP_SOM.id=\"Local\",reason=1", "appliedOrder=1", "linkOrder=1", "enabled=True", "noOverride=False"],
            ["class=RSOP_RegistryPolicySetting", "path=x", "GPOID=LocalGPO", "name=NoAutoUpdate", "precedence=1", @"registryKey=Software\Policies\Microsoft\Windows\WindowsUpdate\AU", "value=1,0,0,0", "valueName=NoAutoUpdate", "valueType=4"],
            ["class=RSOP_RegistryPolicySetting", "path=x", "GPOID=LocalGPO", "precedence=1", @"registryKey=Software\Policies\Microsoft\Windows\WindowsUpdate\AU", "valueName=", "valueType=0"],
            ["class=RSOP_RegistryPolicySetting", "path=x", "GPOID=LocalGPO", "precedence=1", "registryKey=K", "value=116,0,61,0,120,0,0,0", "valueName=Text", "valueType=1"],
            ["class=RSOP_SecuritySettingNumeric", "path=x", "GPOID=LocalGPO", "precedence=1", "KeyName=MinimumPasswordAge", "Setting=2", "Status=1"] ];
        var refusedJson = Answer(Part("", "", "ERROR: Access Denied.", records));
        var read = TargetLists.ComputerPolicies.Parse(refusedJson);
        check("Windows' own records take the place of a report", read.Rows.Length == 3 && read.Empty is null && Row(read, "NoAutoUpdate")[2] is "1" && Row(read, "Text")[2] is "t=x" &&
            Row(read, "NoAutoUpdate")[3] is "Local Group Policy" && Row(read, "MinimumPasswordAge")[2] is string age && age.Contains("Setting: 2"));
        check("objects out of the records", TargetLists.PolicyObjects.Parse(refusedJson).Rows is [var local, var other] && Equals(local[2], new Word("GpoApplied")) && local[3] is "Local" && Equals(other[2], new Word("GpoDenied")) &&
            local[At(TargetLists.PolicyObjects, "VersionDomain")] is "1");
        ListRow[] Recorded(string account, params string[][] values) => TargetLists.PolicyObjects.Parse(Answer(Part(account, "", "ERROR: Access Denied.", values))).Rows;
        check("a user has the other half of the version", Recorded(@"CORP\ali", records[0], records[2]) is [var mine] && mine[At(TargetLists.PolicyObjects, "VersionDomain")] is "2" && Equals(mine[2], new Word("GpoApplied")));
        check("an object that has nothing for computers is empty there", Recorded("", ["class=RSOP_GPO", "path=RSOP_GPO.id=\"U\"", "id=U", "name=Users only", "enabled=True", "accessDenied=False", "filterAllowed=True", "version=131072"],
            ["class=RSOP_GPLink", "path=x", "GPO=RSOP_GPO.id=\"U\"", "SOM=RSOP_SOM.id=\"corp\",reason=1", "appliedOrder=0", "linkOrder=1", "enabled=True", "noOverride=False"]) is [var nothing] && Equals(nothing[2], new Word("GpoEmpty")));

        var templates = Directory.CreateTempSubdirectory("beradmin-admx-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(templates, "tr-TR"));
            File.WriteAllText(Path.Combine(templates, "Windows.admx"), """<policyDefinitions xmlns="http://schemas.microsoft.com/GroupPolicy/2006/07/PolicyDefinitions"><policyNamespaces><target prefix="windows" namespace="Microsoft.Policies.Windows"/></policyNamespaces><supportedOn><definitions><definition name="Win10" displayName="$(string.Win10)"/></definitions></supportedOn><categories><category name="WindowsComponents" displayName="$(string.WindowsComponents)"/></categories></policyDefinitions>""");
            File.WriteAllText(Path.Combine(templates, "tr-TR", "Windows.adml"), """<policyDefinitionResources><resources><stringTable><string id="WindowsComponents">Windows Bileşenleri</string><string id="Win10">En az Windows 10</string></stringTable></resources></policyDefinitionResources>""");
            File.WriteAllText(Path.Combine(templates, "WindowsUpdate.admx"), """<policyDefinitions><policyNamespaces><target prefix="wu" namespace="Microsoft.Policies.WindowsUpdate"/><using prefix="windows" namespace="Microsoft.Policies.Windows"/></policyNamespaces><categories><category name="Update" displayName="$(string.Update)"><parentCategory ref="windows:WindowsComponents"/></category></categories><policies><policy name="User" class="User" displayName="$(string.Wrong)" key="Software\Policies\Microsoft\Windows\WindowsUpdate\AU" valueName="NoAutoUpdate"/><policy name="AU" class="Machine" displayName="$(string.AU)" explainText="$(string.AUHelp)" key="Software\Policies\Microsoft\Windows\WindowsUpdate\AU" valueName="NoAutoUpdate"><parentCategory ref="Update"/><supportedOn ref="windows:Win10"/><enabledValue><decimal value="0"/></enabledValue><disabledValue><decimal value="1"/></disabledValue><elements><enum id="Mode" valueName="AUOptions"/><list id="Sites" key="Software\Sites"/></elements></policy></policies></policyDefinitions>""");
            File.WriteAllText(Path.Combine(templates, "tr-TR", "WindowsUpdate.adml"), """<policyDefinitionResources><resources><stringTable><string id="Update">Windows Update</string><string id="AU">Otomatik Güncelleştirmeleri Yapılandır</string><string id="AUHelp">Açıklama</string></stringTable></resources></policyDefinitionResources>""");
            File.WriteAllText(Path.Combine(templates, "Damaged.admx"), "<policyDefinitions>");
            PolicyReport.Names = () => PolicyNames.Load(templates, "tr-TR");
            static string[] Registry(string key, string name, int value) => ["class=RSOP_RegistryPolicySetting", "path=x", "GPOID=LocalGPO", "precedence=1", "registryKey=" + key, $"value={value},0,0,0", "valueName=" + name, "valueType=4"];
            const string key = @"Software\Policies\Microsoft\Windows\WindowsUpdate\AU";
            Listing Named(params string[][] values) => TargetLists.ComputerPolicies.Parse(Answer(Part("", "", "ERROR: Access Denied.", [.. records[..3], .. values])));
            check("a registry value gets the name of its policy", Named(Registry(key, "NoAutoUpdate", 1), Registry("K", "Other", 5)).Rows is [var plain, var policy] && plain[0] is "Other" && plain[2] is "5" &&
                policy[0] is "Otomatik Güncelleştirmeleri Yapılandır" && Equals(policy[1], new Word("StateDisabled")) && policy[2] is "" && policy[4] is "Windows Bileşenleri/Windows Update" && policy[7] is "Açıklama" && policy[8] is "En az Windows 10");
            check("the fields of a policy become one row", Named(Registry(key, "AUOptions", 4), Registry(key, "NoAutoUpdate", 0), Registry(@"Software\Sites", "a", 2)).Rows is [var one] &&
                Equals(one[1], new Word("StateEnabled")) && one[2] is "AUOptions: 4; a: 2");
            check("templates that are not there change nothing", PolicyNames.Load(Path.Combine(templates, "missing")).Count == 0);
        }
        finally { PolicyReport.Names = null; Directory.Delete(templates, recursive: true); }

        check("nothing found says why", TargetLists.ComputerPolicies.Parse(Answer(Part("", "", "ERROR: Access Denied."))) is { Rows.Length: 0, Empty: "PoliciesNone", Said: "ERROR: Access Denied." });
        check("nobody is signed in", TargetLists.UserPolicies.Parse(Answer()) is { Rows.Length: 0, Empty: "PoliciesNobody" });
        var good = Answer(Part("", computer));
        foreach (var (name, text) in new[] { ("cut", good[..^9]), ("empty", ""), ("without a machine", good.Replace("PC-07", "")), ("with a damaged report", good.Replace("H4sI", "H4sJ")), ("with a report that is no XML", Answer(Part("", "<Rsop>"))) })
        {
            var refused = false;
            try { TargetLists.ComputerPolicies.Parse(text); } catch (FormatException) { refused = true; }
            check("policy report refused: " + name, refused);
        }
    }
}
