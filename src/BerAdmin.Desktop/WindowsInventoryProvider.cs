using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using BerAdmin.Core;
using Microsoft.Win32;

namespace BerAdmin.Desktop;

internal sealed class InventoryFailure(string key) : Exception
{
    public string Key { get; } = key;
}

internal sealed class WindowsInventoryProvider : IInventoryProvider, IListProvider
{
    public async Task<MachineInventory> ReadAsync(InventoryEndpoint endpoint, CancellationToken cancellation)
        => MachineInventory.Parse(await RunAsync(endpoint, "Overview", cancellation));

    public async Task<ListPage> ReadListAsync(InventoryEndpoint endpoint, ListKind kind, CancellationToken cancellation)
    {
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        return ListPage.Parse(kind, await RunAsync(endpoint, kind.ToString(), cancellation));
    }

    /// <summary>
    /// Windows clients ship without an execution policy, which blocks every script file, this verified one included.
    /// Only then is the child process started with RemoteSigned. A policy that someone chose decides for itself, and
    /// Group Policy outranks the parameter anyway.
    /// </summary>
    private static bool HasDefaultScriptPolicy()
    {
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        {
            using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\PowerShell\1\ShellIds\Microsoft.PowerShell");
            if (key?.GetValue("ExecutionPolicy") is not null) return false;
        }
        return true;
    }

    private static async Task<string> RunAsync(InventoryEndpoint endpoint, string section, CancellationToken cancellation)
    {
        var script = Path.Combine(AppContext.BaseDirectory, "ReadInventory.ps1");
        var systemDirectory = Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Sysnative")
            : Environment.SystemDirectory;
        var shell = Path.Combine(systemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        if (!File.Exists(shell) || !File.Exists(script)) throw new InventoryFailure("InvPrereq");

        // Keep a read-only sharing lock until the Windows child has finished using this file.
        using var locked = new FileStream(script, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var expected = typeof(WindowsInventoryProvider).Assembly.GetManifestResourceStream("BerAdmin.FixedInventory");
        if (expected is null || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(locked), SHA256.HashData(expected)))
            throw new InventoryFailure("InvPrereq");

        var start = new ProcessStartInfo(shell)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8,
            RedirectStandardError = true
        };
        foreach (var arg in new[] { "-NoLogo", "-NoProfile", "-NonInteractive" }) start.ArgumentList.Add(arg);
        if (HasDefaultScriptPolicy())
            foreach (var arg in new[] { "-ExecutionPolicy", "RemoteSigned" }) start.ArgumentList.Add(arg);
        foreach (var arg in new[] { "-File", script, "-Name", endpoint.Fqdn, "-ExpectedAddress", endpoint.Address.ToString(), "-Section", section })
            start.ArgumentList.Add(arg);
        cancellation.ThrowIfCancellationRequested();
        using var process = new Process { StartInfo = start };
        try { process.Start(); }
        catch (Win32Exception) { throw new InventoryFailure("InvPrereq"); }
        void Stop()
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { /* Already exited. */ }
            catch (Win32Exception) { /* Exit can race termination on Windows. */ }
        }
        using var registration = cancellation.Register(Stop);
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(cancellation);
            var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, cancellation);
            await Task.WhenAll(output, errors, process.WaitForExitAsync(cancellation)).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
                throw new InventoryFailure(process.ExitCode switch
                {
                    5 => "PermissionDenied", 6 => "AuthenticationFailed", 7 => "InvChannel", 9 when section == "BitLocker" => "BitLockerProvider",
                    9 when section is "SystemEvents" or "ApplicationEvents" => "EventsProvider",
                    9 => "ProviderFailed", 10 => "InventoryDns",
                    11 when section == "ConfigMgr" => "ConfigMgrMissing", 11 when section == "BigFix" => "BigFixMissing",
                    12 => "BitLockerStatusFailed", 13 => "EventChannelMissing",
                    _ => "InvPrereq"
                });
            return await output;
        }
        finally { Stop(); }
    }
}
