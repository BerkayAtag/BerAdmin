using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BerAdmin.Core;

/// <param name="Installed">The date as yyyy-MM-dd, or whatever text the installer left.</param>
/// <param name="Hidden">Windows leaves it out of its own list: a system component or an update of another entry.</param>
public sealed record InstalledApp(string Name, string Version, string Publisher, string Installed, long? SizeKb,
    string Scope, string Uninstall, bool Hidden)
{
    public decimal? SizeMb => SizeKb / 1024m;
}

/// <summary>The target's name, as it reports it itself, and what is registered for removal there.</summary>
public sealed record InstalledApps(string Machine, InstalledApp[] Apps)
{
    /// <summary>
    /// Runs on the target in Windows PowerShell and only reads the registry. It holds no double quote, because it travels
    /// inside one. The answer goes to a file in the target's Windows\Temp: PsExec loses most of what a program prints when
    /// nobody but another program is reading it.
    /// </summary>
    public static string Script(string file) => Read + " [IO.File]::WriteAllText($env:SystemRoot + '\\Temp\\" + file + "', $json)";

    private static readonly string Read = Regex.Replace("""
        $ErrorActionPreference = 'Stop';
        $rows = New-Object System.Collections.ArrayList;
        function ReadApps($root, $path, $scope) {
            $list = $root.OpenSubKey($path);
            if (!$list) { return };
            foreach ($id in $list.GetSubKeyNames()) {
                try { $app = $list.OpenSubKey($id) } catch { continue };
                if (!$app) { continue };
                $name = [string]$app.GetValue('DisplayName');
                if (!$name.Trim()) { continue };
                [void]$rows.Add(@{
                    Name = $name; Version = [string]$app.GetValue('DisplayVersion'); Publisher = [string]$app.GetValue('Publisher');
                    Installed = [string]$app.GetValue('InstallDate'); Size = [string]$app.GetValue('EstimatedSize'); Scope = $scope;
                    Uninstall = [string]$app.GetValue('UninstallString');
                    Hidden = [bool]([string]$app.GetValue('SystemComponent') -eq '1' -or $app.GetValue('ParentKeyName'))
                })
            }
        };
        $path = 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall';
        $wide = [Environment]::Is64BitOperatingSystem;
        if ($wide) { ReadApps ([Microsoft.Win32.RegistryKey]::OpenBaseKey('LocalMachine', 'Registry64')) $path '64 bit' };
        ReadApps ([Microsoft.Win32.RegistryKey]::OpenBaseKey('LocalMachine', 'Registry32')) $path '32 bit';
        $users = [Microsoft.Win32.RegistryKey]::OpenBaseKey('Users', 'Default');
        foreach ($sid in $users.GetSubKeyNames()) {
            if ($sid -notmatch '^S-1-(5-21|12-1)-[0-9-]+$') { continue };
            try { $user = ([Security.Principal.SecurityIdentifier]$sid).Translate([Security.Principal.NTAccount]).Value } catch { $user = $sid };
            try { ReadApps $users ($sid + '\' + $path) $user } catch [Security.SecurityException] { }
        };
        $json = ConvertTo-Json -Compress -Depth 3 -InputObject @{ Machine = [Environment]::MachineName; Apps = [object[]]$rows.ToArray() };
        """, @"\s*\n\s*", " ").Trim();

    private sealed record Row(string Name, string Version, string Publisher, string Installed, string Size, string Scope,
        string Uninstall, bool Hidden);
    private sealed record Answer(string Machine, Row[] Apps);

    /// <summary>A cut or foreign answer is refused as a whole; a short list must never pass for the full one.</summary>
    public static InstalledApps Parse(string json)
    {
        Answer? answer;
        try { answer = JsonSerializer.Deserialize<Answer>(json, JsonSerializerOptions.Strict); }
        catch (JsonException e) { throw new FormatException("Invalid application list.", e); }
        if (answer is null || string.IsNullOrWhiteSpace(answer.Machine) || answer.Apps is null ||
            answer.Apps.Any(a => a is null || string.IsNullOrWhiteSpace(a.Name) || string.IsNullOrWhiteSpace(a.Scope)))
            throw new FormatException("Incomplete application list.");
        return new(answer.Machine, answer.Apps.Select(a => new InstalledApp(a.Name.Trim(), a.Version.Trim(), a.Publisher.Trim(),
                DateOnly.TryParseExact(a.Installed, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                    ? day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : a.Installed.Trim(),
                long.TryParse(a.Size, NumberStyles.None, CultureInfo.InvariantCulture, out var size) && size > 0 ? size : null,
                a.Scope, a.Uninstall.Trim(), a.Hidden))
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToArray());
    }

    /// <summary>What the list shows for a search text: every word must appear in the name, publisher or version.</summary>
    public static bool Matches(InstalledApp app, string search, bool hidden) => (hidden || !app.Hidden) &&
        search.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word =>
            new[] { app.Name, app.Publisher, app.Version, app.Scope }.Any(text => text.Contains(word, StringComparison.CurrentCultureIgnoreCase)));
}
