using System.Net;
using System.Text.RegularExpressions;

namespace BerAdmin.Core;

/// <summary>What Registry Editor needs before it can open the target's registry.</summary>
public static class RemoteRegistry
{
    /// <summary>
    /// Starts the target's Remote Registry service. Windows ships it switched off on workstations and does not start such a
    /// service, so it is allowed for the moment of the start and then set back to what the target had. The service keeps
    /// running until Windows ends it or the target restarts.
    /// </summary>
    public static string Start { get; } = Regex.Replace("""
        $ErrorActionPreference = 'Stop';
        $service = Get-CimInstance Win32_Service -Filter 'Name = ''RemoteRegistry''';
        if (!$service) { throw 'RemoteRegistry: ?' };
        if ($service.State -ne 'Running') {
            $off = $service.StartMode -eq 'Disabled';
            if ($off) { Set-Service RemoteRegistry -StartupType Manual };
            try { Start-Service RemoteRegistry } finally { if ($off) { Set-Service RemoteRegistry -StartupType Disabled } }
        };
        (Get-Service RemoteRegistry).WaitForStatus('Running', [TimeSpan]::FromSeconds(20));
        'Running'
        """, @"\s*\n\s*", " ").Trim();

    /// <summary>
    /// The names under which Registry Editor is asked for the target, one after the other. In a domain it looks the name up
    /// in the directory, which knows the short name best; the address works without any directory. The short name is left
    /// out when it does not lead to the target: another domain can have a computer of the same name.
    /// </summary>
    public static async Task<string[]> NamesAsync(InventoryEndpoint target, CancellationToken cancellation, IInventoryDns? dns = null)
    {
        if (IPAddress.TryParse(target.Fqdn, out _)) return [target.Fqdn];
        string[] certain = [target.Fqdn, target.Address.ToString()];
        var brief = target.Fqdn.Split('.')[0];
        return brief != target.Fqdn && await IsTargetAsync(target, brief, cancellation, dns) ? [brief, .. certain] : certain;
    }

    /// <summary>
    /// Whether a name leads to the target and nowhere else. Registry Editor shows the name that the directory gave it, which
    /// can be another one than it was asked for.
    /// </summary>
    public static async Task<bool> IsTargetAsync(InventoryEndpoint target, string name, CancellationToken cancellation, IInventoryDns? dns = null)
    {
        if (IPAddress.TryParse(name, out var address)) return address.Equals(target.Address);
        if (Target.Parse(name) is null) return false;
        try { await TargetResolver.VerifyAsync(new(name, target.Address), cancellation, dns); return true; }
        catch (Exception e) when (e is InventoryNameException or TimeoutException) { return false; }
    }
}
