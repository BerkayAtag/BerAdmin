using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using BerAdmin.Core;
using Microsoft.Win32.SafeHandles;

namespace BerAdmin.Desktop;

/// <summary>Who does the work.</summary>
/// <param name="Id">The number under which Windows knows the account.</param>
internal sealed record HostIdentity(string Id, string Name, bool IsAdministrator);

internal interface IHost
{
    HostIdentity Who();
    /// <param name="line">Receives each line as soon as it is printed.</param>
    /// <param name="system">As the computer's own SYSTEM account.</param>
    void Run(string body, bool unicode, bool system, Action<string> line, CancellationToken cancellation);
    /// <summary>Runs a script that the user has written. See <see cref="UserScript.ToOutput"/>.</summary>
    void RunScript(string script, int columns, Action<string> line, CancellationToken cancellation);
    /// <summary>Opens one of Windows' own tools.</summary>
    void OpenTool(string id);
    void OpenShell(HandoffKind kind);
}

/// <summary>One command line, for a pane of the other BerAdmin.</summary>
internal interface IShell : IDisposable
{
    /// <returns>The exit code, once it has ended.</returns>
    int Run(HandoffKind kind, int columns, int rows, Action<bool> opened, Action<string> written, CancellationToken cancellation);
    void Send(string keys);
    void Resize(int columns, int rows);
}

/// <summary>
/// Work on this computer as the chosen account. Windows ignores another account on the way from a computer to itself, so
/// BerAdmin starts a second time, without a window and signed in as that account, and does there what the pages ask for.
/// An administrator gets all rights only through Windows' own prompt; a program between the two shows it. The password goes
/// to Windows directly, and only the BerAdmin that has asked can talk to the second one.
/// </summary>
internal static class AccountHost
{
    public const string Argument = "--account", Door = "--account-door";
    private const string Opened = "opened ", Refused = "refused ";
    private const int Declined = 1223;

    /// <param name="window">The window of the user, to which Windows' prompt belongs.</param>
    /// <param name="step">Receives the key of the step that starts.</param>
    /// <exception cref="Win32Exception"/>
    /// <exception cref="RemoteFailure"/>
    public static async Task<WireClient> OpenAsync(NetworkSignIn signIn, IntPtr window, Action<string> step, CancellationToken cancellation)
    {
        step("StepHereSignIn");
        // A directory that does not answer keeps this waiting.
        var (id, limited) = await Task.Run(signIn.Identify, CancellationToken.None).WaitAsync(cancellation);
        step("StepHereStart");
        var name = "BerAdmin-" + Guid.NewGuid().ToString("N");
        var pipe = NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 1 << 16, 1 << 16, Open(id));
        try
        {
            using var started = await Task.Run(() => Start(signIn, id, string.Join(' ', limited ? Door : Argument, name, Environment.ProcessId, window)), CancellationToken.None);
            try
            {
                var host = started.Id;
                if (limited)
                {
                    // The prompt comes to the front when it is this window that lets it.
                    AllowSetForegroundWindow(started.Id);
                    step("StepConsent");
                    host = await AnswerAsync(started, cancellation);
                    step("StepHereStart");
                }
                using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                budget.CancelAfter(TimeSpan.FromSeconds(60));
                try { await pipe.WaitForConnectionAsync(budget.Token); }
                catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { throw new RemoteFailure("HereFailed", 1460, new Win32Exception(1460).Message); }
                if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var client) || client != host) throw new RemoteFailure("HereFailed", 5, "Another program has answered.");
            }
            catch
            {
                try { started.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { /* It has ended by itself. */ }
                throw;
            }
            var made = new WireClient(pipe, Restore);
            // Another administrator's password in Windows' prompt would make it somebody else.
            if (await Task.Run(() => made.Make<IHost>().Who()).WaitAsync(cancellation) is var who && who.Id != id.Value) throw new RemoteFailure("HereOther", 0, who.Name);
            return made;
        }
        catch
        {
            pipe.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Only the account may come in, and only from this computer. Administrators may too: when Windows' prompt was answered
    /// with another one, that shows here, and nothing is asked of it.
    /// </summary>
    private static PipeSecurity Open(SecurityIdentifier account)
    {
        using var me = WindowsIdentity.GetCurrent();
        var rules = new PipeSecurity();
        rules.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        rules.AddAccessRule(new(me.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        foreach (var other in new[] { account, new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) })
            rules.AddAccessRule(new(other, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
        return rules;
    }

    private static Process Start(NetworkSignIn signIn, SecurityIdentifier account, string arguments)
    {
        Process Begin()
        {
            var start = new ProcessStartInfo(TerminalHost.Own, arguments)
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            signIn.ApplyAlone(start);
            return Process.Start(start)!;
        }
        try { return Begin(); }
        catch (Win32Exception e) when (e.NativeErrorCode is 2 or 3 or 5)
        {
            // BerAdmin lies in a folder of its own user, which is closed to others.
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            try
            {
                var rules = folder.GetAccessControl(AccessControlSections.Access);
                rules.AddAccessRule(new(account, FileSystemRights.ReadAndExecute, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                folder.SetAccessControl(rules);
                return Begin();
            }
            catch (Exception again) when (again is UnauthorizedAccessException or IOException or InvalidOperationException or Win32Exception { NativeErrorCode: 2 or 3 or 5 })
            {
                throw new RemoteFailure("HereUnreadable", e.NativeErrorCode, folder.FullName);
            }
        }
    }

    /// <summary>What Windows' prompt was answered with.</summary>
    /// <returns>The number of the program that works for this one.</returns>
    private static async Task<int> AnswerAsync(Process door, CancellationToken cancellation)
    {
        var said = await door.StandardOutput.ReadLineAsync(cancellation) ?? "";
        if (said.StartsWith(Opened, StringComparison.Ordinal)) return int.Parse(said[Opened.Length..], CultureInfo.InvariantCulture);
        if (!said.StartsWith(Refused, StringComparison.Ordinal))
        {
            await door.WaitForExitAsync(cancellation);
            throw new RemoteFailure("HereFailed", door.ExitCode, await door.StandardError.ReadToEndAsync(cancellation));
        }
        var code = int.Parse(said[Refused.Length..], CultureInfo.InvariantCulture);
        throw code == Declined ? new RemoteFailure("HereDeclined") : new Win32Exception(code);
    }

    // ----- In the second BerAdmin.

    /// <summary>Has Windows ask the user, and starts the one that does the work.</summary>
    public static int RunDoor(string[] arguments)
    {
        if (arguments.Length != 4 || !long.TryParse(arguments[3], out var window)) return 87;
        using var said = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        var ask = new ShellExecution
        {
            Size = Marshal.SizeOf<ShellExecution>(), Mask = 0x40 /* hands over the process */ | 0x400 /* shows no message of its own */ | 0x100 /* waits until it is done */,
            Window = (IntPtr)window, Verb = "runas", File = Environment.ProcessPath!, Parameters = string.Join(' ', Argument, arguments[1], arguments[2], arguments[3]), Folder = Environment.SystemDirectory
        };
        if (!ShellExecuteEx(ref ask))
        {
            var code = Marshal.GetLastWin32Error();
            said.WriteLine(Refused + code.ToString(CultureInfo.InvariantCulture));
            return code;
        }
        using var process = new SafeProcessHandle(ask.Process, true);
        said.WriteLine(Opened + GetProcessId(process).ToString(CultureInfo.InvariantCulture));
        return 0;
    }

    /// <summary>Does what the first BerAdmin asks for, until that one has gone.</summary>
    public static int Run(string[] arguments)
    {
        if (arguments.Length != 4 || !int.TryParse(arguments[2], out var asks)) return 87;
        // Whoever holds the other end learns who this is, and cannot act as it.
        using var pipe = new NamedPipeClientStream(".", arguments[1], PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        try { pipe.Connect(30_000); }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException) { return 1; }
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var server) || server != asks) return 5;
        // Each call holds a thread, and some of them take long.
        ThreadPool.SetMinThreads(64, 64);
        Wire.Serve(pipe, new Dictionary<Type, Func<object>>
        {
            [typeof(IHost)] = () => new Host(), [typeof(IShell)] = () => new Shell(), [typeof(IFiles)] = () => new OwnFiles(), [typeof(INative)] = () => new OwnNative(null)
        }, Describe);
        return 0;
    }

    private sealed class Host : IHost
    {
        public HostIdentity Who()
        {
            using var me = WindowsIdentity.GetCurrent();
            return new(me.User!.Value, me.Name, new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator));
        }

        public void Run(string body, bool unicode, bool system, Action<string> line, CancellationToken cancellation)
        {
            if (system) SystemScript.Run(body, unicode, line, cancellation);
            else LocalScript.RunAsync(body, unicode, line, cancellation).GetAwaiter().GetResult();
        }

        public void RunScript(string script, int columns, Action<string> line, CancellationToken cancellation) =>
            LocalScript.RunOwnAsync(script, columns, line, cancellation).GetAwaiter().GetResult();

        public void OpenTool(string id) => CommandRunner.Open(Toolbox.Tools.First(t => t.Id == id));
        public void OpenShell(HandoffKind kind) => LocalShell.Open(kind);
    }

    private sealed class Shell : IShell
    {
        private Terminal? terminal;

        public int Run(HandoffKind kind, int columns, int rows, Action<bool> opened, Action<string> written, CancellationToken cancellation)
        {
            using var made = LocalShell.OpenAsync(kind, columns, rows, cancellation).GetAwaiter().GetResult();
            terminal = made;
            opened(true);
            made.Listen(written);
            made.Ended.Wait(cancellation);
            return made.Ended.Result;
        }

        public void Send(string keys) => terminal?.Send(keys);
        public void Resize(int columns, int rows) => terminal?.Resize(columns, rows);
        public void Dispose() => terminal?.Dispose();
    }

    // ----- Failures on their way from one to the other.

    internal static WireFailure Describe(Exception error) => error switch
    {
        RemoteFailure failure => new("Known " + failure.Key, failure.Code, failure.Message),
        Win32Exception windows => new("Windows", windows.NativeErrorCode, windows.Message),
        UnauthorizedAccessException => new("Access", 5, error.Message),
        NotSupportedException => new("Unsupported", 50, error.Message),
        IOException => new("File", error.HResult, error.Message),
        TimeoutException => new("Time", 0, ""),
        _ => new("Other", error.HResult, error.GetType().Name + ": " + error.Message)
    };

    internal static Exception Restore(WireFailure failure) => failure.Kind switch
    {
        "Windows" => new Win32Exception(failure.Code, failure.Message),
        "Access" => new UnauthorizedAccessException(failure.Message),
        "Unsupported" => new NotSupportedException(failure.Message),
        "File" => new IOException(failure.Message, failure.Code),
        "Time" => new TimeoutException(),
        "Other" => new RemoteFailure("NativeFailed", failure.Code, failure.Message),
        var known => new RemoteFailure(known[6..], failure.Code, failure.Message)
    };

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellExecution
    {
        public int Size;
        public uint Mask;
        public IntPtr Window;
        public string Verb, File, Parameters, Folder;
        public int Show;
        public IntPtr Instance, Items;
        public string? Class;
        public IntPtr Key;
        public uint HotKey;
        public IntPtr Icon, Process;
    }

    [DllImport("shell32.dll", EntryPoint = "ShellExecuteExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ShellExecuteEx(ref ShellExecution what);
    [DllImport("kernel32.dll")]
    private static extern int GetProcessId(SafeProcessHandle process);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int process);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int process);
    /// <param name="process">-1 for any.</param>
    [DllImport("user32.dll")]
    internal static extern bool AllowSetForegroundWindow(int process);
}
