using System;
using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace BerAdmin.Desktop;

/// <summary>A command line that runs for a window of BerAdmin.</summary>
internal interface ITerminal : IDisposable
{
    /// <summary>What it writes, with the control sequences of a terminal. Comes on any thread; what was written before somebody listens is kept.</summary>
    void Listen(Action<string> output);
    /// <summary>Ends with the exit code of the program.</summary>
    Task<int> Ended { get; }
    void Send(string keys);
    void Resize(int columns, int rows);
}

/// <summary>
/// The other half of a command window. Windows lends a console only to the program that starts the command line, and that
/// program has to be signed in with the chosen account. So BerAdmin starts itself once more, without a window and as that
/// account on the network; there it holds the console and passes on what is typed and what is written.
/// </summary>
internal static class TerminalHost
{
    public const string Argument = "--terminal";
    private const string Line = "BERADMIN_SHELL";
    internal const string Started = "started", Refused = "refused ";
    private const byte Keys = 1, Size = 2;

    /// <summary>The checks run from a program of their own, with BerAdmin beside it.</summary>
    public static string Own { get; } = Path.Combine(AppContext.BaseDirectory, "BerAdmin.Desktop.exe") is var beside && File.Exists(beside) ? beside : Environment.ProcessPath!;

    /// <summary>The program that is to run is told in a variable: together with an account Windows takes a short command line only.</summary>
    public static ProcessStartInfo Start(ProcessStartInfo program, int columns, int rows)
    {
        var start = new ProcessStartInfo(Own)
        {
            Arguments = $"{Argument} {columns} {rows}", UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.Environment.Clear();
        foreach (var (name, value) in program.Environment) start.Environment[name] = value;
        start.Environment[Line] = $"\"{program.FileName}\" {program.Arguments}";
        return start;
    }

    public static void Send(Stream to, string keys) => Send(to, Keys, Encoding.UTF8.GetBytes(keys));
    public static void Resize(Stream to, int columns, int rows)
    {
        var size = new byte[4];
        BinaryPrimitives.WriteInt16LittleEndian(size, (short)columns);
        BinaryPrimitives.WriteInt16LittleEndian(size.AsSpan(2), (short)rows);
        Send(to, Size, size);
    }

    private static void Send(Stream to, byte kind, byte[] content)
    {
        var whole = new byte[5 + content.Length];
        whole[0] = kind;
        BinaryPrimitives.WriteInt32LittleEndian(whole.AsSpan(1), content.Length);
        content.CopyTo(whole, 5);
        to.Write(whole);
        to.Flush();
    }

    /// <summary>Runs in the second BerAdmin.</summary>
    public static int Run(string[] arguments)
    {
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        using var said = new StreamWriter(Console.OpenStandardError()) { AutoFlush = true };
        var line = Environment.GetEnvironmentVariable(Line);
        Environment.SetEnvironmentVariable(Line, null);
        if (line is null || arguments.Length != 3 || !short.TryParse(arguments[1], out var columns) || !short.TryParse(arguments[2], out var rows)) return 87;

        if (!CreatePipe(out var typedOut, out var typedIn, IntPtr.Zero, 0) || !CreatePipe(out var writtenOut, out var writtenIn, IntPtr.Zero, 0)) return Say(said, Marshal.GetLastWin32Error());
        var made = CreatePseudoConsole(new(columns, rows), typedOut, writtenIn, 0, out var console);
        // The console has handles of its own now.
        typedOut.Dispose();
        writtenIn.Dispose();
        if (made != 0) return Say(said, made & 0xffff);

        var written = new Thread(() => Pass(writtenOut, output)) { IsBackground = true };
        written.Start();
        if (!Begin(line, console, out var process, out var problem))
        {
            ClosePseudoConsole(console);
            return Say(said, problem);
        }
        said.WriteLine(Started);

        var gate = new object();
        var open = true;
        void Close()
        {
            lock (gate) { if (!open) return; open = false; }
            // Ends whatever is still attached to it, and with it the session on the target.
            ClosePseudoConsole(console);
        }
        new Thread(() =>
        {
            using var keys = new FileStream(typedIn, FileAccess.Write, 0);
            try
            {
                var head = new byte[5];
                while (input.ReadAtLeast(head, 5, throwOnEndOfStream: false) == 5)
                {
                    var content = new byte[BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(1))];
                    input.ReadExactly(content);
                    if (head[0] == Keys) keys.Write(content);
                    else lock (gate) if (open) _ = ResizePseudoConsole(console, new(BinaryPrimitives.ReadInt16LittleEndian(content), BinaryPrimitives.ReadInt16LittleEndian(content.AsSpan(2))));
                }
            }
            catch (IOException) { /* One of the two ends has gone. */ }
            // The window was closed, or BerAdmin has ended.
            Close();
            if (WaitForSingleObject(process, 5000) != 0) TerminateProcess(process, 1);
        }) { IsBackground = true }.Start();

        _ = WaitForSingleObject(process, -1);
        _ = GetExitCodeProcess(process, out var code);
        // Closing hands over what is left on the screen; the thread has read it all when its pipe breaks.
        Close();
        written.Join(5000);
        return code;
    }

    private static int Say(StreamWriter said, int code)
    {
        said.WriteLine(Refused + code);
        return code == 0 ? 1 : code;
    }

    private static void Pass(SafeFileHandle from, Stream to)
    {
        using var source = new FileStream(from, FileAccess.Read, 0);
        var part = new byte[16 * 1024];
        try
        {
            for (int count; (count = source.Read(part)) > 0;)
            {
                // Reading goes on without a listener: the console does not close before its last words are taken.
                try { to.Write(part, 0, count); to.Flush(); } catch (IOException) { }
            }
        }
        catch (IOException) { /* The console is closed. */ }
    }

    private static bool Begin(string line, IntPtr console, out SafeProcessHandle process, out int problem)
    {
        process = new();
        var size = IntPtr.Zero;
        _ = InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
        var list = Marshal.AllocHGlobal(size);
        try
        {
            if (!InitializeProcThreadAttributeList(list, 1, 0, ref size) || !UpdateProcThreadAttribute(list, 0, 0x20016 /* the pseudo console */, console, IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
            { problem = Marshal.GetLastWin32Error(); return false; }
            // With empty handles given on purpose the program takes those of its console, not the pipes to BerAdmin.
            var start = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Flags = 0x100, Attributes = list };
            if (!CreateProcess(null, new StringBuilder(line), IntPtr.Zero, IntPtr.Zero, false, 0x80000 /* extended start information */, IntPtr.Zero, Environment.SystemDirectory, ref start, out var made))
            { problem = Marshal.GetLastWin32Error(); return false; }
            CloseHandle(made.Thread);
            process = new(made.Process, true);
            problem = 0;
            return true;
        }
        finally { Marshal.FreeHGlobal(list); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Coordinates(short columns, short rows) { public readonly short Columns = columns, Rows = rows; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public string? Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, More;
        public IntPtr MoreData, Input, Output, Error, Attributes;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation { public IntPtr Process, Thread; public int ProcessId, ThreadId; }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, IntPtr security, int size);
    [DllImport("kernel32.dll")]
    private static extern int CreatePseudoConsole(Coordinates size, SafeFileHandle input, SafeFileHandle output, int flags, out IntPtr console);
    [DllImport("kernel32.dll")]
    private static extern int ResizePseudoConsole(IntPtr console, Coordinates size);
    [DllImport("kernel32.dll")]
    private static extern void ClosePseudoConsole(IntPtr console);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(IntPtr list, int flags, nint attribute, IntPtr value, nint size, IntPtr previous, IntPtr returned);
    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(string? program, StringBuilder line, IntPtr process, IntPtr thread, bool inherit, int flags, IntPtr environment, string folder, ref StartupInfo start, out ProcessInformation made);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")]
    private static extern int WaitForSingleObject(SafeProcessHandle process, int milliseconds);
    [DllImport("kernel32.dll")]
    private static extern bool GetExitCodeProcess(SafeProcessHandle process, out int code);
    [DllImport("kernel32.dll")]
    private static extern bool TerminateProcess(SafeProcessHandle process, int code);
}

/// <summary>BerAdmin's end of it.</summary>
internal sealed class Terminal : ITerminal
{
    private readonly Process host;
    private readonly object gate = new();
    private readonly StringBuilder waiting = new();
    private readonly TaskCompletionSource<int> ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Action<string>? listener;

    private Terminal(Process host) => this.host = host;
    public Task<int> Ended => ended.Task;

    /// <param name="start">Starts the second BerAdmin, signed in with the account.</param>
    /// <exception cref="Win32Exception">The program could not be started there.</exception>
    public static async Task<Terminal> OpenAsync(Func<Process> start, CancellationToken cancellation)
    {
        var host = start();
        try
        {
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            budget.CancelAfter(TimeSpan.FromSeconds(30));
            string? word;
            try { word = await host.StandardError.ReadLineAsync(budget.Token); }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { throw new TimeoutException(); }
            if (word != TerminalHost.Started)
            {
                if (word?.StartsWith(TerminalHost.Refused, StringComparison.Ordinal) == true && int.TryParse(word[TerminalHost.Refused.Length..], out var code)) throw new Win32Exception(code);
                await host.WaitForExitAsync(budget.Token);
                throw new Win32Exception(host.ExitCode);
            }
            var made = new Terminal(host);
            _ = made.ReadAsync();
            return made;
        }
        catch
        {
            try { host.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
            host.Dispose();
            throw;
        }
    }

    private async Task ReadAsync()
    {
        // A letter can be cut in two between one part and the next.
        var decoder = Encoding.UTF8.GetDecoder();
        var part = new byte[16 * 1024];
        var letters = new char[Encoding.UTF8.GetMaxCharCount(part.Length)];
        try
        {
            for (int count; (count = await host.StandardOutput.BaseStream.ReadAsync(part)) > 0;)
            {
                var text = new string(letters, 0, decoder.GetChars(part, 0, count, letters, 0));
                lock (gate) { if (listener is null) waiting.Append(text); else listener(text); }
            }
            await host.WaitForExitAsync();
            ended.TrySetResult(host.ExitCode);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { ended.TrySetResult(1); }
    }

    public void Listen(Action<string> output)
    {
        lock (gate)
        {
            listener = output;
            if (waiting.Length > 0) output(waiting.ToString());
            waiting.Clear();
        }
    }

    public void Send(string keys) => Tell(to => TerminalHost.Send(to, keys));
    public void Resize(int columns, int rows) => Tell(to => TerminalHost.Resize(to, columns, rows));

    private void Tell(Action<Stream> what)
    {
        try { lock (host) what(host.StandardInput.BaseStream); }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { /* It has just ended. */ }
    }

    /// <summary>The second BerAdmin notices that nobody is there any more and ends the session on the target.</summary>
    public void Dispose()
    {
        try { host.StandardInput.Close(); } catch (Exception e) when (e is IOException or InvalidOperationException) { }
        _ = EndAsync();
    }

    private async Task EndAsync()
    {
        try
        {
            if (await Task.WhenAny(ended.Task, Task.Delay(TimeSpan.FromSeconds(12))) != ended.Task) host.Kill(entireProcessTree: true);
            await ended.Task;
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
        host.Dispose();
    }
}
