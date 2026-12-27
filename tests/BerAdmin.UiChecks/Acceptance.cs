// Drives the parts of the app that leave its own window: consoles on a target, Windows tools, inventory over WinRM
// and the commands that change settings. The machine is its own target; see tests/Initialize-AcceptanceTarget.ps1.
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using System.Windows.Threading;
using BerAdmin.Core;
using BerAdmin.Desktop;
using BerAdmin.Desktop.Views;
using Microsoft.Win32;

internal static class Acceptance
{
    private const string PolicyKey = @"SOFTWARE\Microsoft\PowerShell\1\ShellIds\Microsoft.PowerShell";
    private const string Closed = "No session on the target; press Enter.";
    private static Action<string, bool> check = null!;

    internal static void Run(Action<string, bool> report, string target)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
            throw new InvalidOperationException("Acceptance changes settings and closes windows. Disposable CI machines only.");
        check = report;
        // The app registers the console code pages in its own start-up.
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(App).TypeHandle);
        // The step runs in PowerShell 7. Its module path would follow into every Windows PowerShell window opened from here.
        Environment.SetEnvironmentVariable("PSModulePath", null);
        // Settings first: a Winsock reset at the end is the only step that wants a restart.
        ThroughPsExec(target);
        Inventory(target);
        Consoles(target);
        Misdirected();
        NoLocalPrompt();
        Tools();
        ChangingCommands();
    }

    private static T Wait<T>(Task<T> task) => task.GetAwaiter().GetResult();

    // ---- Inventory ----

    private static void Inventory(string target)
    {
        var endpoint = new InventoryEndpoint(target, Dns.GetHostAddresses(target).Single());
        string Provider()
        {
            try { Wait(Task.Run(() => new WindowsInventoryProvider().ReadAsync(endpoint, CancellationToken.None))); return "read"; }
            catch (InventoryFailure e) { return e.Key; }
        }
        // This machine has no domain, so Kerberos cannot succeed. What matters is that the script got as far as signing in.
        var outcome = Provider();
        Console.WriteLine("  inventory with the Windows default script policy: " + outcome);
        check("default script policy does not stop inventory", outcome is "InvChannel" or "AuthenticationFailed");
        foreach (var policy in new[] { "Restricted", "AllSigned" })
        {
            using (var key = Registry.LocalMachine.OpenSubKey(PolicyKey, writable: true)!) key.SetValue("ExecutionPolicy", policy);
            try { check("a chosen script policy is respected: " + policy, Provider() == "InvPrereq"); }
            finally { using var key = Registry.LocalMachine.OpenSubKey(PolicyKey, writable: true)!; key.DeleteValue("ExecutionPolicy"); }
        }

        // The same script over real WinRM, with the one change that lets a machine without a domain sign in.
        var script = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ReadInventory.ps1"));
        var copy = Path.Combine(Path.GetTempPath(), "ReadInventory-negotiate.ps1");
        File.WriteAllText(copy, script.Replace("-Authentication Kerberos", "-Authentication Negotiate"), new UTF8Encoding(true));
        // The certificate carries the full name only. A mismatch must stop the read, not send it to the other port.
        var (mismatch, _) = Execute("powershell.exe", Arguments(target.Split('.')[0], "Overview"));
        Console.WriteLine("  inventory with a certificate for another name: exit " + mismatch);
        check("certificate problem does not fall back to 5985", mismatch == 7);

        foreach (var port in new[] { 5986, 5985 })
        {
            if (port == 5985) PowerShell("Get-ChildItem WSMan:\\localhost\\Listener | Where-Object { $_.Keys -contains 'Transport=HTTPS' } | Remove-Item -Recurse -Force");
            foreach (var section in new[] { "Overview" }.Concat(Enum.GetNames<ListKind>())) Section(section, port);
            ThroughWinRm(target, port);
            // The certificate carries the full name only, so the short name belongs to the default listener.
            if (port == 5985) ThroughWinRm(target.Split('.')[0], port);
        }

        string[] Arguments(string name, string section) => ["-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", copy,
            "-Name", name, "-ExpectedAddress", endpoint.Address.ToString(), "-Section", section];

        void Section(string section, int port)
        {
            var clock = Stopwatch.StartNew();
            var (code, output) = Execute("powershell.exe", Arguments(endpoint.Fqdn, section));
            var name = $"inventory {section} over {port}";
            var seconds = clock.Elapsed.TotalSeconds.ToString("N1");
            if (code != 0)
            {
                Console.WriteLine($"  {name}: exit {code}, {seconds} s");
                // The management clients and, on some editions, BitLocker or RSoP are not there; the app has a message for each.
                check(name, section switch
                {
                    "ConfigMgr" or "BigFix" => code == 11, "BitLocker" => code is 9 or 12, "ComputerPolicy" => code == 9, _ => false
                });
                return;
            }
            try
            {
                if (section == "Overview")
                {
                    var data = MachineInventory.Parse(output);
                    Console.WriteLine($"  {name}: {data.Windows} {data.Version}, {data.Disks.Length} disks, {seconds} s");
                    check(name, data.Disks.Length > 0 && Environment.OSVersion.Version.ToString().StartsWith(data.Version));
                    return;
                }
                var kind = Enum.Parse<ListKind>(section);
                var page = ListPage.Parse(kind, output);
                Console.WriteLine($"  {name}: {page.Rows.Length} rows{(page.Truncated ? " (cut)" : "")}, {seconds} s; {page.Rows.FirstOrDefault()}");
                check(name, page.Rows.Length > 0 || kind is not (ListKind.Services or ListKind.Processes or ListKind.Applications or ListKind.ScheduledTasks));
            }
            catch (FormatException e) { check($"{name}: {e.Message}", false); }
        }
    }

    // ---- Consoles on the target ----

    private static void Consoles(string target)
    {
        var shortName = target.Split('.')[0];
        var address = Dns.GetHostAddresses(target).Single().ToString();
        check("administrative share answers under the target name", Directory.Exists($@"\\{target}\C$\Windows"));

        foreach (var input in new[] { target, shortName, address })
            foreach (var kind in Enum.GetValues<HandoffKind>())
            {
                if (kind is HandoffKind.PowerShell or HandoffKind.CommandPrompt) continue; // Shells() types into these.
                if (kind == HandoffKind.ShareD && !Directory.Exists(@"D:\")) continue;
                if (kind == HandoffKind.RemoteAssistance && !File.Exists(Path.Combine(Environment.SystemDirectory, "msra.exe")))
                {
                    if (input == target) Console.WriteLine("  Remote Assistance is not part of this Windows edition");
                    continue;
                }
                // Remote Assistance allows one session at a time, and the last one can outlive its window.
                foreach (var last in Process.GetProcessesByName("msra")) { last.Kill(); last.WaitForExit(10_000); }
                InventoryEndpoint? shown = null;
                var windows = Opened(() => Wait(Task.Run(() => Handoff.RunAsync(input, true, kind, e => { shown = e; return true; },
                    new WindowsClientLauncher(Closed), CancellationToken.None))), window => Names(kind, window, shown!.Fqdn), out var seen);
                Console.WriteLine($"  {kind} on {input}: {seen}");
                check($"console {kind} on {input}", windows);
            }
    }

    /// <summary>The console names the target itself, so a console that quietly shows this computer does not pass.</summary>
    private static bool Names(HandoffKind kind, IntPtr window, string name)
    {
        var title = Title(window);
        bool Has(string text) => text.Contains(name, StringComparison.OrdinalIgnoreCase);
        return kind switch
        {
            HandoffKind.ShareC => title.Contains("C$", StringComparison.OrdinalIgnoreCase),
            HandoffKind.ShareD => title.Contains("D$", StringComparison.OrdinalIgnoreCase),
            // Event Viewer finds out that the target is this very machine. Misdirected() shows that it does follow a name.
            HandoffKind.EventViewer => Labels(window).Any(text => Has(text) || text == "Event Viewer (Local)"),
            // Windows 11 refuses a desktop session to the machine it runs on. Misdirected() shows that the name is followed.
            HandoffKind.Rdp => Has(title) || Labels(window).Any(text => Has(text) || text.Contains("already have a console session in progress")),
            // It never shows the name. By address the offer is accepted: the target opens its own side, and because that is this
            // machine, Windows then says a session is open already. By name this machine refuses its own sign-in.
            HandoffKind.RemoteAssistance => Labels(window).Any(text =>
                text is "Your offer to help could not be sent" or "You already have a Remote Assistance session open"),
            _ => Has(title) || Labels(window).Any(Has)
        };
    }

    /// <summary>A name that does not exist must reach the console. One that ignores it would show this computer instead.</summary>
    private static void Misdirected()
    {
        const string nobody = "no-such-machine.lab.test";
        foreach (var kind in new[] { HandoffKind.ComputerManagement, HandoffKind.ServiceConsole, HandoffKind.EventViewer, HandoffKind.Rdp })
        {
            var follows = Opened(() => new WindowsClientLauncher(Closed).Start(kind, Handoff.Argument(kind, nobody)),
                window => Labels(window).Any(text => text.Contains(nobody, StringComparison.OrdinalIgnoreCase)), out var seen);
            Console.WriteLine($"  {kind} on a missing computer: {seen}");
            check($"console {kind} never shows this computer instead", follows);
        }
    }

    /// <summary>The texts of a window. A console's lists are left out of UI Automation, which takes minutes to read them.</summary>
    private static string[] Labels(IntPtr window)
    {
        var texts = new List<string>();
        EnumChildWindows(window, (child, _) =>
        {
            var text = new StringBuilder(256);
            if (SendMessageTimeout(child, 0x000D /* WM_GETTEXT */, text.Capacity, text, 2 /* SMTO_ABORTIFHUNG */, 500, out _) != IntPtr.Zero && text.Length > 0)
                texts.Add(text.ToString());
            return true;
        }, IntPtr.Zero);
        var type = new StringBuilder(64);
        _ = GetClassName(window, type, type.Capacity);
        if (type.ToString() == "MMCMainFrame") return texts.ToArray();
        try
        {
            foreach (AutomationElement element in AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, Condition.TrueCondition))
                try { if (element.Current.Name is { Length: > 0 } name) texts.Add(name); } catch (ElementNotAvailableException) { }
        }
        catch (Exception e) when (e is ElementNotAvailableException or COMException or InvalidOperationException) { }
        return texts.ToArray();
    }

    // ---- Remote command windows ----

    /// <summary>The way in when the target has WinRM but no administrative share.</summary>
    private static void ThroughWinRm(string name, int port) => Shells(name, $"over {port}", null,
        // Each window has a process of its own on the target side, which exists only while a remote session is open.
        (HandoffKind.PowerShell, "wsmprovhost", "\"$((Get-Process -Id $PID).ProcessName) $($PSSenderInfo.ConnectionString)\" | Set-Content '{0}'", $"wsmprovhost http{(port == 5986 ? "s" : "")}://{name}:{port}/"),
        (HandoffKind.CommandPrompt, "winrshost", "echo %COMPUTERNAME% %PROMPT%> \"{0}\"", $"{Environment.MachineName} [{Environment.MachineName}] $P$G"));

    /// <summary>The usual way, from the first press of a button on a computer that has never seen PsExec.</summary>
    private static void ThroughPsExec(string target)
    {
        var names = new[] { target, target.Split('.')[0], Dns.GetHostAddresses(target).Single().ToString() };
        FirstUse(target);
        var tool = Wait(PsExec.FindAsync());
        if (tool is null) return;
        Forged(tool);

        foreach (var name in names)
        {
            var clock = Stopwatch.StartNew();
            var read = Wait(InventoryReader.ReadApplicationsAsync(name, true, (host, token) => PsExec.ReadApplicationsAsync(tool, host, token), CancellationToken.None));
            Console.WriteLine($"  applications on {name}: {read.Apps.Length}, {read.Apps.Count(a => a.Hidden)} hidden, {clock.Elapsed.TotalSeconds:N1} s; {read.Apps.FirstOrDefault(a => a.SizeKb is not null)}");
            Matches(read, name);
        }
        var failure = "";
        try { Wait(PsExec.ReadApplicationsAsync(tool, "no-such-machine.lab.test", CancellationToken.None)); }
        catch (PsExecFailure e) { failure = $"code {e.Code}: {e.Message}"; }
        Console.WriteLine("  applications on a missing computer: " + failure);
        check("a missing computer is reported", failure.Length > 10);
        check("no answer file stays on the target", Directory.GetFiles(Environment.ExpandEnvironmentVariables(@"%SystemRoot%\Temp"), "BerAdmin-*").Length == 0);

        foreach (var name in names)
            Shells(name, "through PsExec", tool,
                (HandoffKind.PowerShell, "powershell", "\"$((Get-Process -Id (Get-CimInstance Win32_Process -Filter \"ProcessId=$PID\").ParentProcessId).ProcessName) $env:USERNAME\" | Set-Content '{0}'", $"PSEXESVC {Environment.UserName}"),
                (HandoffKind.CommandPrompt, "cmd", "echo %COMPUTERNAME% %PROMPT%> \"{0}\"", $"{Environment.MachineName} [{Environment.MachineName}] $P$G"));
        ClosedWithTheMouse(target, tool);
        NoLocalPrompt(tool);
    }

    /// <summary>Presses the real button: the window that asks for consent, the download, the check and the list.</summary>
    private static void FirstUse(string target)
    {
        var folder = PsExec.Folder;
        check("this computer has never used PsExec", !PsExec.Accepted && !Directory.Exists(folder));
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new App();
        app.InitializeComponent();
        app.ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown;
        var window = new MainWindow { Width = 1280, Height = 1000, Left = 0, Top = 0 };
        window.Show();
        window.Navigate(AppPage.Target);
        var page = window.TargetPage;
        page.Host.Text = target;
        page.Consent.IsChecked = true;

        // The window is modal, so it is answered from a timer.
        var steps = new List<string>();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            if (app.Windows.OfType<PsExecWindow>().FirstOrDefault() is not { } dialog) return;
            if (steps.Count == 0) { steps.Add(dialog.FolderPath.Text); Program.Press(dialog.Accept); }
            else if (dialog.Accept.IsEnabled) { steps.Add(dialog.State.Text); timer.Stop(); dialog.Close(); }
        };
        timer.Start();
        Program.Press(page.InstalledAppsButton);
        Program.Until(() => page.ListGrid.Items.Count > 0 || page.Inventory.IsEnabled, 240);
        timer.Stop();
        Console.WriteLine($"  first use: {string.Join(" / ", steps)}; {page.InventoryResultText.Text}");
        check("the first-use window names the folder", steps.FirstOrDefault() == folder && folder.EndsWith(@"AppData\Local\BerAdmin"));
        check("the button downloads PsExec and lists the applications", steps.Count == 1 && page.ListGrid.Items.Count > 5 && page.InventoryResultText.Text.StartsWith(Environment.MachineName));
        Program.Press(page.InstalledAppsButton);
        Program.Until(() => page.ListGrid.Items.Count > 0, 60);
        check("nothing is asked the second time", steps.Count == 1 && PsExec.Accepted && page.ListGrid.Items.Count > 5);
        if (Environment.GetEnvironmentVariable("BERADMIN_SHOTS") is { Length: > 0 } shots) Program.Shot(window, Directory.CreateDirectory(shots).FullName, "gercek-liste");
        window.Close();
        SynchronizationContext.SetSynchronizationContext(null);
    }

    /// <summary>Only the program that Microsoft signed is started, whatever lies in the folder.</summary>
    private static void Forged(string tool)
    {
        var folder = PsExec.Folder;
        PsExec.Folder = Directory.CreateTempSubdirectory("beradmin").FullName;
        try
        {
            var place = Path.Combine(PsExec.Folder, "PsExec64.exe");
            check("an empty folder has no PsExec", Wait(PsExec.FindAsync()) is null);
            File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), place);
            check("another Microsoft program under its name is refused", Wait(PsExec.FindAsync()) is null);
            var bytes = File.ReadAllBytes(tool);
            bytes[bytes.Length / 2] ^= 1;
            File.WriteAllBytes(place, bytes);
            check("a changed PsExec is refused", Wait(PsExec.FindAsync()) is null);
            var message = "";
            try { Wait(Task.Run(async () => { await PsExec.DownloadAsync(CancellationToken.None, "https://download.sysinternals.com/files/no-such-file.zip"); return 0; })); }
            catch (Exception e) when (e is System.Net.Http.HttpRequestException or InvalidDataException) { message = e.Message; }
            Console.WriteLine("  failed download: " + message);
            check("a failed download is reported and leaves nothing behind", message.Length > 0 && Directory.GetFiles(PsExec.Folder).SequenceEqual([place]));
            File.Copy(tool, Path.Combine(PsExec.Folder, "PsExec.exe"));
            check("a copy put there by hand is taken", Wait(PsExec.FindAsync())?.EndsWith(@"\PsExec.exe") == true);
        }
        finally { Directory.Delete(PsExec.Folder, true); PsExec.Folder = folder; }
    }

    /// <summary>The target is this machine, so the list can be held against its registry.</summary>
    private static void Matches(InstalledApps read, string name)
    {
        var expected = new List<string>();
        void Add(RegistryKey root, string path)
        {
            using var list = root.OpenSubKey(path);
            foreach (var id in list?.GetSubKeyNames() ?? [])
            {
                using var app = list!.OpenSubKey(id);
                if (app?.GetValue("DisplayName")?.ToString() is { } text && text.Trim().Length > 0) expected.Add(text.Trim() + "|" + app.GetValue("DisplayVersion"));
            }
        }
        const string path = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            using (var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view)) Add(machine, path);
        using var users = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Default);
        foreach (var sid in users.GetSubKeyNames().Where(s => s.StartsWith("S-1-5-21-") && !s.EndsWith("_Classes"))) Add(users, sid + @"\" + path);
        var got = read.Apps.Select(a => a.Name + "|" + a.Version).ToArray();
        var missing = expected.Except(got).Concat(got.Except(expected)).ToArray();
        if (missing.Length > 0) Console.WriteLine("  differs: " + string.Join("; ", missing.Take(10)));
        check($"application list on {name} is complete", read.Machine == Environment.MachineName && got.Length == expected.Count && missing.Length == 0);
    }

    /// <summary>
    /// The cross in the corner gives PsExec no time to tidy up. The shell on the target must end all the same, and the
    /// service that stays behind must go with the next use.
    /// </summary>
    private static void ClosedWithTheMouse(string name, string tool)
    {
        var before = Windows();
        var shells = Ids("cmd");
        new WindowsClientLauncher(Closed, tool, "Trying again").Start(HandoffKind.CommandPrompt, name);
        var open = Until(40, () => Ids("cmd").Except(shells).Any());
        Thread.Sleep(3000);
        var window = Windows().Except(before).FirstOrDefault(w => Title(w).Contains(name));
        var title = Title(window);
        PostMessage(window, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
        var clock = Stopwatch.StartNew();
        var ended = Until(40, () => !Ids("cmd").Except(shells).Any());
        Console.WriteLine($"  closing the window '{title}': shell {(ended ? "ended" : "still there")} after {clock.Elapsed.TotalSeconds:N0} s; " +
            $"here {Ids("PsExec64").Count} PsExec, on the target {Ids("PSEXESVC").Count} service");
        check("closing the window ends the shell on the target", open && window != IntPtr.Zero && ended);
        Wait(PsExec.ReadApplicationsAsync(tool, name, CancellationToken.None));
        check("the next use leaves no service behind", Until(20, () => Ids("PSEXESVC").Count == 0 && !File.Exists(Environment.ExpandEnvironmentVariables(@"%SystemRoot%\PSEXESVC.exe"))));
    }

    /// <summary>Opens a remote PowerShell and CMD window the way the app does, types a command and reads what it wrote.</summary>
    private static void Shells(string name, string way, string? psExec, params (HandoffKind Kind, string Host, string Command, string Expected)[] cases)
    {
        foreach (var (kind, host, command, expected) in cases)
        {
            var label = $"{kind} on {name} {way}";
            var file = Path.Combine(Path.GetTempPath(), $"beradmin-{Guid.NewGuid():N}.txt");
            var hosts = Ids(host);
            var windows = Ids("powershell");
            check("opens " + label, Wait(Task.Run(() => Handoff.RunAsync(name, true, kind, _ => true, new WindowsClientLauncher(Closed, psExec, "Trying again"), CancellationToken.None))));
            var window = 0;
            Until(20, () => (window = Newest(windows)) != 0);
            // The other end of the session, which runs on this machine too.
            bool Session() => Ids(host).Except(hosts).Any(id => id != window);
            var connected = Until(40, Session);
            Thread.Sleep(5000);
            Type(window, string.Format(command, file));
            var written = Until(20, () => File.Exists(file) && new FileInfo(file).Length > 0) ? File.ReadAllText(file).Trim() : "nothing";
            Console.WriteLine($"  {label}: wrote '{written}'");
            check("command runs on the target: " + label, connected && written.StartsWith(expected, StringComparison.OrdinalIgnoreCase));
            Type(window, "cd \\");
            Thread.Sleep(1500);
            Console.WriteLine(Screen(window));

            Type(window, "exit");
            check("exit ends the session: " + label, Until(20, () => !Session()));
            StaysRemote(window, label);
        }
    }

    /// <summary>A window that could not connect must not take the next command on this computer.</summary>
    private static void NoLocalPrompt(string? psExec = null)
    {
        foreach (var kind in new[] { HandoffKind.PowerShell, HandoffKind.CommandPrompt })
        {
            var windows = Ids("powershell");
            new WindowsClientLauncher(Closed, psExec, "Trying again").Start(kind, "no-such-machine.lab.test");
            Until(20, () => Ids("powershell").Except(windows).Any());
            StaysRemote(Newest(windows), $"{kind}{(psExec is null ? "" : " through PsExec")} on a missing computer");
        }
    }

    private static void StaysRemote(int window, string label)
    {
        var told = Until(60, () => Screen(window).Contains(Closed));
        if (!told || label.EndsWith("missing computer")) Console.WriteLine($"  {label} shows:{Environment.NewLine}{Screen(window)}");
        check("says that there is no session: " + label, told);
        var file = Path.Combine(Path.GetTempPath(), $"beradmin-local-{Guid.NewGuid():N}.txt");
        Type(window, $"Set-Content '{file}' local");
        check("closes instead of running a command here: " + label, Until(20, () => !Ids("powershell").Contains(window)) && !File.Exists(file));
    }

    /// <summary>The window. A PowerShell on the target runs on this machine as well, but starts later.</summary>
    private static int Newest(HashSet<int> before) =>
        Process.GetProcessesByName("powershell").Where(p => !before.Contains(p.Id)).MinBy(p => p.StartTime)?.Id ?? 0;

    private static HashSet<int> Ids(string process) => Process.GetProcessesByName(process).Select(p => p.Id).ToHashSet();

    private static bool Until(int seconds, Func<bool> done)
    {
        for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < seconds; Thread.Sleep(500)) if (done()) return true;
        return done();
    }

    /// <summary>Types a line into another process's console window, as a person would.</summary>
    private static void Type(int process, string line) => InConsole(process, "CONIN$", console =>
    {
        foreach (var c in line + "\r")
            foreach (var down in new[] { 1, 0 })
            {
                var key = VkKeyScan(c);
                var record = new KeyRecord { Type = 1, Down = down, Repeat = 1, Key = (short)(key & 0xFF), Char = c, State = (key & 0x100) != 0 ? 0x10 : 0 };
                WriteConsoleInput(console, ref record, 1, out _);
            }
        return "";
    });

    private static string Screen(int process) => InConsole(process, "CONOUT$", console =>
    {
        if (!GetConsoleScreenBufferInfo(console, out var info)) return "";
        var text = new StringBuilder();
        for (short y = 0; y <= info.CursorY; y++)
        {
            var line = new char[info.Width];
            ReadConsoleOutputCharacter(console, line, line.Length, y << 16, out var read);
            text.AppendLine("    | " + new string(line, 0, read).TrimEnd());
        }
        return text.ToString();
    });

    private static string InConsole(int process, string device, Func<IntPtr, string> use)
    {
        FreeConsole();
        if (!AttachConsole(process)) return "";
        try
        {
            using var console = CreateFile(device, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            return console.IsInvalid ? "" : use(console.DangerousGetHandle());
        }
        finally { FreeConsole(); }
    }

    [StructLayout(LayoutKind.Explicit, CharSet = CharSet.Unicode, Size = 20)]
    private struct KeyRecord
    {
        [FieldOffset(0)] public short Type;
        [FieldOffset(4)] public int Down;
        [FieldOffset(8)] public short Repeat;
        [FieldOffset(10)] public short Key;
        [FieldOffset(14)] public char Char;
        [FieldOffset(16)] public int State;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenInfo { public short Width, Height, CursorX, CursorY, Attributes, Left, Top, Right, Bottom, MaxWidth, MaxHeight; }
    [DllImport("kernel32.dll")] private static extern bool FreeConsole();
    [DllImport("kernel32.dll")] private static extern bool AttachConsole(int process);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "WriteConsoleInputW")] private static extern bool WriteConsoleInput(IntPtr console, ref KeyRecord record, int count, out int written);
    [DllImport("kernel32.dll")] private static extern bool GetConsoleScreenBufferInfo(IntPtr console, out ScreenInfo info);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "ReadConsoleOutputCharacterW")] private static extern bool ReadConsoleOutputCharacter(IntPtr console, [Out] char[] text, int length, int position, out int read);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "VkKeyScanW")] private static extern short VkKeyScan(char c);

    // ---- Tools on this computer ----

    private static void Tools()
    {
        foreach (var tool in Toolbox.Tools)
        {
            var opened = Opened(() => CommandRunner.Open(tool), _ => true, out var seen);
            Console.WriteLine($"  tool {tool.Id}: {seen}");
            check("tool opens a window " + tool.Id, opened);
        }
    }

    // ---- Commands that change settings ----

    private static void ChangingCommands()
    {
        foreach (var command in Toolbox.Commands.Where(c => c.ChangesSystem && c.CapturesOutput))
        {
            var result = Wait(Task.Run(() => CommandRunner.RunAsync(command.Plan(), CancellationToken.None)));
            Console.WriteLine($"  {command.Id}: exit {result.ExitCode}: {Head(result.Output)}");
            check("changing command " + command.Id, result.ExitCode == 0);
        }

        // The real path: a separate administrator window that stays open with the result.
        var plan = Toolbox.Command("DismCheck").Plan();
        check("administrator window opens", Opened(() => { if (!CommandRunner.RunElevated(plan)) throw new InvalidOperationException("Declined"); },
            _ => true, out var window));
        Console.WriteLine("  administrator window: " + window);

        foreach (var command in Toolbox.Commands.Where(c => c.NeedsElevation).OrderBy(c => c.Id == "WinsockReset"))
        {
            var clock = Stopwatch.StartNew();
            var (code, output) = Execute("powershell.exe", ["-NoLogo", "-NoProfile", "-NonInteractive", "-Command",
                CommandRunner.ElevatedScript(command.Plan()) + "; if ($LASTEXITCODE) { exit $LASTEXITCODE }; if (!$?) { exit 1 }"]);
            Console.WriteLine($"  {command.Id}: exit {code}, {clock.Elapsed.TotalSeconds:N0} s: {Head(output)}");
            // No ConfigMgr or Intune client here: those two can only show that the failure is reported.
            if (command.Id is "SccmMachinePolicy" or "RestartIntune") check($"{command.Id} reports a missing client", code != 0);
            else check("administrator command " + command.Id, code == 0);
        }
    }

    // ---- Helpers ----

    private static string Head(string output) =>
        string.Join(" | ", output.Replace("\0", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).TakeLast(2));

    private static void PowerShell(string script)
    {
        var (code, output) = Execute("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", script]);
        if (code != 0) throw new InvalidOperationException(output);
    }

    private static (int Code, string Output) Execute(string program, string[] arguments)
    {
        var start = new ProcessStartInfo(CommandRunner.ProgramPath(program))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output);
    }

    /// <summary>Runs an action, waits for a new window that fits, then closes every window and process it brought.</summary>
    private static bool Opened(Action start, Func<IntPtr, bool> fits, out string seen)
    {
        var before = Windows();
        var running = Process.GetProcesses().Select(p => p.Id).ToHashSet();
        var failure = "";
        try { start(); }
        catch (Exception e) { failure = e.GetType().Name + ": " + e.Message; }

        var clock = Stopwatch.StartNew();
        var found = false;
        IntPtr[] fresh = [];
        while (failure.Length == 0 && !found && clock.Elapsed < TimeSpan.FromSeconds(40))
        {
            Thread.Sleep(500);
            fresh = Windows().Except(before).ToArray();
            found = fresh.Any(fits);
        }
        seen = failure.Length > 0 ? failure
            : $"{(found ? "ok" : "no match")} after {clock.Elapsed.TotalSeconds:N0} s [{string.Join("; ", fresh.Select(Title))}]";
        if (!found)
        {
            foreach (var window in fresh) seen += $"{Environment.NewLine}    '{Title(window)}' shows: {string.Join(" / ", Labels(window).Distinct().Take(30))}";
            seen += $"{Environment.NewLine}    new processes: {string.Join(", ", Process.GetProcesses().Where(p => !running.Contains(p.Id)).Select(p => p.ProcessName))}";
        }

        foreach (var window in Windows().Except(before)) PostMessage(window, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
        Thread.Sleep(700);
        foreach (var process in Process.GetProcesses().Where(p => !running.Contains(p.Id)))
            try { if (process.ProcessName is "mmc" or "mstsc" or "msra" or "powershell" or "taskmgr" or "Taskmgr" or "perfmon" or "resmon"
                    or "msinfo32" or "regedit" or "control" or "rundll32" or "SystemPropertiesComputerName" or "cleanmgr") process.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return found;
    }

    private static HashSet<IntPtr> Windows()
    {
        var windows = new HashSet<IntPtr>();
        EnumWindows((window, _) =>
        {
            // The Windows 11 machines keep opening a window that updates WSL.
            if (IsWindowVisible(window) && Title(window) is { Length: > 0 } title && !title.EndsWith("wsl.exe")) windows.Add(window);
            return true;
        }, IntPtr.Zero);
        return windows;
    }

    private static string Title(IntPtr window)
    {
        var text = new StringBuilder(256);
        _ = GetWindowText(window, text, text.Capacity);
        return text.ToString();
    }

    private delegate bool WindowVisitor(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowVisitor visitor, IntPtr data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, WindowVisitor visitor, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr size, StringBuilder text, uint flags, uint milliseconds, out IntPtr result);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder text, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int size);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
}
