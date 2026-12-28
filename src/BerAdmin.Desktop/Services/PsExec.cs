using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace BerAdmin.Desktop;

/// <summary>
/// Microsoft's PsExec. Its licence does not let others hand it out, so it is not part of BerAdmin: it is downloaded from
/// Microsoft once, or put into the folder by hand, and started only while it carries Microsoft's signature.
/// </summary>
internal static class PsExec
{
    public const string Package = "https://download.sysinternals.com/files/PSTools.zip";
    public const string License = "https://learn.microsoft.com/sysinternals/license-terms";

    public static string Folder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BerAdmin");

    private static string Main => Path.Combine(Folder, "PsExec64.exe");

    /// <summary>PsExec keeps the acceptance itself; -accepteula sets the same value.</summary>
    public static bool Accepted
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Sysinternals\PsExec");
            return key?.GetValue("EulaAccepted") is 1;
        }
    }

    /// <summary>The copy to start, or null when there is none that Microsoft signed.</summary>
    public static async Task<string?> FindAsync()
    {
        foreach (var path in new[] { Main, Path.Combine(Folder, "PsExec.exe") })
            if (File.Exists(path) && await IsGenuineAsync(path)) return path;
        return null;
    }

    public static async Task DownloadAsync(CancellationToken cancellation, string package = Package)
    {
        using var handler = new HttpClientHandler { DefaultProxyCredentials = CredentialCache.DefaultCredentials };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(3), MaxResponseContentBufferSize = 64 << 20 };
        using var archive = new ZipArchive(new MemoryStream(await client.GetByteArrayAsync(package, cancellation)));
        var entry = archive.GetEntry("PsExec64.exe") ?? throw new InvalidDataException(package);
        Directory.CreateDirectory(Folder);
        var fresh = Path.Combine(Folder, "PsExec64.download.exe");
        try
        {
            entry.ExtractToFile(fresh, overwrite: true);
            if (!await IsGenuineAsync(fresh)) throw new InvalidDataException(App.Text("PsExecForged"));
            File.Move(fresh, Main, overwrite: true);
        }
        finally { File.Delete(fresh); }
    }

    /// <summary>Signed by Microsoft, unchanged since, and PsExec rather than some other Microsoft program.</summary>
    public static async Task<bool> IsGenuineAsync(string path)
    {
        if (FileVersionInfo.GetVersionInfo(path).InternalName != "PsExec") return false;
        var start = new ProcessStartInfo(CommandRunner.ProgramPath("powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
        };
        // A module path from PowerShell 7 would keep Windows PowerShell from loading its own signature command.
        start.Environment.Remove("PSModulePath");
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command",
            "$s = Get-AuthenticodeSignature -LiteralPath '" + path.Replace("'", "''") + "'; " +
            "if ($s.Status -eq 'Valid' -and $s.SignerCertificate.Subject -cmatch '(^|, )O=Microsoft Corporation(,|$)') { 'genuine' }" })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return output.Trim() == "genuine";
    }
}
