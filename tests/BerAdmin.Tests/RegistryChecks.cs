using System.Text;
using BerAdmin.Core;

/// <summary>How the values of a registry are shown, read back and written to a file.</summary>
internal static class RegistryChecks
{
    private static byte[] Text(string text) => Encoding.Unicode.GetBytes(text);

    internal static void Run(Action<string, bool> check)
    {
        RegistryValue Value(RegistryType type, params byte[] data) => new("v", type, data);
        check("text ends at its mark", Value(RegistryType.Text, Text("C:\\x\0rest")).Display == "C:\\x" && Value(RegistryType.ExpandText, Text("%TEMP%")).Display == "%TEMP%" && Value(RegistryType.Text).Display == "");
        check("half a letter at the end is left out", Value(RegistryType.Text, [.. Text("ab"), 0x41]).Display == "ab");
        check("numbers in both ways", Value(RegistryType.Number, 0xff, 0, 0, 0).Display == "0x000000ff (255)" && Value(RegistryType.LongNumber, 0, 0, 0, 0, 1, 0, 0, 0).Display == "0x100000000 (4294967296)" &&
            Value(RegistryType.NumberBigEndian, 0, 0, 0, 5).Display == "0x00000005 (5)");
        check("a number of the wrong length is shown as bytes", Value(RegistryType.Number, 1, 2).Display == "01 02" && Value(RegistryType.Binary, 0xde, 0xad).Display == "de ad" && Value((RegistryType)0x2000, 7).Display == "07");
        check("several lines", Value(RegistryType.Lines, Text("one\0two\0\0")).Display == "one two" && Value(RegistryType.Lines, Text("one\0two\0\0")).Editable == "one" + Environment.NewLine + "two" && Value(RegistryType.Lines, Text("\0")).Display == "");
        check("types by the names administrators know", RegistryValue.TypeName(RegistryType.ExpandText) == "REG_EXPAND_SZ" && RegistryValue.TypeName((RegistryType)0x2000) == "0x2000");

        foreach (var (type, typed) in new[] { (RegistryType.Text, "a \"b\" ı"), (RegistryType.ExpandText, "%x%"), (RegistryType.Number, "4294967295"), (RegistryType.LongNumber, "18446744073709551615"), (RegistryType.Lines, "one" + Environment.NewLine + "two"), (RegistryType.Binary, "00 ff 10") })
            check($"what is typed as {RegistryValue.TypeName(type)} comes back", new RegistryValue("v", type, RegistryValue.Parse(type, typed)).Editable == typed);
        check("the ways to write a number and bytes", RegistryValue.Parse(RegistryType.Number, " 0x1F ").SequenceEqual(new byte[] { 0x1f, 0, 0, 0 }) && RegistryValue.Parse(RegistryType.Binary, "de,ad-BE ef").SequenceEqual(new byte[] { 0xde, 0xad, 0xbe, 0xef }) &&
            RegistryValue.Parse(RegistryType.Binary, "").Length == 0 && RegistryValue.Parse(RegistryType.Lines, "").SequenceEqual(Text("\0")));
        foreach (var (type, typed) in new[] { (RegistryType.Number, "4294967296"), (RegistryType.Number, "-1"), (RegistryType.Number, "x"), (RegistryType.Number, ""), (RegistryType.LongNumber, "0x10000000000000000"), (RegistryType.Binary, "abc"), (RegistryType.Binary, "zz") })
        {
            var refused = false;
            try { RegistryValue.Parse(type, typed); } catch (FormatException) { refused = true; }
            check($"refused as {RegistryValue.TypeName(type)}: [{typed}]", refused);
        }

        foreach (var (typed, expected) in new[] { (@"HKLM\SOFTWARE\x", @"HKEY_LOCAL_MACHINE\SOFTWARE\x"), (@"Bilgisayar\HKEY_LOCAL_MACHINE\SYSTEM\", @"HKEY_LOCAL_MACHINE\SYSTEM"), (@"HKLM:\SOFTWARE", @"HKEY_LOCAL_MACHINE\SOFTWARE"),
            (@"hkcr\.txt", @"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\.txt"), ("HKU", "HKEY_USERS"), (@"""HKEY_USERS\S-1-5-18""", @"HKEY_USERS\S-1-5-18"), (@"PC-07\HKEY_USERS", "HKEY_USERS") })
            check("the path " + typed, RegistryPath.Parse(typed) == expected);
        check("what cannot be opened there is refused", new[] { "", @"HKCU\Software", @"C:\Windows", "x" }.All(p => RegistryPath.Parse(p) is null));
        check("parts of a path", RegistryPath.Split(@"HKEY_USERS\a\b") == ("HKEY_USERS", @"a\b") && RegistryPath.Split("HKEY_USERS") == ("HKEY_USERS", "") && RegistryPath.Parent(@"HKEY_USERS\a") == "HKEY_USERS" && RegistryPath.Parent("HKEY_USERS") is null && RegistryPath.Leaf(@"HKEY_USERS\a\b") == "b");
        check("names of keys", RegistryPath.IsKeyName("a b/c") && !RegistryPath.IsKeyName("a\\b") && !RegistryPath.IsKeyName("") && !RegistryPath.IsKeyName(new string('x', 256)));
        check("what Windows hangs on stays", new[] { @"HKEY_LOCAL_MACHINE", @"HKEY_LOCAL_MACHINE\SOFTWARE", @"HKEY_LOCAL_MACHINE\software\Microsoft", @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion", @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet",
                @"HKEY_LOCAL_MACHINE\SYSTEM\ControlSet001\Services", @"HKEY_LOCAL_MACHINE\SAM\SAM", @"HKEY_USERS\.DEFAULT" }.All(RegistryPath.IsVital) &&
            !new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\Vendor", @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Office", @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\old", @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"HKEY_USERS\S-1-5-18\Software" }.Any(RegistryPath.IsVital));

        var file = RegistryPath.Export([new(@"HKEY_LOCAL_MACHINE\SOFTWARE\x", [new("", RegistryType.Text, Text("a\\\"b\0")), new("n", RegistryType.Number, [255, 0, 0, 0]), new("b", RegistryType.Binary, [1, 2]), new("e", RegistryType.ExpandText, Text("%\0")),
            new("odd", RegistryType.Text, Text("no end")), new("long", RegistryType.Binary, new byte[60])]), new(@"HKEY_LOCAL_MACHINE\SOFTWARE\x\y", [])]);
        var lines = file.Split("\r\n");
        check("a file that Registry Editor reads", file.StartsWith("Windows Registry Editor Version 5.00\r\n\r\n[HKEY_LOCAL_MACHINE\\SOFTWARE\\x]\r\n@=\"a\\\\\\\"b\"\r\n\"n\"=dword:000000ff\r\n\"b\"=hex:01,02\r\n\"e\"=hex(2):25,00,00,00\r\n\"odd\"=hex(1):6e,00") &&
            lines.All(l => l.Length < 81) && file.Contains(",\\\r\n  00,") && file.EndsWith("\r\n\r\n[HKEY_LOCAL_MACHINE\\SOFTWARE\\x\\y]\r\n\r\n"));
    }
}
