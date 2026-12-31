using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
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

    /// <summary>
    /// Signs a program in as the account on this computer too, the way "Run as different user" does. For what a policy
    /// forbids to the user who sits here and allows to the account. That needs an account this computer knows.
    /// </summary>
    public void ApplyHere(ProcessStartInfo start)
    {
        Apply(start);
        start.UseCredentialsForNetworkingOnly = false;
        start.LoadUserProfile = true;
        // The folders of the user who sits here are closed to the account.
        foreach (var own in new[] { "USERPROFILE", "HOMEDRIVE", "HOMEPATH", "APPDATA", "LOCALAPPDATA", "USERNAME", "USERDOMAIN", "PSModulePath" }) start.Environment.Remove(own);
        start.Environment["TEMP"] = start.Environment["TMP"] = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp");
    }

    /// <summary>Signs a program in as the account on this computer, with the account's own folders and settings around it.</summary>
    public void ApplyAlone(ProcessStartInfo start)
    {
        Apply(start);
        start.UseCredentialsForNetworkingOnly = false;
        start.LoadUserProfile = true;
    }

    /// <summary>Signs the account in on this computer to see who it is and what it may do.</summary>
    /// <returns>Limited: an administrator who has all rights only after Windows' own prompt.</returns>
    /// <exception cref="Win32Exception">Windows does not take the account here.</exception>
    public (SecurityIdentifier Id, bool Limited) Identify()
    {
        if (!LogonUser(user, domain, password(), Interactive, 0, out var token)) throw new Win32Exception();
        using (token)
        {
            using var identity = new WindowsIdentity(token.DangerousGetHandle());
            if (!GetTokenInformation(token, 18 /* the kind of elevation */, out var kind, sizeof(int), out _)) throw new Win32Exception();
            return (identity.User!, kind == 3);
        }
    }

    /// <summary>For files that this process opens itself.</summary>
    public SafeAccessTokenHandle Token() =>
        LogonUser(user, domain, password(), NewCredentials, WinNt50, out var token) ? token : throw new Win32Exception();

    /// <summary>For the Remote Desktop control, which signs in by itself. It keeps the password encrypted in its own memory.</summary>
    public void Hand(Action<string, string, string> to) => to(domain ?? "", user, password());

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

    private const int Interactive = 2, NewCredentials = 9, WinNt50 = 3;

    [DllImport("advapi32.dll", EntryPoint = "LogonUserW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool LogonUser(string user, string? domain, string password, int type, int provider, out SafeAccessTokenHandle token);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int what, out int value, int size, out int needed);
}

/// <summary>What a company forbids on this computer.</summary>
internal static class LocalPolicy
{
    /// <summary>Software restriction, AppLocker and App Control each have a number of their own.</summary>
    public static bool Refuses(Win32Exception error) => error.NativeErrorCode is 786 or 1260 or 1277 or 4551;

    /// <summary>Names the program and the user, because the same program may well be allowed to somebody else.</summary>
    public static RemoteFailure Failure(Win32Exception error, string program) =>
        new("LocalBlocked", error.NativeErrorCode, System.IO.Path.GetFileName(program));

    /// <summary>
    /// Starts a program of this computer for the target: as the chosen account on the network, and as the account altogether
    /// when a policy forbids the program to the user who sits here.
    /// </summary>
    public static Process Start(ProcessStartInfo start, NetworkSignIn? signIn, bool here = false)
    {
        // Without this Windows would build a fresh environment for the other account.
        if (signIn is not null) _ = start.Environment;
        if (here) signIn!.ApplyHere(start);
        else signIn?.Apply(start);
        try { return Process.Start(start) ?? throw new System.IO.IOException("Windows client startup failed."); }
        catch (Win32Exception refused) when (Refuses(refused))
        {
            if (signIn is null || here) throw Failure(refused, start.FileName);
            try { return Start(start, signIn, here: true); }
            // The account cannot sign in here, or the policy is the same for everybody.
            catch (Win32Exception) { throw Failure(refused, start.FileName); }
        }
    }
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
