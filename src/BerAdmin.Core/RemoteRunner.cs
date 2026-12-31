using System.Globalization;

namespace BerAdmin.Core;

/// <summary>
/// The program that does the work at the other end of WinRM. WinRM lets it go on when nobody listens any more, so it says who
/// it is before anything else, and can then be ended. Every connection has one of its own, so nothing else ends with it.
/// </summary>
/// <param name="Began">When it began: Windows gives a number away again once its program has ended.</param>
public readonly record struct RemoteRunner(int Id, long Began)
{
    /// <summary>Begins the line that names it.</summary>
    private const char Mark = 'H';

    /// <summary>Goes before what is to run, and must not get in its way: a target can forbid PowerShell to look at programs.</summary>
    public const string Say = "try { $BerHost = [Diagnostics.Process]::GetCurrentProcess(); $Host.UI.WriteLine([string][char]1 + 'H' + $BerHost.Id + ' ' + $BerHost.StartTime.Ticks) } catch { }; ";

    /// <returns>Null for every other line.</returns>
    public static RemoteRunner? Read(string line) =>
        line is [UserScript.Sign, Mark, .. var name] && name.TrimEnd('\r').Split(' ') is [var id, var began] &&
        int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && long.TryParse(began, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) ? new(number, ticks) : null;

    /// <summary>What ends it, with everything it has started.</summary>
    public string Stop() =>
        "$there = [Diagnostics.Process]::GetProcessById(" + Id.ToString(CultureInfo.InvariantCulture) + "); " +
        "if ($there.ProcessName -eq 'wsmprovhost' -and $there.Id -ne $PID -and $there.StartTime.Ticks -eq " + Began.ToString(CultureInfo.InvariantCulture) + ") { " +
        "& ([Environment]::SystemDirectory + '\\taskkill.exe') /PID $there.Id /T /F | Out-Null }";
}
