using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using BerAdmin.Core;
using Microsoft.Win32.SafeHandles;

namespace BerAdmin.Desktop;

/// <summary>Windows data protection: only this Windows user on this computer can open what it encrypted.</summary>
internal sealed class WindowsProtector : IProtector
{
    private static readonly byte[] Purpose = "BerAdmin accounts"u8.ToArray();
    public byte[] Protect(byte[] data) => ProtectedData.Protect(data, Purpose, DataProtectionScope.CurrentUser);
    public byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, Purpose, DataProtectionScope.CurrentUser);
}

/// <summary>
/// Signs programs in with another account on the network only. On this computer they stay the current user, so nobody has to
/// be signed in, have a profile or even exist here; every connection they open shows the chosen account. The password goes
/// to Windows directly and never appears on a command line.
/// </summary>
internal sealed class NetworkSignIn(string? domain, string user, Func<string> password)
{
    public string User => domain is null ? user : domain + @"\" + user;

    public void Apply(ProcessStartInfo start)
    {
        start.UseShellExecute = false;
        (start.Domain, start.UserName) = (domain ?? "", user);
        start.PasswordInClearText = password();
        start.UseCredentialsForNetworkingOnly = true;
    }

    /// <summary>For files that this process opens itself.</summary>
    public SafeAccessTokenHandle Token() =>
        LogonUser(user, domain, password(), NewCredentials, WinNt50, out var token) ? token : throw new Win32Exception();

    /// <summary>For Explorer, which is always the current user: Windows keeps the account with the one share.</summary>
    /// <returns>Zero, or the Windows error.</returns>
    public int Connect(string share)
    {
        var resource = new NetResource { Type = Disk, RemoteName = share };
        return WNetAddConnection2(ref resource, password(), User, Temporary);
    }

    /// <summary>Windows still lets the current user in with the account until the share was left alone for some ten seconds.</summary>
    /// <returns>Zero, or the Windows error: a share with an open file or window stays connected.</returns>
    public static int Disconnect(string share) => WNetCancelConnection2(share, 0, force: false);

    /// <summary>Remote Desktop takes a saved credential. This one lasts until it is taken back or the Windows session ends.</summary>
    /// <returns>Takes it back: what was saved for the same computer before is there again.</returns>
    public Action Save(string target)
    {
        var before = SavedCredential.Read(target);
        var own = new SavedCredential(User, System.Text.Encoding.Unicode.GetBytes(password()), SavedCredential.Session);
        own.Write(target);
        var mark = own.Mark;
        return () =>
        {
            // What the user saved or removed there in the meantime stays as it is.
            if (SavedCredential.Read(target)?.Mark != mark) return;
            try
            {
                if (before is null) SavedCredential.Delete(target);
                else before.Write(target);
            }
            catch (Win32Exception) { /* Windows takes no entry now; this one goes with the session. */ }
        };
    }

    private const int NewCredentials = 9, WinNt50 = 3, Disk = 1, Temporary = 4;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NetResource
    {
        public int Scope, Type, DisplayType, Usage;
        public string? LocalName, RemoteName, Comment, Provider;
    }

    [DllImport("advapi32.dll", EntryPoint = "LogonUserW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool LogonUser(string user, string? domain, string password, int type, int provider, out SafeAccessTokenHandle token);
    [DllImport("mpr.dll", EntryPoint = "WNetAddConnection2W", CharSet = CharSet.Unicode)]
    private static extern int WNetAddConnection2(ref NetResource resource, string password, string user, int flags);
    [DllImport("mpr.dll", EntryPoint = "WNetCancelConnection2W", CharSet = CharSet.Unicode)]
    private static extern int WNetCancelConnection2(string name, int flags, bool force);
}

/// <summary>An entry of Windows' Credential Manager.</summary>
internal sealed record SavedCredential(string User, byte[] Secret, int Persist)
{
    public const int Session = 1;
    private const int Generic = 1;

    /// <summary>Tells two entries apart without keeping a password.</summary>
    public string Mark => $"{Persist} {Convert.ToHexString(SHA256.HashData(Secret))} {User}";

    public void Write(string target)
    {
        var blob = Marshal.AllocHGlobal(Math.Max(1, Secret.Length));
        try
        {
            Marshal.Copy(Secret, 0, blob, Secret.Length);
            var entry = new Credential { Type = Generic, TargetName = target, UserName = User, Persist = Persist, Size = Secret.Length, Blob = blob };
            if (!CredWrite(ref entry, 0)) throw new Win32Exception();
        }
        finally
        {
            for (var i = 0; i < Secret.Length; i++) Marshal.WriteByte(blob, i, 0);
            Marshal.FreeHGlobal(blob);
        }
    }

    public static SavedCredential? Read(string target)
    {
        if (!CredRead(target, Generic, 0, out var found)) return null;
        try
        {
            var entry = Marshal.PtrToStructure<Credential>(found);
            var secret = new byte[entry.Size];
            if (entry.Size > 0) Marshal.Copy(entry.Blob, secret, 0, entry.Size);
            return new(entry.UserName ?? "", secret, entry.Persist);
        }
        finally { CredFree(found); }
    }

    public static void Delete(string target) => _ = CredDelete(target, Generic, 0);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public int Flags, Type;
        public string TargetName;
        public string? Comment;
        public long LastWritten;
        public int Size;
        public IntPtr Blob;
        public int Persist, AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias, UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref Credential credential, int flags);
    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, int type, int flags, out IntPtr credential);
    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, int type, int flags);
    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr credential);
}
