using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BerAdmin.Core;
using Microsoft.Win32;

namespace BerAdmin.Desktop;

/// <summary>Why a file is not taken as PsExec.</summary>
/// <param name="key">The localized message. {0} is the file, {1} the detail.</param>
internal sealed class PsExecRefused(string key, string file, string detail = "") : Exception(detail)
{
    public string Key { get; } = key;
    public string File { get; } = file;
}

/// <param name="Path">What to start, or null when there is nothing that Microsoft signed.</param>
/// <param name="Refused">In that case what lies there instead, if anything.</param>
internal sealed record PsExecCopy(string? Path, PsExecRefused? Refused = null);

/// <summary>
/// Microsoft's PsExec. Its licence does not let others hand it out, so it is not part of BerAdmin: the user brings the file or
/// lets BerAdmin download it from Microsoft. It is started only while it carries Microsoft's signature.
/// </summary>
internal static class PsExec
{
    public const string Package = "https://download.sysinternals.com/files/PSTools.zip";
    public const string License = "https://learn.microsoft.com/sysinternals/license-terms";
    private const string Settings = @"Software\Sysinternals\PsExec", Acceptance = "EulaAccepted";

    public static string Folder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BerAdmin");

    /// <summary>PsExec keeps the acceptance itself; -accepteula sets the same value.</summary>
    public static bool Accepted
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Settings);
            return key?.GetValue(Acceptance) is 1;
        }
    }

    /// <summary>Once the user has accepted, a PsExec that cannot start for some reason is no cause to ask again.</summary>
    public static void Accept()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Settings);
            key.SetValue(Acceptance, 1);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { /* PsExec does it as well. */ }
    }

    /// <summary>Looks into BerAdmin's folder and next to the program itself, where a file is easily put too.</summary>
    public static Task<PsExecCopy> FindAsync() => Task.Run(() => First([Folder, AppContext.BaseDirectory], IsArchive));

    /// <summary>Copies what the user chose, the program, Microsoft's ZIP or a folder with either, into BerAdmin's folder.</summary>
    /// <returns>The copy to start.</returns>
    public static Task<string> AddAsync(string source) => Task.Run(() =>
    {
        if (Directory.Exists(source))
        {
            var found = First([source], _ => true);
            return found.Path ?? throw found.Refused ?? new PsExecRefused("PsExecNotInside", source);
        }
        try { return Place(source); }
        catch (Exception e) when (IsFileTrouble(e)) { throw new PsExecRefused("PsExecUnreadable", source, e.Message); }
    });

    /// <summary>The first good one. What is refused does not stand in the way of the next.</summary>
    /// <param name="copy">Which files are copied into BerAdmin's folder first; the others are used where they are.</param>
    private static PsExecCopy First(string[] folders, Func<string, bool> copy)
    {
        PsExecRefused? refused = null;
        foreach (var folder in folders)
            foreach (var candidate in Candidates(folder))
                try
                {
                    if (copy(candidate)) return new(Place(candidate));
                    Check(candidate, candidate);
                    return new(candidate);
                }
                catch (PsExecRefused e) { refused ??= e; }
                catch (Exception e) when (IsFileTrouble(e)) { refused ??= new("PsExecUnreadable", candidate, e.Message); }
        return new(null, refused);
    }

    /// <returns>The copy to start.</returns>
    public static async Task<string> DownloadAsync(CancellationToken cancellation, string package = Package)
    {
        using var handler = new HttpClientHandler { DefaultProxyCredentials = CredentialCache.DefaultCredentials };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(3), MaxResponseContentBufferSize = 64 << 20 };
        var archive = await client.GetByteArrayAsync(package, cancellation);
        return await Task.Run(() => Place(package, new MemoryStream(archive), archive: true), cancellation);
    }

    private static string Place(string source)
    {
        using var stream = File.OpenRead(source);
        return Place(source, stream, IsArchive(source));
    }

    /// <summary>A new copy is checked under another name first, so it never takes the place of a good one unless it is good itself.</summary>
    private static string Place(string source, Stream content, bool archive)
    {
        Directory.CreateDirectory(Folder);
        var fresh = Path.Combine(Folder, $"incoming-{Guid.NewGuid():N}.exe");
        try
        {
            if (!archive) { using var copy = File.Create(fresh); content.CopyTo(copy); }
            else if (!SuppliedTool.Extract(content, fresh)) throw new PsExecRefused("PsExecNotInside", source);
            Check(fresh, source);
            var place = Path.Combine(Folder, SuppliedTool.FileName);
            content.Dispose(); // It may be the very file that is replaced.
            File.Move(fresh, place, overwrite: true);
            return place;
        }
        finally { File.Delete(fresh); }
    }

    /// <summary>Signed by Microsoft, unchanged since, and PsExec rather than some other Microsoft program.</summary>
    /// <param name="shown">The name the user knows the file by.</param>
    private static void Check(string path, string shown)
    {
        var version = FileVersionInfo.GetVersionInfo(path);
        if (version.InternalName != "PsExec") throw new PsExecRefused("PsExecOther", shown);
        var (error, signer) = Authenticode.Verify(path);
        if (error != 0) throw new PsExecRefused("PsExecUnsigned", shown, $"0x{error:X8}, {new Win32Exception(error).Message}");
        if (!Regex.IsMatch(signer, "(^|, )O=Microsoft Corporation(,|$)")) throw new PsExecRefused("PsExecUnsigned", shown, signer);
        if (SuppliedTool.TooOld(version.FileVersion)) throw new PsExecRefused("PsExecOld", shown, version.FileVersion!);
    }

    private static System.Collections.Generic.IReadOnlyList<string> Candidates(string folder)
    {
        try { return SuppliedTool.Candidates(folder); }
        catch (Exception e) when (IsFileTrouble(e)) { return []; }
    }

    private static bool IsArchive(string path) => Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase);

    private static bool IsFileTrouble(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException;
}
