using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace BerAdmin.Core;

/// <summary>One policy that Group Policy has set.</summary>
/// <param name="State">Enabled, Disabled, or empty where the setting has a value only.</param>
/// <param name="Precedence">1 is in force; a higher number was overruled by another object.</param>
public sealed record PolicySetting(string Name, string State, string Value, string ObjectId, string Category, string Area, int Precedence,
    string Explanation, string Supported, string Key);

/// <summary>One place where an object is linked, and what became of it.</summary>
/// <param name="Result">The key of the outcome: applied, or why not.</param>
public sealed record PolicyObject(string Id, string Name, string Domain, string Result, string Link, int Order, int LinkOrder, bool Enforced,
    string SecurityFilter, string WmiFilter, string Areas, string VersionDomain, string VersionShare);

/// <param name="Account">Empty for the computer itself.</param>
/// <param name="Said">What Windows said instead of a report.</param>
public sealed record PolicyScope(string Account, PolicySetting[] Settings, PolicyObject[] Objects, string Said);

/// <summary>
/// What Group Policy does on the target, for the computer and for the people who are signed in there. Windows' own gpresult
/// writes the report, because it knows the names of the policies. Where it refuses, the same results are read from the place
/// in which Windows records them; they carry registry values only, which <see cref="PolicyNames"/> puts back into words.
/// </summary>
public sealed record PolicyReport(string Machine, PolicyScope[] Scopes)
{
    internal static string Body(bool computer, bool users) => Regex.Replace("""
        $ErrorActionPreference = 'Stop';
        $reports = New-Object System.Collections.ArrayList;
        function Dump($space, $class) {
            foreach ($item in Get-WmiObject -Namespace $space -Class $class -ErrorAction SilentlyContinue) {
                ,[object[]]@(@('class=' + $item.__CLASS; 'path=' + $item.__RELPATH) + @($item.Properties | Where-Object { $_.Value -ne $null } | ForEach-Object { $_.Name + '=' + ($_.Value -join ',') }))
            }
        };
        function Report($scope, $user, $space) {
            $file = $env:SystemRoot + '\Temp\BerAdmin-' + [Guid]::NewGuid().ToString('N') + '.xml';
            $ask = @('/scope', $scope) + @(if ($user) { '/user', $user }) + @('/x', $file, '/f');
            $xml = ''; $found = @(); $ErrorActionPreference = 'Continue';
            $said = (@(& ([Environment]::SystemDirectory + '\gpresult.exe') $ask 2>&1 | ForEach-Object { [string]$_ }) -join ' ').Trim();
            $global:LASTEXITCODE = 0;
            if ([IO.File]::Exists($file)) {
                $said = ''; $bytes = [IO.File]::ReadAllBytes($file); [IO.File]::Delete($file);
                $packed = New-Object IO.MemoryStream; $zip = New-Object IO.Compression.GZipStream($packed, [IO.Compression.CompressionMode]::Compress);
                $zip.Write($bytes, 0, $bytes.Length); $zip.Dispose(); $xml = [Convert]::ToBase64String($packed.ToArray())
            } else { $found = @('RSOP_GPO', 'RSOP_GPLink', 'RSOP_PolicySetting' | ForEach-Object { Dump $space $_ }) };
            [void]$reports.Add(@{ Account = $user; Xml = $xml; Said = $said; Found = [object[]]$found })
        };

        """ + (computer ? "Report 'computer' '' 'root/rsop/computer';\n" : "") + (users ? """
            $known = @(Get-WmiObject -Namespace root/rsop/user -Class __NAMESPACE | ForEach-Object { $_.Name });
            $people = @(Get-WmiObject Win32_UserProfile | Where-Object { !$_.Special -and $known -contains $_.SID.Replace('-', '_') });
            $here = @($people | Where-Object { $_.Loaded });
            if (!$here) { $here = @($people | Sort-Object LastUseTime -Descending | Select-Object -First 3) };
            foreach ($person in $here) {
                $name = try { ([Security.Principal.SecurityIdentifier]$person.SID).Translate([Security.Principal.NTAccount]).Value } catch { $person.SID };
                Report 'user' $name ('root/rsop/user/' + $person.SID.Replace('-', '_'))
            };

            """ : "") + """
        ConvertTo-Json -Compress -Depth 6 -InputObject @{ Machine = [Environment]::MachineName; Reports = [object[]]$reports.ToArray() }
        """, @"\s*\n\s*", " ").Trim();

    /// <summary>Set by the app, which knows where this computer keeps its templates and in which language to read them.</summary>
    public static Func<PolicyNames>? Names { get; set; }

    private sealed record Part(string? Account, string Xml, string Said, string?[]?[] Found);
    private sealed record Answer(string Machine, Part[] Reports);

    public static PolicyReport Parse(string json)
    {
        try
        {
            var answer = JsonSerializer.Deserialize<Answer>(json, JsonSerializerOptions.Strict);
            if (answer is null || string.IsNullOrWhiteSpace(answer.Machine) || answer.Reports is null || answer.Reports.Any(p => p is null || p.Xml is null || p.Found is null))
                throw new FormatException("Incomplete policy report.");
            return new(answer.Machine, answer.Reports.Select(p =>
            {
                var user = !string.IsNullOrEmpty(p.Account);
                var (settings, objects) = p.Xml.Length > 0 ? FromReport(Unpack(p.Xml)) : FromRecords(p.Found, user);
                // The report has the names of the policies; the records only have the registry values behind them.
                if (p.Xml.Length == 0 && settings.Length > 0 && Names?.Invoke() is { } names) settings = names.Name(settings, user);
                // A refusal matters only where nothing was found another way.
                return new PolicyScope(p.Account ?? "", settings, objects, settings.Length + objects.Length > 0 ? "" : p.Said ?? "");
            }).ToArray());
        }
        catch (Exception e) when (e is JsonException or XmlException or InvalidDataException) { throw new FormatException("Invalid policy report.", e); }
    }

    private static XElement Unpack(string packed)
    {
        using var zip = new GZipStream(new MemoryStream(Convert.FromBase64String(packed)), CompressionMode.Decompress);
        using var reader = XmlReader.Create(zip, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XElement.Load(reader);
    }

    // The report puts each kind of setting into a namespace of its own; the plain names are the same everywhere.
    private static IEnumerable<XElement> All(XElement? from, string name) => from?.Elements().Where(e => e.Name.LocalName == name) ?? [];
    private static XElement? One(XElement? from, params string[] path) => path.Aggregate(from, (at, name) => All(at, name).FirstOrDefault());
    private static string Text(XElement? from, params string[] path) => One(from, path)?.Value.Trim() ?? "";
    private static bool Yes(XElement? from, string name, bool otherwise) => bool.TryParse(Text(from, name), out var value) ? value : otherwise;
    private static int Number(string text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : 0;

    private static (PolicySetting[], PolicyObject[]) FromReport(XElement report)
    {
        var results = report.Elements().Where(e => e.Name.LocalName is "ComputerResults" or "UserResults").ToArray();
        return (results.SelectMany(Settings).ToArray(), results.SelectMany(r => All(r, "GPO")).SelectMany(Links).ToArray());
    }

    private static IEnumerable<PolicyObject> Links(XElement gpo)
    {
        string share = Text(gpo, "VersionSysvol"), domain = Text(gpo, "VersionDirectory");
        var links = All(gpo, "Link").ToArray();
        foreach (var link in links.Length > 0 ? links : [new XElement("Link")])
        {
            var order = Number(Text(link, "AppliedOrder"));
            var result = !Yes(gpo, "Enabled", true) ? "GpoDisabled" : !Yes(link, "Enabled", true) ? "GpoLinkDisabled"
                : Yes(gpo, "AccessDenied", false) ? "GpoDenied" : !Yes(gpo, "FilterAllowed", true) ? "GpoFiltered"
                : domain is "0" && share is "0" ? "GpoEmpty" : !Yes(gpo, "IsValid", true) ? "GpoUnreadable" : order > 0 ? "GpoApplied" : "GpoSkipped";
            yield return new(Text(gpo, "Path", "Identifier"), Text(gpo, "Name"), Text(gpo, "Path", "Domain"), result, Text(link, "SOMPath"), order,
                Number(Text(link, "LinkOrder")), Yes(link, "NoOverride", false), string.Join(", ", All(gpo, "SecurityFilter").Select(f => f.Value.Trim())),
                Text(gpo, "FilterName") is { Length: > 0 } name ? name : Text(gpo, "FilterID"),
                string.Join(", ", All(gpo, "ExtensionName").Select(e => e.Value.Trim())), domain, share);
        }
    }

    private static readonly string[] Naming =
        ["Name", "KeyName", "SystemAccessPolicyName", "SubcategoryName", "GroupName", "Path", "KeyPath", "Command", "Description", "Id", "Identifier"];
    private static readonly string[] Aside =
        ["GPO", "Precedence", "State", "Explain", "Supported", "Category", "Display", "GPOSettingOrder", "Filters", "Type", "SubcategoryGuid", "AdmSetting"];

    private static IEnumerable<PolicySetting> Settings(XElement results)
    {
        foreach (var data in All(results, "ExtensionData"))
            foreach (var setting in data.Descendants().Where(e => All(e, "GPO").Any()))
            {
                var kind = setting.Name.LocalName;
                // A key that another entry fills with values says nothing by itself.
                if (kind == "RegistrySetting" && One(setting, "Value") is null) continue;
                var (name, state, value) = Read(setting);
                var category = Text(setting, "Category") is { Length: > 0 } path ? path : kind == "RegistrySetting" ? Text(setting, "KeyPath")
                    : Text(setting, "Type") is { Length: > 0 } type ? Words(kind) + ": " + type : Words(kind);
                yield return new(name, state, value, Text(setting, "GPO", "Identifier"), category, Text(data, "Name"),
                    Math.Max(1, Number(Text(setting, "Precedence"))), Text(setting, "Explain"), Text(setting, "Supported"),
                    Text(setting, "KeyPath") is { Length: > 0 } key ? key : Text(setting, "KeyName"));
            }
    }

    private static (string Name, string State, string Value) Read(XElement setting)
    {
        if (One(setting, "Value") is { } stored && setting.Name.LocalName == "RegistrySetting")
            return (Text(stored, "Name") is { Length: > 0 } value ? value : "(Default)", "", Flat(stored.Elements().Where(e => e.Name.LocalName != "Name")));
        // Security options have a readable name and value beside the raw ones.
        if (One(setting, "Display") is { } display && Text(display, "Name") is { Length: > 0 } readable)
            return (readable, "", Flat(display.Elements().Where(e => e.Name.LocalName is not ("Name" or "Units"))) + (Text(display, "Units") is { Length: > 0 } unit ? " " + unit : ""));

        var naming = Naming.Select(n => One(setting, n)).FirstOrDefault(e => e is not null && e.Value.Trim().Length > 0);
        var name = naming is null ? (string?)setting.Attribute("name") ?? Words(setting.Name.LocalName) : One(naming, "Name")?.Value.Trim() ?? naming.Value.Trim();
        return (name, Text(setting, "State"), Flat(setting.Elements().Where(e => e != naming && !Aside.Contains(e.Name.LocalName))));
    }

    /// <summary>What a setting holds, in one line: "Name: value; ...".</summary>
    private static string Flat(IEnumerable<XElement> elements) => string.Join("; ", elements.Select(element =>
    {
        // An explanation between the fields of a policy, not a value.
        if (element.Name.LocalName == "Text") return "";
        // Preferences keep their values in attributes.
        var attributes = element.Attributes().Where(a => !a.IsNamespaceDeclaration && a.Name.Namespace == XNamespace.None && a.Value.Length > 0).Select(a => a.Name.LocalName + ": " + a.Value);
        if (!element.HasElements)
            return string.Join("; ", attributes.Append(element.Value.Trim().Length == 0 ? "" : element.Name.LocalName is "Value" or "String" or "Number" or "Data" or "Element" or "SettingValue" or "SettingNumber" or "SettingBoolean" or "SettingString" or "DisplayString" or "DisplayNumber" or "DisplayBoolean"
                ? element.Value.Trim() : Words(element.Name.LocalName) + ": " + element.Value.Trim()).Where(t => t.Length > 0));
        var label = Text(element, "Name").TrimEnd(':', ' ');
        var rest = element.Elements().Where(e => e.Name.LocalName is not ("Name" or "SID" or "State" or "ExplicitValue" or "Additive")).ToArray();
        // A drop-down list keeps the chosen entry one level down, a check box only its state, an account its name.
        var value = Flat(rest) is { Length: > 0 } inner ? inner : Text(element, "State");
        return string.Join("; ", attributes.Append(label.Length == 0 ? value : value.Length == 0 ? label : label + ": " + value).Where(t => t.Length > 0));
    }).Where(t => t.Length > 0));

    /// <summary>"UserRightsAssignment" becomes "User Rights Assignment".</summary>
    private static string Words(string name) => Regex.Replace(name, "(?<=[a-z])(?=[A-Z])", " ");

    // ----- What Windows recorded itself, without gpresult.

    private static (PolicySetting[], PolicyObject[]) FromRecords(string?[]?[] found, bool user)
    {
        // One number counts the changes of both halves: the upper 16 bits for users, the lower ones for computers.
        string Version(string both) => uint.TryParse(both, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0xffff ? (user ? number >> 16 : number & 0xffff).ToString(CultureInfo.InvariantCulture) : both;
        var records = found.Select(values => (values ?? throw new FormatException("Invalid policy record.")).OfType<string>().Select(v => v.Split('=', 2))
            .Where(v => v.Length == 2).GroupBy(v => v[0], StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First()[1], StringComparer.OrdinalIgnoreCase)).ToArray();
        static string Get(Dictionary<string, string> record, string name) => record.GetValueOrDefault(name, "").Trim();
        static bool Is(Dictionary<string, string> record, string name, bool otherwise) => bool.TryParse(Get(record, name), out var value) ? value : otherwise;
        var links = records.Where(r => Get(r, "class") == "RSOP_GPLink").ToArray();

        var objects = records.Where(r => Get(r, "class") == "RSOP_GPO").SelectMany(gpo =>
        {
            // A link names its object by the path it has in Windows' own records.
            var path = Get(gpo, "path");
            var own = links.Where(l => path.Length > 0 && Get(l, "GPO").EndsWith(path, StringComparison.OrdinalIgnoreCase)).DefaultIfEmpty([]).ToArray();
            return own.Select(link =>
            {
                var order = Number(Get(link, "appliedOrder"));
                var result = !Is(gpo, "enabled", true) ? "GpoDisabled" : !Is(link, "enabled", true) ? "GpoLinkDisabled" : Is(gpo, "accessDenied", false) ? "GpoDenied"
                    : !Is(gpo, "filterAllowed", true) ? "GpoFiltered" : Get(gpo, "version") == "0" ? "GpoEmpty" : order > 0 || link.Count == 0 ? "GpoApplied" : Version(Get(gpo, "version")) == "0" ? "GpoEmpty" : "GpoSkipped";
                var place = Regex.Match(Get(link, "SOM"), "id=\"(.*?)\"").Groups[1].Value;
                return new PolicyObject(Get(gpo, "id"), Get(gpo, "name"), "", result, place, order, Number(Get(link, "linkOrder")), Is(link, "noOverride", false), "",
                    Get(gpo, "filterId"), "", Version(Get(gpo, "version")), "");
            });
        }).ToArray();

        var settings = records.Where(r => Get(r, "class") is not ("RSOP_GPLink" or "RSOP_GPO"))
            // Every key that was touched has a record of its own without a value.
            .Where(r => Get(r, "class") != "RSOP_RegistryPolicySetting" || Get(r, "valueName").Length > 0)
            .Select(r =>
            {
                var registry = Get(r, "class") == "RSOP_RegistryPolicySetting";
                var value = registry ? Decode(Get(r, "value"), Number(Get(r, "valueType"))) : string.Join("; ", r
                    .Where(p => p.Key.ToLowerInvariant() is not ("class" or "path" or "id" or "name" or "gpoid" or "somid" or "precedence" or "creationtime" or "valuetype" or "keyname") && p.Value.Length > 0)
                    .Select(p => p.Key + ": " + p.Value));
                var name = new[] { registry ? "valueName" : "keyName", "userRight", "service", "category", "name", "id" }.Select(n => Get(r, n)).FirstOrDefault(n => n.Length > 0) ?? "";
                return new PolicySetting(name, "", value, Get(r, "GPOID"), registry ? Get(r, "registryKey") : Words(Get(r, "class").Replace("RSOP_", "")), registry ? "Registry" : "",
                    Math.Max(1, Number(Get(r, "precedence"))), "", "", Get(r, "registryKey"));
            }).ToArray();
        return (settings, objects);
    }

    /// <summary>The registry's own bytes: a text, a number or a list of texts.</summary>
    private static string Decode(string value, int type)
    {
        byte[] bytes;
        try { bytes = value.Length == 0 ? [] : value.Split(',').Select(byte.Parse).ToArray(); }
        catch (Exception e) when (e is FormatException or OverflowException) { return value; }
        return type switch
        {
            1 or 2 => Encoding.Unicode.GetString(bytes).TrimEnd('\0'),
            7 => string.Join(", ", Encoding.Unicode.GetString(bytes).Split('\0', StringSplitOptions.RemoveEmptyEntries)),
            4 when bytes.Length == 4 => BitConverter.ToUInt32(bytes).ToString(CultureInfo.InvariantCulture),
            11 when bytes.Length == 8 => BitConverter.ToUInt64(bytes).ToString(CultureInfo.InvariantCulture),
            _ => Convert.ToHexString(bytes)
        };
    }

    // ----- As lists.

    private static object? Word(string key) => key.Length == 0 ? "" : new Word(key);

    /// <summary>What is in force comes first; what another object overruled is shown on request.</summary>
    public Listing ToSettings(bool withAccount)
    {
        var rows = Scopes.SelectMany(scope =>
        {
            var names = scope.Objects.GroupBy(o => o.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase);
            return scope.Settings.OrderBy(s => s.Category, StringComparer.CurrentCultureIgnoreCase).ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(s => s.Precedence)
                .Select(s =>
                {
                    object? state = s.State.ToLowerInvariant() switch { "enabled" => new Word("StateEnabled"), "disabled" => new Word("StateDisabled"), _ => s.State };
                    object?[] first = [s.Name, state, s.Value, names.GetValueOrDefault(s.ObjectId, s.ObjectId)], last = [s.Category, s.Area, (decimal)s.Precedence, s.Explanation, s.Supported, s.Key, s.ObjectId];
                    return new ListRow(withAccount ? [.. first, scope.Account, .. last] : [.. first, .. last], s.Precedence > 1);
                });
        }).ToArray();
        return Answered(rows, withAccount ? "PoliciesNoneUser" : "PoliciesNone");
    }

    public Listing ToObjects() => Answered(Scopes.SelectMany(scope => scope.Objects.OrderBy(o => o.Result != "GpoApplied").ThenBy(o => o.Order).ThenBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase)
        .Select(o => new ListRow([o.Name.Length > 0 ? o.Name : o.Id, scope.Account.Length > 0 ? scope.Account : new Word("ScopeComputer"), new Word(o.Result), o.Link, o.Order > 0 ? (decimal)o.Order : null,
            o.SecurityFilter, o.Areas, o.Id, o.Domain, o.LinkOrder > 0 ? o.LinkOrder.ToString(CultureInfo.InvariantCulture) : "", Word(o.Enforced ? "AnswerYes" : "AnswerNo"), o.WmiFilter, o.VersionDomain, o.VersionShare]))).ToArray(), "PoliciesNoneObjects");

    private Listing Answered(ListRow[] rows, string none) => new(Machine, rows, rows.Length > 0 ? null : Scopes.Length == 0 ? "PoliciesNobody" : none,
        string.Join(" ", Scopes.Select(s => s.Said).Where(s => s.Length > 0).Distinct()));
}
