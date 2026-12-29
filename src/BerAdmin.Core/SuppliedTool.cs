using System.Globalization;
using System.IO.Compression;

namespace BerAdmin.Core;

/// <summary>Finds PsExec among the files a user brought. Whether it is genuine is for Windows to say.</summary>
public static class SuppliedTool
{
    public const string FileName = "PsExec64.exe";

    /// <summary>What may be PsExec or hold it, best first: programs before archives, 64 bit before 32 bit.</summary>
    public static IReadOnlyList<string> Candidates(string folder)
    {
        if (!Directory.Exists(folder)) return [];
        var options = new EnumerationOptions
        {
            // "Extract all" puts the program one folder further down.
            RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true,
            MatchCasing = MatchCasing.CaseInsensitive, AttributesToSkip = FileAttributes.ReparsePoint
        };
        // The star also takes the " (1)" of a browser. The shortest path is the plain name in the folder itself.
        return [.. new[] { "PsExec64*.exe", "PsExec*.exe", "PsExec*.zip", "PSTools*.zip", "SysinternalsSuite*.zip" }
            .SelectMany(pattern => Directory.GetFiles(folder, pattern, options).OrderBy(p => p.Length).ThenBy(p => p, StringComparer.Ordinal))
            .Distinct()];
    }

    /// <summary>Takes PsExec out of Microsoft's ZIP. False when it is not in there.</summary>
    public static bool Extract(Stream archive, string destination)
    {
        using var zip = new ZipArchive(archive, ZipArchiveMode.Read);
        var entry = new[] { FileName, "PsExec.exe" }
            .Select(name => zip.Entries.FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault(e => e is not null);
        entry?.ExtractToFile(destination, overwrite: true);
        return entry is not null;
    }

    /// <summary>BerAdmin starts PsExec with -nobanner, which the versions before 2.2 do not know. Their numbers are decimals: 2.11 is older than 2.2.</summary>
    public static bool TooOld(string? fileVersion) =>
        decimal.TryParse(fileVersion, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var version) && version < 2.2m;
}
