using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BerAdmin.Core;

namespace BerAdmin.Desktop;

public sealed record CommandResult(int ExitCode, string Output);

/// <summary>Runs catalog commands only, always by full System32 path.</summary>
public static class CommandRunner
{
    public static TimeSpan Timeout { get; } = TimeSpan.FromMinutes(3);

    public static string ProgramPath(string program) => program switch
    {
        "powershell.exe" => Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
        _ => Path.Combine(Environment.SystemDirectory, program)
    };

    /// <summary>
    /// Everything that BerAdmin asks is in the modules that come with Windows. Without this Windows PowerShell first goes
    /// through all others that are installed, each time anew, or finds those of PowerShell 7, which it cannot use.
    /// </summary>
    internal static void OwnModules(ProcessStartInfo start) =>
        start.Environment["PSModulePath"] = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\Modules");

    /// <summary>How the command is started, here or by the second BerAdmin that Windows has made an administrator.</summary>
    internal static ProcessStartInfo Start(CommandPlan plan)
    {
        var encoding = plan.Command.IsPowerShell ? new UTF8Encoding(false) : plan.Command.PrintsUnicode ? Encoding.Unicode : Encoding.GetEncoding((int)GetOEMCP());
        var start = new ProcessStartInfo(ProgramPath(plan.Command.Program))
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = encoding, StandardErrorEncoding = encoding
        };
        var arguments = plan.Arguments.ToArray();
        if (plan.Command.IsPowerShell)
        {
            OwnModules(start);
            arguments[^1] = "[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false); $ProgressPreference='SilentlyContinue'; " + arguments[^1];
        }
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return start;
    }

    public static async Task<CommandResult> RunAsync(CommandPlan plan, CancellationToken cancellation)
    {
        if (plan.Command.NeedsElevation) throw new InvalidOperationException("See ElevatedHost.");
        if (plan.Command.IsPortTest) return new(0, await PortTest.RunAsync(plan.Arguments, cancellation));
        var start = Start(plan);
        cancellation.ThrowIfCancellationRequested();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        budget.CancelAfter(Timeout);
        using var process = new Process { StartInfo = start };
        try { process.Start(); }
        catch (Win32Exception e) when (LocalPolicy.Refuses(e)) { throw LocalPolicy.Failure(e, start.FileName); }
        // Nothing is ever typed into a command; closing input answers any prompt with "no input".
        process.StandardInput.Close();
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(budget.Token);
            var errors = process.StandardError.ReadToEndAsync(budget.Token);
            await Task.WhenAll(output, errors, process.WaitForExitAsync(budget.Token));
            var text = (await output).TrimEnd();
            var error = (await errors).Trim();
            if (error.Length > 0) text = (text + Environment.NewLine + Environment.NewLine + error).Trim();
            return new(process.ExitCode, SessionLog.Trim(text));
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new TimeoutException();
        }
        finally
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
        }
    }

    public static void Open(LocalTool tool)
    {
        var folder = tool.Program == "regedit.exe"
            ? Environment.GetFolderPath(Environment.SpecialFolder.Windows) : Environment.SystemDirectory;
        // The shell shows the normal UAC prompt for tools that need it.
        var start = new ProcessStartInfo(Path.Combine(folder, tool.Program)) { UseShellExecute = true };
        if (tool.Argument is not null)
            start.ArgumentList.Add(Path.HasExtension(tool.Argument) ? Path.Combine(Environment.SystemDirectory, tool.Argument) : tool.Argument);
        using var process = Process.Start(start);
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetOEMCP();
}
