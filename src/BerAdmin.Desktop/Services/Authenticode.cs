using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace BerAdmin.Desktop;

/// <summary>Windows' own check of a signed program. Asked directly: where a company blocks PowerShell, its command for this is gone too.</summary>
internal static class Authenticode
{
    /// <returns>Zero and the subject of the certificate that signed the file, or the Windows error.</returns>
    public static (int Error, string Signer) Verify(string path)
    {
        var action = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
        var name = Marshal.StringToHGlobalUni(path);
        var file = Marshal.AllocHGlobal(Marshal.SizeOf<TrustFile>());
        try
        {
            Marshal.StructureToPtr(new TrustFile { Size = Marshal.SizeOf<TrustFile>(), Path = name }, file, fDeleteOld: false);
            var data = new TrustData { Size = Marshal.SizeOf<TrustData>(), Ui = NoUi, Subject = SubjectIsFile, File = file, State = Verifying };
            var error = WinVerifyTrust(NoWindow, ref action, ref data);
            try { return (error, error == 0 ? Signer(data.StateData) : ""); }
            finally
            {
                data.State = Closing;
                _ = WinVerifyTrust(NoWindow, ref action, ref data);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(file);
            Marshal.FreeHGlobal(name);
        }
    }

    private static string Signer(IntPtr state)
    {
        var provider = WTHelperProvDataFromStateData(state);
        var signer = provider == IntPtr.Zero ? IntPtr.Zero : WTHelperGetProvSignerFromChain(provider, 0, false, 0);
        var link = signer == IntPtr.Zero ? IntPtr.Zero : WTHelperGetProvCertFromChain(signer, 0);
        if (link == IntPtr.Zero) return "";
        // CRYPT_PROVIDER_CERT starts with its size; the certificate follows.
        using var certificate = new X509Certificate2(Marshal.ReadIntPtr(link, IntPtr.Size));
        return certificate.Subject;
    }

    private const int NoUi = 2, SubjectIsFile = 1, Verifying = 1, Closing = 2;
    private static readonly IntPtr NoWindow = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustFile
    {
        public int Size;
        public IntPtr Path, Handle, KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public int Size;
        public IntPtr PolicyData, SipData;
        public int Ui, Revocation, Subject;
        public IntPtr File;
        public int State;
        public IntPtr StateData, Url;
        public int Flags, UiContext;
        public IntPtr SignatureSettings;
    }

    [DllImport("wintrust.dll")]
    private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);
    [DllImport("wintrust.dll")]
    private static extern IntPtr WTHelperProvDataFromStateData(IntPtr state);
    [DllImport("wintrust.dll")]
    private static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr provider, int signer, bool counterSigner, int counterSignerIndex);
    [DllImport("wintrust.dll")]
    private static extern IntPtr WTHelperGetProvCertFromChain(IntPtr signer, int certificate);
}
