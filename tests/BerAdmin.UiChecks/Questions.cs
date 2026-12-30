using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

internal static partial class Acceptance
{
    /// <summary>
    /// Answers no to whatever Windows itself asks in the name of these checks: whether the other computer is the right one,
    /// or for another password. Such a question holds up the thread that waits for it, so this one has its own.
    /// </summary>
    internal sealed class Questions : IDisposable
    {
        private readonly HashSet<IntPtr> before = Windows(), seen = [];
        private readonly StringBuilder said = new();
        private volatile bool done;

        public Questions() => new Thread(() =>
        {
            while (!done)
            {
                Thread.Sleep(1000);
                foreach (var window in Windows().Except(before).Where(IsQuestion))
                {
                    if (seen.Add(window)) lock (said) said.Append(Shown(window)).Append("; ");
                    _ = PostMessage(window, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
                }
            }
        }) { IsBackground = true }.Start();

        /// <summary>What was asked.</summary>
        public string Said { get { lock (said) return said.ToString(); } }

        public void Dispose() => done = true;
    }

    private static bool IsQuestion(IntPtr window) => Owner(window) == "CredentialUIBroker" || Class(window) == "#32770" && Owner(window) == Process.GetCurrentProcess().ProcessName;

    private static string Class(IntPtr window)
    {
        var name = new StringBuilder(256);
        _ = GetClassName(window, name, name.Capacity);
        return name.ToString();
    }

    private static string Owner(IntPtr window)
    {
        _ = GetWindowThreadProcessId(window, out var process);
        try { using var owner = Process.GetProcessById(process); return owner.ProcessName; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return ""; }
    }

    /// <summary>A window with everything that can be read in it.</summary>
    private static string Shown(IntPtr window) => $"'{Title(window)}' of {Owner(window)} ({Class(window)}): {string.Join(" / ", Labels(window).Distinct().Take(20))}";

    /// <summary>For a check that does not come back: what there is on the screen.</summary>
    internal static string Screen() => string.Join(Environment.NewLine, Windows().Select(w => "  " + Shown(w)));

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
}
