using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace BerAdmin.Core;

/// <summary>Windows' own numbers. Others exist; their data is shown as bytes and left alone.</summary>
public enum RegistryType { None = 0, Text = 1, ExpandText = 2, Binary = 3, Number = 4, NumberBigEndian = 5, Link = 6, Lines = 7, ResourceList = 8, FullResource = 9, ResourceRequirements = 10, LongNumber = 11 }

/// <summary>One value the way the registry keeps it.</summary>
/// <param name="Name">Empty for the default value of a key.</param>
public sealed record RegistryValue(string Name, RegistryType Type, byte[] Data)
{
    /// <summary>The types a person can write. The rest belongs to drivers.</summary>
    public static IReadOnlyList<RegistryType> Writable { get; } =
        [RegistryType.Text, RegistryType.ExpandText, RegistryType.Number, RegistryType.LongNumber, RegistryType.Lines, RegistryType.Binary];

    /// <summary>The names that every administrator knows.</summary>
    public static string TypeName(RegistryType type) => type switch
    {
        RegistryType.None => "REG_NONE", RegistryType.Text => "REG_SZ", RegistryType.ExpandText => "REG_EXPAND_SZ", RegistryType.Binary => "REG_BINARY",
        RegistryType.Number => "REG_DWORD", RegistryType.NumberBigEndian => "REG_DWORD_BIG_ENDIAN", RegistryType.Link => "REG_LINK", RegistryType.Lines => "REG_MULTI_SZ",
        RegistryType.ResourceList => "REG_RESOURCE_LIST", RegistryType.FullResource => "REG_FULL_RESOURCE_DESCRIPTOR",
        RegistryType.ResourceRequirements => "REG_RESOURCE_REQUIREMENTS_LIST", RegistryType.LongNumber => "REG_QWORD",
        _ => "0x" + ((int)type).ToString("x", CultureInfo.InvariantCulture)
    };

    /// <summary>For the list. A number in both ways of writing it, as Registry Editor does.</summary>
    public string Display => Type switch
    {
        RegistryType.Text or RegistryType.ExpandText or RegistryType.Link => Texts,
        RegistryType.Lines => string.Join(" ", Lines),
        RegistryType.Number when Data.Length == 4 => $"0x{Small:x8} ({Small})",
        RegistryType.NumberBigEndian when Data.Length == 4 => $"0x{BinaryPrimitives.ReadUInt32BigEndian(Data):x8} ({BinaryPrimitives.ReadUInt32BigEndian(Data)})",
        RegistryType.LongNumber when Data.Length == 8 => $"0x{Long:x} ({Long})",
        _ => Hex(Data, " ")
    };

    /// <summary>For the box in which a value is changed. <see cref="Parse"/> reads it back.</summary>
    public string Editable => Type switch
    {
        RegistryType.Text or RegistryType.ExpandText or RegistryType.Link => Texts,
        RegistryType.Lines => string.Join(Environment.NewLine, Lines),
        RegistryType.Number when Data.Length == 4 => Small.ToString(CultureInfo.InvariantCulture),
        RegistryType.LongNumber when Data.Length == 8 => Long.ToString(CultureInfo.InvariantCulture),
        _ => Hex(Data, " ")
    };

    private uint Small => BinaryPrimitives.ReadUInt32LittleEndian(Data);
    private ulong Long => BinaryPrimitives.ReadUInt64LittleEndian(Data);
    /// <summary>What comes behind the first end mark was never meant to be read.</summary>
    private string Texts => Decode() is var text && text.IndexOf('\0') is >= 0 and var end ? text[..end] : Decode();
    private string[] Lines
    {
        get
        {
            // An empty line ends the list, so none can be in the middle of it.
            var parts = Decode().Split('\0');
            return parts.TakeWhile(p => p.Length > 0).ToArray();
        }
    }

    private string Decode() => Encoding.Unicode.GetString(Data, 0, Data.Length & ~1);
    private static string Hex(byte[] data, string between) => string.Join(between, data.Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));

    /// <summary>Makes the bytes out of what somebody typed.</summary>
    /// <exception cref="FormatException">It is not a value of this type.</exception>
    public static byte[] Parse(RegistryType type, string typed)
    {
        switch (type)
        {
            case RegistryType.Text or RegistryType.ExpandText:
                return Encoding.Unicode.GetBytes(typed.ReplaceLineEndings("") + "\0");
            case RegistryType.Lines:
                var lines = typed.ReplaceLineEndings("\n").Split('\n').Where(l => l.Length > 0).ToArray();
                return Encoding.Unicode.GetBytes(string.Concat(lines.Select(l => l + "\0")) + "\0");
            case RegistryType.Number:
                var small = new byte[4];
                BinaryPrimitives.WriteUInt32LittleEndian(small, checked((uint)Number(typed, uint.MaxValue)));
                return small;
            case RegistryType.LongNumber:
                var large = new byte[8];
                BinaryPrimitives.WriteUInt64LittleEndian(large, Number(typed, ulong.MaxValue));
                return large;
            default:
                var digits = new string(typed.Where(c => !char.IsWhiteSpace(c) && c is not (',' or '-')).ToArray());
                try { return Convert.FromHexString(digits); }
                catch (FormatException e) { throw new FormatException("Not bytes.", e); }
        }
    }

    private static ulong Number(string typed, ulong most)
    {
        typed = typed.Trim();
        var hex = typed.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        return ulong.TryParse(hex ? typed[2..] : typed, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number <= most
            ? number : throw new FormatException("Not a number of this size.");
    }

    /// <summary>The lines of a .reg file, which Registry Editor can read back in.</summary>
    internal string Export()
    {
        var name = Name.Length == 0 ? "@" : "\"" + Escape(Name) + "\"";
        if (Type == RegistryType.Text && Encoding.Unicode.GetBytes(Texts + "\0").AsSpan().SequenceEqual(Data) && Texts.IndexOfAny(['\r', '\n']) < 0) return name + "=\"" + Escape(Texts) + "\"";
        if (Type == RegistryType.Number && Data.Length == 4) return name + "=dword:" + Small.ToString("x8", CultureInfo.InvariantCulture);
        var line = new StringBuilder(name).Append("=hex");
        if (Type != RegistryType.Binary) line.Append('(').Append(((int)Type).ToString("x", CultureInfo.InvariantCulture)).Append(')');
        line.Append(':');
        var width = line.Length;
        for (var i = 0; i < Data.Length; i++)
        {
            line.Append(Data[i].ToString("x2", CultureInfo.InvariantCulture));
            if (i == Data.Length - 1) break;
            line.Append(',');
            // Registry Editor breaks its lines before the eightieth letter.
            if ((width += 3) < 76) continue;
            line.Append("\\\r\n  ");
            width = 2;
        }
        return line.ToString();
    }

    private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("\"", "\\\"");
}

/// <summary>A key with everything in it, for a file.</summary>
public sealed record RegistryKeyContent(string Path, IReadOnlyList<RegistryValue> Values);

/// <summary>Paths of a target's registry, spelled the way Registry Editor does.</summary>
public static class RegistryPath
{
    /// <summary>What Windows opens on another computer. The rest are views of these two.</summary>
    public const string Machine = "HKEY_LOCAL_MACHINE", Users = "HKEY_USERS";
    public static IReadOnlyList<string> Roots { get; } = [Machine, Users];

    /// <summary>Reads what administrators type or paste, short forms and views included.</summary>
    /// <returns>Null when it names nothing that can be opened there.</returns>
    public static string? Parse(string typed)
    {
        var parts = typed.Trim().Trim('"').Replace("Registry::", "", StringComparison.OrdinalIgnoreCase).Split('\\', StringSplitOptions.RemoveEmptyEntries).ToList();
        // Registry Editor puts the word for this computer in front, in the language of Windows, or the name of another one.
        while (parts.Count > 0 && Root(parts[0]) is null && parts.Count > 1 && Root(parts[1]) is not null) parts.RemoveAt(0);
        if (parts.Count == 0 || Root(parts[0].TrimEnd(':')) is not { } root) return null;
        return string.Join('\\', new[] { root }.Concat(parts.Skip(1)));
    }

    private static string? Root(string name) => name.TrimEnd(':').ToUpperInvariant() switch
    {
        "HKLM" or Machine => Machine,
        "HKU" or Users => Users,
        "HKCR" or "HKEY_CLASSES_ROOT" => Machine + @"\SOFTWARE\Classes",
        "HKCC" or "HKEY_CURRENT_CONFIG" => Machine + @"\SYSTEM\CurrentControlSet\Hardware Profiles\Current",
        _ => null
    };

    public static (string Root, string Below) Split(string path) => path.IndexOf('\\') is >= 0 and var at ? (path[..at], path[(at + 1)..]) : (path, "");
    public static string Join(string path, string name) => path + "\\" + name;
    public static string? Parent(string path) => path.LastIndexOf('\\') is >= 0 and var at ? path[..at] : null;
    public static string Leaf(string path) => path[(path.LastIndexOf('\\') + 1)..];

    /// <summary>The names of keys take everything but a backslash, up to 255 letters.</summary>
    public static bool IsKeyName(string name) => name.Length is > 0 and <= 255 && !name.Contains('\\') && !name.Any(char.IsControl);

    /// <summary>
    /// Windows, a signed-in user or a whole branch of settings hangs on these. They are neither deleted nor renamed: that
    /// would not be a mistake one could take back.
    /// </summary>
    public static bool IsVital(string path)
    {
        var (root, below) = Split(path);
        if (below.Length == 0) return true;
        var parts = below.Split('\\');
        if (parts.Length == 1) return true;
        if (root == Users) return false;
        return (parts[0].ToUpperInvariant(), parts[1].ToUpperInvariant()) switch
        {
            ("SOFTWARE", "MICROSOFT" or "CLASSES" or "POLICIES" or "WOW6432NODE") => parts.Length == 2 || parts[2].ToUpperInvariant() is "WINDOWS" or "WINDOWS NT" &&
                (parts.Length == 3 || parts.Length == 4 && parts[3].Equals("CurrentVersion", StringComparison.OrdinalIgnoreCase)),
            ("SYSTEM", "SELECT" or "SETUP" or "MOUNTEDDEVICES") => true,
            ("SYSTEM", var set) => (set == "CURRENTCONTROLSET" || set.StartsWith("CONTROLSET", StringComparison.Ordinal)) && 
                (parts.Length == 2 || parts.Length == 3 && parts[2].ToUpperInvariant() is "CONTROL" or "SERVICES" or "ENUM" or "HARDWARE PROFILES"),
            ("SAM" or "SECURITY" or "HARDWARE" or "BCD00000000", _) => true,
            _ => false
        };
    }

    /// <summary>A .reg file of a branch.</summary>
    public static string Export(IEnumerable<RegistryKeyContent> keys)
    {
        var text = new StringBuilder("Windows Registry Editor Version 5.00\r\n");
        foreach (var key in keys)
        {
            text.Append("\r\n[").Append(key.Path).Append("]\r\n");
            foreach (var value in key.Values) text.Append(value.Export()).Append("\r\n");
        }
        return text.Append("\r\n").ToString();
    }
}
