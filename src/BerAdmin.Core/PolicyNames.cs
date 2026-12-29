using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace BerAdmin.Core;

/// <summary>
/// The names behind registry policies, out of the administrative templates that every Windows brings along
/// (Windows\PolicyDefinitions). Used where the target hands over registry values only.
/// </summary>
public sealed class PolicyNames
{
    /// <param name="Value">The value that says whether the policy is on; empty when only its fields have values.</param>
    private sealed record Policy(string Class, string Key, string Value, string Name, string Category, string Explanation, string Supported, string On, string Off);
    /// <param name="Label">Null for the policy's own value, otherwise the field that holds it.</param>
    private sealed record Place(Policy Policy, string? Label, bool IsOwn);

    private readonly Dictionary<string, List<Place>> places = new(StringComparer.OrdinalIgnoreCase);
    public int Count { get; private set; }

    private static string At(string key, string value) => key.Trim('\\') + '\n' + value;

    /// <param name="languages">The wanted ones first, such as "tr-TR"; what is not there is skipped.</param>
    public static PolicyNames Load(string folder, params string[] languages)
    {
        var names = new PolicyNames();
        if (!Directory.Exists(folder)) return names;
        var files = new List<(XElement Root, string Prefix, Dictionary<string, string> Texts)>();
        foreach (var file in Directory.EnumerateFiles(folder, "*.admx"))
            if (Open(file) is { } root && All(root, "policyNamespaces").Elements().FirstOrDefault(e => e.Name.LocalName == "target") is { } target)
                files.Add((root, Attribute(target, "namespace"), Texts(folder, Path.GetFileNameWithoutExtension(file), languages)));

        // "windows:WindowsComponents" names a category of another file by the prefix that this file has chosen for it.
        static string Full(XElement root, string own, string reference)
        {
            var parts = reference.Split(':', 2);
            if (parts.Length == 1) return own + ":" + reference;
            var space = All(root, "policyNamespaces").Elements().FirstOrDefault(e => Attribute(e, "prefix") == parts[0]);
            return (space is null ? own : Attribute(space, "namespace")) + ":" + parts[1];
        }
        var categories = new Dictionary<string, (string Name, string Parent)>(StringComparer.OrdinalIgnoreCase);
        var systems = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (root, own, texts) in files)
        {
            foreach (var category in All(root, "categories").Elements())
                categories.TryAdd(own + ":" + Attribute(category, "name"), (Text(texts, Attribute(category, "displayName")),
                    All(category, "parentCategory").Select(p => Full(root, own, Attribute(p, "ref"))).FirstOrDefault() ?? ""));
            foreach (var system in All(root, "supportedOn").Elements().Where(e => e.Name.LocalName == "definitions").Elements())
                systems.TryAdd(own + ":" + Attribute(system, "name"), Text(texts, Attribute(system, "displayName")));
        }
        string Trail(string id)
        {
            var trail = new List<string>();
            for (var next = id; trail.Count < 12 && categories.TryGetValue(next, out var category); next = category.Parent) trail.Insert(0, category.Name);
            return string.Join("/", trail);
        }

        foreach (var (root, own, texts) in files)
            foreach (var entry in All(root, "policies").Elements())
            {
                var key = Attribute(entry, "key");
                var policy = new Policy(Attribute(entry, "class"), key, Attribute(entry, "valueName"), Text(texts, Attribute(entry, "displayName")),
                    All(entry, "parentCategory").Select(p => Trail(Full(root, own, Attribute(p, "ref")))).FirstOrDefault() ?? "", Text(texts, Attribute(entry, "explainText")),
                    All(entry, "supportedOn").Select(s => systems.GetValueOrDefault(Full(root, own, Attribute(s, "ref")), "")).FirstOrDefault() ?? "",
                    Fixed(entry, "enabledValue") ?? "1", Fixed(entry, "disabledValue") ?? "0");
                names.Count++;
                if (policy.Value.Length > 0) names.Add(key, policy.Value, new(policy, null, true));
                foreach (var field in All(entry, "elements").Elements())
                {
                    var place = Attribute(field, "key") is { Length: > 0 } other ? other : key;
                    // A list has as many values as somebody has entered, under names of its own.
                    names.Add(place, field.Name.LocalName == "list" ? "*" : Attribute(field, "valueName"), new(policy, Attribute(field, "valueName") is { Length: > 0 } value ? value : Attribute(field, "id"), false));
                }
            }
        return names;
    }

    private void Add(string key, string value, Place place)
    {
        if (!places.TryGetValue(At(key, value), out var list)) places[At(key, value)] = list = [];
        list.Add(place);
    }

    private static XElement? Open(string file)
    {
        try
        {
            using var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            return XElement.Load(reader);
        }
        // One damaged template only costs its own names.
        catch (Exception e) when (e is XmlException or IOException or UnauthorizedAccessException) { return null; }
    }

    private static Dictionary<string, string> Texts(string folder, string name, string[] languages)
    {
        var file = languages.Append(CultureInfo.CurrentUICulture.Name).Append("en-US").Select(l => Path.Combine(folder, l, name + ".adml")).FirstOrDefault(File.Exists)
            ?? Directory.EnumerateDirectories(folder).Select(d => Path.Combine(d, name + ".adml")).FirstOrDefault(File.Exists);
        var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (file is not null && Open(file) is { } root)
            foreach (var text in root.Descendants().Where(e => e.Name.LocalName == "string")) texts.TryAdd(Attribute(text, "id"), text.Value.Trim());
        return texts;
    }

    private static string Text(Dictionary<string, string> texts, string reference) =>
        Regex.Match(reference, @"^\$\(string\.(.+)\)$") is { Success: true } found ? texts.GetValueOrDefault(found.Groups[1].Value, found.Groups[1].Value) : reference;

    private static IEnumerable<XElement> All(XElement from, string name) => from.Elements().Where(e => e.Name.LocalName == name);
    private static string Attribute(XElement from, string name) => (string?)from.Attribute(name) ?? "";
    private static string? Fixed(XElement policy, string name) => All(policy, name).Elements().FirstOrDefault() is not { } value ? null
        : value.Name.LocalName == "delete" ? "" : Attribute(value, "value") is { Length: > 0 } number ? number : value.Value.Trim();

    /// <summary>
    /// Turns registry values into the policies that set them, one for each policy and object. What no template knows stays
    /// a registry value.
    /// </summary>
    /// <param name="user">The values come from a person's policies, not from the computer's.</param>
    internal PolicySetting[] Name(PolicySetting[] settings, bool user)
    {
        var named = new Dictionary<(Policy, string, int), (PolicySetting Setting, List<string> Fields)>();
        var result = new List<object>();
        foreach (var setting in settings)
        {
            var other = user ? "Machine" : "User";
            var found = setting.Key.Length == 0 ? null : (places.GetValueOrDefault(At(setting.Key, setting.Name)) ?? places.GetValueOrDefault(At(setting.Key, "*")))?.FirstOrDefault(p => !p.Policy.Class.Equals(other, StringComparison.OrdinalIgnoreCase));
            if (found is null) { result.Add(setting); continue; }
            var policy = found.Policy;
            var id = (policy, setting.ObjectId, setting.Precedence);
            if (!named.TryGetValue(id, out var entry))
            {
                // Fields are only written while the policy is on.
                entry = (setting with { Name = policy.Name, State = "Enabled", Category = policy.Category.Length > 0 ? policy.Category : setting.Category, Explanation = policy.Explanation, Supported = policy.Supported }, []);
                result.Add(id);
            }
            if (found.IsOwn)
            {
                if (setting.Value == policy.Off && policy.Off != policy.On) entry = (entry.Setting with { State = "Disabled" }, entry.Fields);
                else if (setting.Value != policy.On) entry.Fields.Add(setting.Name + ": " + setting.Value);
            }
            else entry.Fields.Add((setting.Name.Length > 0 ? setting.Name : found.Label) + ": " + setting.Value);
            named[id] = entry;
        }
        return result.Select(r => r is (Policy policy, string gpo, int precedence) ? named[(policy, gpo, precedence)] is var (setting, fields) ? setting with { Value = string.Join("; ", fields) } : null! : (PolicySetting)r).ToArray();
    }
}
