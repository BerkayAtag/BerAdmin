using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BerAdmin.Core;
using Microsoft.Win32;

namespace BerAdmin.Desktop;

/// <param name="code">What PsExec ended with: a Windows error when it could not reach the target.</param>
internal sealed class PsExecFailure(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
}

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

    /// <summary>What is installed on the target. Nothing changes there apart from PsExec's own service and one file, both temporary.</summary>
    public static Task<InstalledApps> ReadApplicationsAsync(string path, string name, CancellationToken cancellation) => Task.Run(async () =>
    {
        var file = $"BerAdmin-{Guid.NewGuid():N}.json";
        var answer = $@"\\{name}\ADMIN$\Temp\{file}";
        string[] arguments = ["-accepteula", "-nobanner", @"\\" + name, "powershell.exe", "-NoLogo", "-NoProfile", "-NonInteractive",
            "-InputFormat", "None", "-Command", InstalledApps.Script(file)];
        try
        {
            var (code, message) = await RunAsync(path, arguments, cancellation);
            // The target was reached under another name a moment ago; see RemoteShell.
            if (code == 13)
            {
                await Task.Delay(TimeSpan.FromSeconds(11), cancellation);
                (code, message) = await RunAsync(path, arguments, cancellation);
            }
            if (code != 0) throw new PsExecFailure(code, message);
            return InstalledApps.Parse(await File.ReadAllTextAsync(answer, cancellation));
        }
        finally
        {
            try { File.Delete(answer); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Never written, or no longer in reach. */ }
        }
    }, cancellation);

    private static async Task<(int Code, string Message)> RunAsync(string path, string[] arguments, CancellationToken cancellation)
    {
        var start = new ProcessStartInfo(path)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = start };
        process.Start();
        process.StandardInput.Close();
        try
        {
            var output = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, cancellation);
            var errors = process.StandardError.ReadToEndAsync(cancellation);
            await Task.WhenAll(output, errors, process.WaitForExitAsync(cancellation));
            // PsExec reports its steps here as well; what went wrong comes last.
            var lines = (await errors).Split('\r', '\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.EndsWith("...")).TakeLast(2);
            return (process.ExitCode, string.Join(" ", lines));
        }
        finally
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
        }
    }
}
