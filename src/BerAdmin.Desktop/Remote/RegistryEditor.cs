using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BerAdmin.Desktop;

/// <param name="Name">The name under which Registry Editor reached the computer; null when it did not.</param>
/// <param name="Said">What a message of Registry Editor or of Windows' name search said last.</param>
/// <param name="Shown">The computer that Registry Editor itself names now; empty where its address bar is missing.</param>
/// <param name="Started">False when Windows did not let Registry Editor open at all.</param>
internal sealed record RegistryConnection(string? Name, string Said, string Shown = "", bool Started = true);

/// <summary>
/// Connects a Registry Editor that has just been started to another computer. It has no command-line option for that, so its
/// own menu command "Connect Network Registry" is used the way a person would: open it, enter the name, press OK. Only
/// windows of the one process are touched, by their numbers, which are the same in every language of Windows.
/// </summary>
internal sealed class RegistryEditor
{
    private const int ConnectCommand = 657, NameBox = 214, Ok = 1, Cancel = 2;
    private const int SetText = 0x000C, GetText = 0x000D, Command = 0x0111, Close = 0x0010;
    private const int TreeExpand = 0x1102, TreeNext = 0x110A, TreeSelect = 0x110B, First = 0, Sibling = 1, Selected = 9;
    private static readonly TimeSpan Opening = TimeSpan.FromSeconds(20), Searching = TimeSpan.FromSeconds(25);

    private readonly Process process;
    private IntPtr main;
    private IntPtr tree;

    private RegistryEditor(Process process) => this.process = process;

    /// <param name="names">Tried one after the other.</param>
    public static Task<RegistryConnection> ConnectAsync(Process process, IReadOnlyList<string> names, CancellationToken cancellation) =>
        new RegistryEditor(process).ConnectAsync(names, cancellation);

    private async Task<RegistryConnection> ConnectAsync(IReadOnlyList<string> names, CancellationToken cancellation)
    {
        // A dialog without the main window is the message that a policy forbids registry tools.
        await Until(() => (main = Windows().FirstOrDefault(w => Class(w) == "RegEdit_RegEdit")) != 0 || Dialogs().Length > 0 || process.HasExited, Opening, cancellation);
        if (main == 0)
        {
            var message = string.Join(" ", Dialogs().Select(Read));
            foreach (var dialog in Dialogs()) Post(dialog, Command, Cancel);
            return new(null, message, Started: false);
        }
        await Until(() => (tree = Children(main).FirstOrDefault(c => Class(c) == "SysTreeView32")) != 0, Opening, cancellation);

        var said = "";
        foreach (var name in names)
        {
            var (before, address) = (Roots(), Address());
            var picker = await PickAsync(name, press: true, cancellation);
            if (picker == 0) continue;
            await Until(() => Roots().Length > before.Length || Dialogs().Any(d => d != picker) || Dialogs().Length == 0 && Waited(ref quiet), Searching, cancellation);
            if (Roots().Except(before).FirstOrDefault() is var found && found != 0)
            {
                // It may add that some keys are out of reach; the computer is there all the same.
                foreach (var dialog in Dialogs()) Post(dialog, Command, Ok);
                await Until(() => Dialogs().Length == 0, TimeSpan.FromSeconds(3), cancellation);
                Show(found);
                await Until(() => Address() != address, TimeSpan.FromSeconds(3), cancellation);
                return new(name, said, Address().Split('\\', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "");
            }
            foreach (var dialog in Dialogs().Where(d => d != picker).ToArray())
            {
                if (Read(dialog) is { Length: > 0 } text) said = text;
                Post(dialog, Command, Cancel);
                Post(dialog, Close, 0);
            }
            await Until(() => Dialogs().All(d => d == picker), TimeSpan.FromSeconds(3), cancellation);
            Post(picker, Command, Cancel);
            await Until(() => Dialogs().Length == 0, TimeSpan.FromSeconds(10), cancellation);
        }
        // The question stays open with the name in it. Without it the window would show this computer's own registry, and
        // somebody could take that for the target's.
        if (Dialogs().Length == 0) await PickAsync(names[0], press: false, cancellation);
        SetForegroundWindow(main);
        return new(null, said);
    }

    // The search window closes a moment before the computer appears or a message says why not.
    private Stopwatch? quiet;
    private static bool Waited(ref Stopwatch? since) => (since ??= Stopwatch.StartNew()).Elapsed > TimeSpan.FromSeconds(12);

    private async Task<IntPtr> PickAsync(string name, bool press, CancellationToken cancellation)
    {
        quiet = null;
        Post(main, Command, ConnectCommand);
        IntPtr picker = 0, box = 0;
        await Until(() => (picker = Dialogs().FirstOrDefault(d => (box = Children(d).FirstOrDefault(c => GetDlgCtrlID(c) == NameBox)) != 0)) != 0, Opening, cancellation);
        if (picker == 0) return 0;
        await Until(() => { Send(box, SetText, 0, name); return Text(box) == name; }, TimeSpan.FromSeconds(5), cancellation);
        if (press) Post(picker, Command, Ok);
        return picker;
    }

    /// <summary>The computers at the top of the tree: this one first, then every connected one.</summary>
    private IntPtr[] Roots()
    {
        var found = new List<IntPtr>();
        for (var item = Send(tree, TreeNext, First, 0); item != 0 && found.Count < 50; item = Send(tree, TreeNext, Sibling, item)) found.Add(item);
        return [.. found];
    }

    private void Show(IntPtr item)
    {
        foreach (var other in Roots().Where(r => r != item)) Send(tree, TreeExpand, 1, other);
        Send(tree, TreeSelect, Selected, item);
        Send(tree, TreeExpand, 2, item);
        SetForegroundWindow(main);
    }

    /// <summary>What the address bar shows: the computer whose registry is open, and the key.</summary>
    private string Address() => Children(main).Where(c => Class(c) == "Edit").Select(Text).FirstOrDefault() ?? "";

    internal static string Address(Process process)
    {
        var editor = new RegistryEditor(process);
        editor.main = editor.Windows().FirstOrDefault(w => Class(w) == "RegEdit_RegEdit");
        return editor.Address();
    }

    private static async Task Until(Func<bool> done, TimeSpan budget, CancellationToken cancellation)
    {
        var clock = Stopwatch.StartNew();
        while (!done() && clock.Elapsed < budget) await Task.Delay(100, cancellation);
    }

    private IntPtr[] Windows()
    {
        var found = new List<IntPtr>();
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var owner);
            if (owner == process.Id && IsWindowVisible(window)) found.Add(window);
            return true;
        }, 0);
        return [.. found];
    }

    private IntPtr[] Dialogs() => Windows().Where(w => Class(w) == "#32770").ToArray();

    private static IntPtr[] Children(IntPtr parent)
    {
        var found = new List<IntPtr>();
        if (parent != 0) EnumChildWindows(parent, (window, _) => { found.Add(window); return true; }, 0);
        return [.. found];
    }

    /// <summary>The text of a message, without its buttons.</summary>
    private static string Read(IntPtr dialog) => string.Join(" ", Children(dialog).Where(c => Class(c) == "Static" && IsWindowVisible(c)).Select(Text).Where(t => t.Trim().Length > 0)).ReplaceLineEndings(" ").Trim();

    private static string Class(IntPtr window)
    {
        var name = new StringBuilder(256);
        return GetClassName(window, name, name.Capacity) > 0 ? name.ToString() : "";
    }

    private static string Text(IntPtr window)
    {
        var text = new StringBuilder(2048);
        SendMessageTimeout(window, GetText, text.Capacity, text, 2, 2000, out _);
        return text.ToString();
    }

    // Another program's window may hang; it must not take BerAdmin along.
    private static IntPtr Send(IntPtr window, int message, nint first, nint second) =>
        SendMessageTimeout(window, message, first, second, 2, 5000, out var answer) == 0 ? 0 : answer;
    private static void Send(IntPtr window, int message, nint first, string text) => SendMessageTimeout(window, message, first, text, 2, 5000, out _);
    private static void Post(IntPtr window, int message, nint first) => PostMessage(window, message, first, 0);

    private delegate bool Visit(IntPtr window, IntPtr state);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Visit visit, IntPtr state);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, Visit visit, IntPtr state);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern int GetDlgCtrlID(IntPtr window);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int size);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool PostMessage(IntPtr window, int message, IntPtr first, IntPtr second);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")] private static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr first, IntPtr second, int flags, int budget, out IntPtr answer);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr first, StringBuilder second, int flags, int budget, out IntPtr answer);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr first, string second, int flags, int budget, out IntPtr answer);
}
