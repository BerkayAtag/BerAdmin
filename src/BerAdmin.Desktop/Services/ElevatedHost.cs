using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BerAdmin.Core;
using Microsoft.Win32.SafeHandles;

namespace BerAdmin.Desktop;

/// <summary>
/// Ready commands of this computer that need an administrator. Windows shows its prompt and starts BerAdmin a second time,
/// without a window; that one runs a single command of the catalog and hands over what it prints. It takes the name of a
/// command and nothing else, so nobody can have it run something of their own.
/// </summary>
internal static class ElevatedHost
{
    public const string Argument = "--elevated";

    /// <returns>Null when the user has declined Windows' prompt.</returns>
    public static async Task<CommandResult?> RunAsync(ReadyCommand command, TimeSpan budget, IProgress<string> live, CancellationToken cancellation)
    {
        var name = "BerAdmin-" + Guid.NewGuid().ToString("N");
        using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var start = new ProcessStartInfo(TerminalHost.Own) { UseShellExecute = true, Verb = "runas", Arguments = $"{Argument} {command.Id} {name}", WindowStyle = ProcessWindowStyle.Hidden };
        Process? process;
        // The prompt keeps its caller waiting.
        try { process = await Task.Run(() => Process.Start(start), CancellationToken.None); }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { return null; }
        catch (Win32Exception e) when (LocalPolicy.Refuses(e)) { throw LocalPolicy.Failure(e, start.FileName); }
        using (process)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            limit.CancelAfter(TimeSpan.FromSeconds(30));
            try
            {
                await pipe.WaitForConnectionAsync(limit.Token);
                if (process is not null && (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var id) || id != process.Id)) throw new IOException("Another program has answered.");
                limit.CancelAfter(budget);
                var raw = new StringBuilder();
                var shown = Stopwatch.StartNew();
                using var reader = new StreamReader(pipe, new UTF8Encoding(false), leaveOpen: true);
                while (await reader.ReadLineAsync(limit.Token) is { } line)
                {
                    raw.Append(line).Append('\n');
                    if (RemoteScript.IsEnd(line)) break;
                    if (shown.ElapsedMilliseconds < 500) continue;
                    live.Report(RemoteScript.Read(raw.ToString(), command.ShowsProgress).Text);
                    shown.Restart();
                }
                var answer = RemoteScript.Read(raw.ToString(), command.ShowsProgress);
                return new(answer.Exit ?? -1, SessionLog.Trim(answer.Text));
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { throw new TimeoutException(); }
        }
    }

    /// <summary>Runs in the second BerAdmin, as administrator.</summary>
    public static int Run(string[] arguments)
    {
        if (arguments.Length != 3 || Toolbox.Commands.FirstOrDefault(c => c.Id == arguments[1] && c.NeedsElevation && !c.NeedsTarget) is not { } command) return 87;
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        // Whoever holds the other end learns who this is, and cannot act as it.
        using var pipe = new NamedPipeClientStream(".", arguments[2], PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        pipe.Connect(15000);
        using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        var gate = new object();
        void Say(string? line)
        {
            if (line is null) return;
            try { lock (gate) writer.WriteLine(line); } catch (IOException) { /* Nobody listens any more; see below. */ }
        }
        try
        {
            using var process = Process.Start(CommandRunner.Start(command.Plan()))!;
            process.OutputDataReceived += (_, e) => Say(e.Data);
            process.ErrorDataReceived += (_, e) => Say(e.Data);
            process.StandardInput.Close();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            // The other end closes when the user stops the command or BerAdmin ends.
            _ = Task.Run(async () =>
            {
                try { while (await pipe.ReadAsync(new byte[1]) > 0) { } } catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException) { }
                try { process.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
            });
            process.WaitForExit();
            Say(RemoteScript.EndLine(process.ExitCode));
            return process.ExitCode;
        }
        catch (Win32Exception e)
        {
            Say(LocalPolicy.Refuses(e) ? $"{command.Program}: {e.Message} ({e.NativeErrorCode})" : e.Message);
            Say(RemoteScript.EndLine(e.NativeErrorCode));
            return e.NativeErrorCode;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int process);
}
