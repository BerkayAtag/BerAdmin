using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using BerAdmin.Core;
using Microsoft.Win32.SafeHandles;

namespace BerAdmin.Desktop;

/// <summary>Windows' interfaces that take the name of another computer, and what their errors mean.</summary>
internal static class Native
{
    /// <summary>A computer that does not answer does not hold up a cancellation.</summary>
    public static async Task<T> RunAsync<T>(SafeAccessTokenHandle? token, Func<T> work, CancellationToken cancellation)
    {
        try { return await Task.Run(() => token is null ? work() : WindowsIdentity.RunImpersonated(token, work), CancellationToken.None).WaitAsync(cancellation); }
        catch (Win32Exception e) { throw Failure(e); }
    }

    public static RemoteFailure Failure(Win32Exception error)
    {
        var key = error.NativeErrorCode switch
        {
            5 or 1314 => "NativeDenied",
            2 or 3 or 1018 or 1332 or 2220 or 2221 => "NativeMissing",
            // Not reached, or the service behind it does not run.
            51 or 53 or 64 or 67 or 121 or 233 or 1722 or 1726 or 1727 or 1753 => "NativeNoAnswer",
            1325 or 2245 => "NativePasswordRefused",
            _ => ""
        };
        if (key.Length > 0) return new(key, error.NativeErrorCode, error.Message);
        var failure = RemoteComputer.Failure(error.NativeErrorCode, error.Message, "");
        return failure.IsSignIn ? failure : new("NativeFailed", error.NativeErrorCode, error.Message);
    }

    /// <summary>
    /// Sets the password of a local account. It goes to the computer the way Windows' own console sends it, encrypted with the
    /// key of the session, and appears on no command line and in no log.
    /// </summary>
    public static void SetPassword(string? server, string user, string secret)
    {
        var text = Marshal.StringToCoTaskMemUni(secret);
        try
        {
            var code = NetUserSetInfo(server, user, 1003, ref text, out _);
            if (code != 0) throw new Win32Exception(code);
        }
        finally { Marshal.ZeroFreeCoTaskMemUnicode(text); }
    }

    // USER_INFO_1003 is a structure with nothing but the pointer to the password.
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetUserSetInfo(string? server, string user, int level, ref IntPtr info, out int problem);
}

/// <summary>What Windows' own interfaces do on a computer as one account: its registry and the passwords of its users.</summary>
internal interface INative
{
    RegistryLevel Level(string path, CancellationToken cancellation);
    bool Exists(string path);
    void Set(string path, RegistryValue value);
    void Remove(string path, string name);
    void Rename(string path, RegistryValue value, string name);
    void CreateKey(string path);
    void RemoveKey(string path);
    /// <summary>Hands over a key and everything below it, one key after the other.</summary>
    /// <returns>How many keys the account may not read.</returns>
    int Branch(string path, Action<RegistryKeyContent> found, CancellationToken cancellation);
    void Find(string path, string text, Action<RegistryHit> found, IProgress<string>? progress, CancellationToken cancellation);
    void SetPassword(string user, string secret);
}

/// <summary>This program asks itself, as the account under which it is called.</summary>
/// <param name="server">The name under which Windows finds the computer; null for this one.</param>
internal sealed class OwnNative(string? server) : INative
{
    public RegistryLevel Level(string path, CancellationToken cancellation) => RegistryWork.Level(server, path, cancellation);
    public bool Exists(string path) => RegistryWork.Exists(server, path);
    public void Set(string path, RegistryValue value) => RegistryWork.Set(server, path, value);
    public void Remove(string path, string name) => RegistryWork.Remove(server, path, name);
    public void Rename(string path, RegistryValue value, string name) => RegistryWork.Rename(server, path, value, name);
    public void CreateKey(string path) => RegistryWork.CreateKey(server, path);
    public void RemoveKey(string path) => RegistryWork.RemoveKey(server, path);
    public int Branch(string path, Action<RegistryKeyContent> found, CancellationToken cancellation) => RegistryWork.Branch(server, path, found, cancellation);
    public void Find(string path, string text, Action<RegistryHit> found, IProgress<string>? progress, CancellationToken cancellation) => RegistryWork.Find(server, path, text, found, progress, cancellation);
    public void SetPassword(string user, string secret) => Native.SetPassword(server, user, secret);
}

/// <param name="Keys">The names of the keys below.</param>
internal sealed record RegistryLevel(string[] Keys, RegistryValue[] Values);

/// <param name="Value">Null when the name of the key itself matches.</param>
internal sealed record RegistryHit(string Path, RegistryValue? Value);

/// <summary>
/// The registry of a computer. Each call opens it anew, so that nothing stays open there and everything is asked with the
/// account under which the call runs.
/// </summary>
internal static class RegistryWork
{
    private const int Read = 0x20019, Write = 0x20006, Delete = 0x10000, SixtyFour = 0x100, MoreData = 234, NoMore = 259, Missing = 2;

    /// <summary>The names below a key and the values in it.</summary>
    public static RegistryLevel Level(string? server, string path, CancellationToken cancellation)
    {
        using var key = Open(server, path, Read);
        return new(Keys(key, cancellation).Order(StringComparer.OrdinalIgnoreCase).ToArray(), Values(key, cancellation).OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToArray());
    }

    public static bool Exists(string? server, string path)
    {
        try { Open(server, path, Read).Dispose(); return true; }
        catch (Win32Exception e) when (e.NativeErrorCode == Missing) { return false; }
    }

    public static void Set(string? server, string path, RegistryValue value)
    {
        using var key = Open(server, path, Write);
        Check(RegSetValueEx(key, value.Name, 0, (int)value.Type, value.Data, value.Data.Length));
    }

    public static void Remove(string? server, string path, string name)
    {
        using var key = Open(server, path, Write);
        Check(RegDeleteValue(key, name));
    }

    /// <summary>The value is there under the new name before the old one goes.</summary>
    public static void Rename(string? server, string path, RegistryValue value, string name)
    {
        using var key = Open(server, path, Read | Write);
        if (Values(key, CancellationToken.None).Any(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) && !name.Equals(value.Name, StringComparison.OrdinalIgnoreCase)) throw new Win32Exception(183);
        Check(RegSetValueEx(key, name, 0, (int)value.Type, value.Data, value.Data.Length));
        if (!name.Equals(value.Name, StringComparison.OrdinalIgnoreCase)) Check(RegDeleteValue(key, value.Name));
    }

    public static void CreateKey(string? server, string path)
    {
        var parent = RegistryPath.Parent(path) ?? throw new Win32Exception(5);
        using var key = Open(server, parent, Write);
        Check(RegCreateKeyEx(key, RegistryPath.Leaf(path), 0, null, 0, Read | SixtyFour, IntPtr.Zero, out var made, out var how));
        made.Dispose();
        // Windows opens a key that is there already without a word.
        if (how != 1) throw new Win32Exception(183);
    }

    /// <summary>With everything below it.</summary>
    public static void RemoveKey(string? server, string path)
    {
        if (RegistryPath.IsVital(path)) throw new Win32Exception(5);
        using var key = Open(server, RegistryPath.Parent(path)!, Read | Write | Delete);
        Check(RegDeleteTree(key, RegistryPath.Leaf(path)));
    }

    /// <summary>A key and everything below it, for a file. What the account may not read is left out and counted.</summary>
    public static int Branch(string? server, string path, Action<RegistryKeyContent> found, CancellationToken cancellation)
    {
        var closed = 0;
        using var root = Open(server, path, Read);
        void Take(SafeRegistryHandle key, string at)
        {
            cancellation.ThrowIfCancellationRequested();
            found(new(at, Values(key, cancellation)));
            foreach (var name in Keys(key, cancellation))
                if (RegOpenKeyEx(key, name, 0, Read | SixtyFour, out var below) == 0) using (below) Take(below, RegistryPath.Join(at, name));
                else closed++;
        }
        Take(root, path);
        return closed;
    }

    /// <summary>Looks through the names of keys and values and through what the values hold, below one key.</summary>
    public static void Find(string? server, string path, string text, Action<RegistryHit> found, IProgress<string>? progress, CancellationToken cancellation)
    {
        var looked = 0;
        bool Has(string where) => where.Contains(text, StringComparison.CurrentCultureIgnoreCase);
        void Look(SafeRegistryHandle key, string at)
        {
            cancellation.ThrowIfCancellationRequested();
            if (++looked % 25 == 0) progress?.Report(at);
            foreach (var value in Values(key, cancellation)) if (Has(value.Name) || Has(value.Display)) found(new(at, value));
            foreach (var name in Keys(key, cancellation))
            {
                var below = RegistryPath.Join(at, name);
                if (Has(name)) found(new(below, null));
                if (RegOpenKeyEx(key, name, 0, Read | SixtyFour, out var next) == 0) using (next) Look(next, below);
            }
        }
        using var root = Open(server, path, Read);
        Look(root, path);
    }

    private static SafeRegistryHandle Open(string? server, string path, int access)
    {
        var (root, below) = RegistryPath.Split(path);
        var hive = root switch { RegistryPath.Machine => unchecked((int)0x80000002), RegistryPath.Users => unchecked((int)0x80000003), _ => throw new Win32Exception(Missing) };
        Check(RegConnectRegistry(server is null ? null : @"\\" + server, new IntPtr(hive), out var there));
        using (there)
        {
            Check(RegOpenKeyEx(there, below, 0, access | SixtyFour, out var key));
            return key;
        }
    }

    private static List<string> Keys(SafeRegistryHandle key, CancellationToken cancellation)
    {
        List<string> names = [];
        var name = new char[256];
        for (var i = 0; ; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var length = name.Length;
            var code = RegEnumKeyEx(key, i, name, ref length, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (code == NoMore) return names;
            Check(code);
            names.Add(new(name, 0, length));
        }
    }

    private static List<RegistryValue> Values(SafeRegistryHandle key, CancellationToken cancellation)
    {
        List<RegistryValue> values = [];
        // How long the longest are, so that each value comes in one go.
        Check(RegQueryInfoKey(key, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out var count, out var longest, out var largest, IntPtr.Zero, IntPtr.Zero));
        if (count == 0) return values;
        var name = new char[Math.Max(longest, 0) + 2];
        var data = new byte[Math.Max(largest, 0) + 16];
        for (var i = 0; ; )
        {
            cancellation.ThrowIfCancellationRequested();
            var (letters, bytes) = (name.Length, data.Length);
            var code = RegEnumValue(key, i, name, ref letters, IntPtr.Zero, out var type, data, ref bytes);
            if (code == NoMore) return values;
            if (code == MoreData)
            {
                // It has grown since.
                if (data.Length > 64 << 20) throw new Win32Exception(code);
                name = new char[Math.Min(name.Length * 2, 16384)];
                data = new byte[Math.Max(bytes, data.Length * 2)];
                continue;
            }
            Check(code);
            values.Add(new(new(name, 0, letters), (RegistryType)type, data[..bytes]));
            i++;
        }
    }

    private static void Check(int code) { if (code != 0) throw new Win32Exception(code); }

    [DllImport("advapi32.dll", EntryPoint = "RegConnectRegistryW", CharSet = CharSet.Unicode)]
    private static extern int RegConnectRegistry(string? computer, IntPtr hive, out SafeRegistryHandle key);
    [DllImport("advapi32.dll", EntryPoint = "RegOpenKeyExW", CharSet = CharSet.Unicode)]
    private static extern int RegOpenKeyEx(SafeRegistryHandle key, string below, int options, int access, out SafeRegistryHandle opened);
    [DllImport("advapi32.dll", EntryPoint = "RegCreateKeyExW", CharSet = CharSet.Unicode)]
    private static extern int RegCreateKeyEx(SafeRegistryHandle key, string below, int reserved, string? kind, int options, int access, IntPtr security, out SafeRegistryHandle made, out int how);
    [DllImport("advapi32.dll", EntryPoint = "RegDeleteTreeW", CharSet = CharSet.Unicode)]
    private static extern int RegDeleteTree(SafeRegistryHandle key, string below);
    [DllImport("advapi32.dll", EntryPoint = "RegEnumKeyExW", CharSet = CharSet.Unicode)]
    private static extern int RegEnumKeyEx(SafeRegistryHandle key, int index, [Out] char[] name, ref int length, IntPtr reserved, IntPtr kind, IntPtr kindLength, IntPtr written);
    [DllImport("advapi32.dll", EntryPoint = "RegQueryInfoKeyW", CharSet = CharSet.Unicode)]
    private static extern int RegQueryInfoKey(SafeRegistryHandle key, IntPtr kind, IntPtr kindLength, IntPtr reserved, IntPtr keys, IntPtr longestKey, IntPtr longestKind, out int values, out int longestName, out int largest, IntPtr security, IntPtr written);
    [DllImport("advapi32.dll", EntryPoint = "RegEnumValueW", CharSet = CharSet.Unicode)]
    private static extern int RegEnumValue(SafeRegistryHandle key, int index, [Out] char[] name, ref int length, IntPtr reserved, out int type, [Out] byte[] data, ref int size);
    [DllImport("advapi32.dll", EntryPoint = "RegSetValueExW", CharSet = CharSet.Unicode)]
    private static extern int RegSetValueEx(SafeRegistryHandle key, string name, int reserved, int type, byte[] data, int size);
    [DllImport("advapi32.dll", EntryPoint = "RegDeleteValueW", CharSet = CharSet.Unicode)]
    private static extern int RegDeleteValue(SafeRegistryHandle key, string name);
}
