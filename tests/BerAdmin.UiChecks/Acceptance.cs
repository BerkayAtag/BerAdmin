// Drives the parts of the app that leave its own window, on a real target: signing in with an administrator account,
// lists and commands through PsExec and WinRM, consoles, command windows, and the commands that change settings.
// The machine is its own target; see tests/Initialize-AcceptanceTarget.ps1. Windows recognises such a target and uses the
// current user whatever account was chosen, so Separate.cs asks the one thing this cannot: does the chosen account count?
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using BerAdmin.Core;
using BerAdmin.Desktop;
using BerAdmin.Desktop.Views;
using Microsoft.Win32;

internal static partial class Acceptance
{
    private const string AccountName = "Test yönetici";
    private static Action<string, bool> check = null!;
    private static AdminAccount account = null!;
    private static string tool = "";

    internal static void Run(Action<string, bool> report, string target, string passwordFile)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
            throw new InvalidOperationException("Acceptance changes settings and closes windows. Disposable CI machines only.");
        check = report;
        // The step runs in PowerShell 7. Its module path would follow into every Windows PowerShell window opened from here.
        Environment.SetEnvironmentVariable("PSModulePath", null);
        // TEMPORARY: only what this branch is about.
        if (Environment.GetEnvironmentVariable("BERADMIN_ONLY") == "winrm")
        {
            new App().InitializeComponent();
            App.SetLanguage(true);
            using var computer = Connect(target, null, Path.Combine(Environment.SystemDirectory, "whoami.exe"));
            check("the target is reached over WinRM", computer.Route == "WinRM");
            GivenUp(computer);
            return;
        }
        ThroughTheWindow(target, File.ReadAllText(passwordFile).Trim());
        tool = Wait(PsExec.FindAsync()).Path ?? throw new InvalidOperationException("PsExec did not arrive.");
        Forged();
        // From here on no window of BerAdmin is needed. Whatever starts must not write into the output of these checks.
        FreeConsole();
        Remote(target);
        Consoles(target);
        Misdirected();
        ThroughPsExec(target);
        ThroughWinRm(target);
        WithoutAdminShare(target);
        TakenBack();
        NoLocalPrompt();
        Tools();
        ChangingCommands(target);
        Forbidden(target);
        // Windows went on posting to the hidden windows of this thread, which has not looked since the last page was closed.
        // Such a queue takes 10,000 messages. When it is full, WPF cannot post its own last one and the process ends in an error.
        var waited = 0;
        System.Windows.Interop.ComponentDispatcher.ThreadFilterMessage += (ref System.Windows.Interop.MSG _, ref bool _) => waited++;
        Program.Pump(1000);
        Console.WriteLine($"  {waited} window messages waited.");
    }

    private static T Wait<T>(Task<T> task) => task.GetAwaiter().GetResult();

    private static RemoteComputer Connect(string name, AdminAccount? as_, string? program = null) => Wait(Task.Run(() =>
        RemoteComputer.ConnectAsync(name, as_, App.Accounts.Password, () => Task.FromResult<string?>(program ?? tool), _ => { }, CancellationToken.None)));

    private static WindowsClientLauncher Launcher(bool signedIn, bool winRm = false, bool https = false, bool withoutPowerShell = false) =>
        new(signedIn ? new(Environment.MachineName, account.User, () => App.Accounts.Password(account)) : null, winRm ? null : tool, https) { WithoutPowerShell = withoutPowerShell };

    private static string[] AnswerFiles() => Directory.GetFiles(Environment.ExpandEnvironmentVariables(@"%SystemRoot%\Temp"), "BerAdmin-*");

    // ---- The way an administrator goes: account, computer, connect, and every list and command from the pages ----

    /// <summary>From a computer that has never seen PsExec, with the real buttons.</summary>
    private static void ThroughTheWindow(string target, string password)
    {
        var folder = PsExec.Folder;
        check("this computer has never used PsExec", !PsExec.Accepted && !Directory.Exists(folder));
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new App();
        app.InitializeComponent();
        app.ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown;
        // Otherwise the app would show a message that nobody closes here.
        app.DispatcherUnhandledException += (_, e) => { check("no unhandled error: " + e.Exception, false); e.Handled = true; };
        App.SetLanguage(true);
        var window = new MainWindow { Width = 1280, Height = 1000, Left = 0, Top = 0 };
        window.Show();
        var (page, accounts) = (window.TargetPage, window.AccountsPage);
        Program.Press(page.AddAccount);
        Program.Pump(300);
        (accounts.AccountName.Text, accounts.User.Text, accounts.Password.Password) = (AccountName, Environment.MachineName + @"\remoteadmin", password);
        Program.Press(accounts.Save);
        Program.Pump(300);
        account = App.Accounts.Find(AccountName)!;
        check("the account is saved and offered", account is { User: "remoteadmin" } && account.Domain == Environment.MachineName && page.Account.SelectedItem is AccountChoice { Name: AccountName });
        var file = File.ReadAllBytes(Path.Combine(folder, "accounts.dat"));
        check("the file with the accounts shows neither user nor password", new[] { password, "remoteadmin", AccountName }.All(secret =>
            new[] { Encoding.UTF8, Encoding.Unicode }.All(encoding => file.AsSpan().IndexOf(encoding.GetBytes(secret)) < 0)));

        // The first-use window is modal, so it is answered from a timer.
        page.Host.Text = target;
        var steps = new List<string>();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            if (app.Windows.OfType<PsExecWindow>().FirstOrDefault() is not { } dialog) return;
            if (steps.Count == 0) { steps.Add(dialog.FolderPath.Text); Program.Press(dialog.Download); }
            else if (dialog.Choices.IsEnabled) { steps.Add(dialog.State.Text); timer.Stop(); dialog.Close(); }
        };
        timer.Start();
        var clock = Stopwatch.StartNew();
        Program.Press(page.Connect);
        Program.Until(() => page.Connect.IsEnabled, 300);
        timer.Stop();
        Console.WriteLine($"  first use: {string.Join(" / ", steps)}; {page.Result.Text}; {clock.Elapsed.TotalSeconds:N0} s");
        check("the first-use window names the folder", steps.FirstOrDefault() == folder && folder.EndsWith(@"AppData\Local\BerAdmin"));
        check("connecting downloads PsExec and opens the computer", steps.Count == 1 && window.Workspace.IsVisible && window.WorkspaceName.Text == Environment.MachineName);
        if (!window.Workspace.IsVisible) throw new InvalidOperationException("Not connected: " + page.Result.Text);

        var here = HealthCollector.Collect();
        var stats = Program.Find<TextBlock>(window.Overview.Stats).Select(t => t.Text).ToArray();
        Console.WriteLine("  overview: " + string.Join(" / ", stats));
        check("the overview was read on the target", stats.Contains(Environment.MachineName) && stats.Any(s => s.Contains(here.Windows.Split('(')[0].Trim(), StringComparison.OrdinalIgnoreCase)) &&
            window.Overview.Disks.Children.Count == here.Disks.Length * 2);
        Shot(window, "gercek-genel-bakis");

        window.Navigate(AppPage.Tools);
        Program.Pump(300);
        EveryWindow(window);
        Files(window, target);
        Resources(window);
        RegistryOf(window);
        Changes(window, target);
        CommandLines(window);
        DesktopOf();

        window.Navigate(AppPage.Commands);
        Program.Pump(300);
        foreach (var command in Toolbox.Commands.Where(c => !c.NeedsTarget && !c.ChangesSystem))
        {
            clock.Restart();
            var opened = Program.Command(window, command.Id);
            Program.Until(() => opened.Running.IsCompleted, 600);
            var (printed, outcome) = (opened.Output.Body.Text, opened.Output.State.Text);
            Console.WriteLine($"  on the target {command.Id}: {outcome}, {clock.Elapsed.TotalSeconds:N1} s: {Head(printed)}");
            var works = outcome == App.Text("OutcomeDone") || Excused(command.Id, printed);
            check("ready command on the target " + command.Id, works && printed.Length > 40 + command.Id.Length &&
                !new[] { "ParserError", "is not recognized as", "ParameterBindingException" }.Any(printed.Contains));
            Console.WriteLine(string.Join(Environment.NewLine, printed.Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).Skip(1).Take(14).Select(l => "    | " + l)));
            opened.Close();
        }
        Program.Press(window.Session.Close);
        Program.Pump(500);
        check("disconnecting closes the pages", !window.Workspace.IsVisible && page.IsVisible);

        page.Host.Text = target.Split('.')[0];
        Program.Press(page.Connect);
        Program.Until(() => page.Connect.IsEnabled, 120);
        check("nothing is asked the second time", steps.Count == 1 && PsExec.Accepted && window.Workspace.IsVisible);
        window.Leave();
        Program.Until(() => page.IsVisible, 10);
        check("the first page asks for no PsExec", !page.ToolMissing.IsVisible);
        Supplied(window, target);
        page.Host.Text = "no-such-machine.lab.test";
        Program.Press(page.Connect);
        Program.Until(() => page.Connect.IsEnabled, 60);
        Console.WriteLine("  a missing computer: " + page.Result.Text);
        check("a missing computer is reported", !window.Workspace.IsVisible && page.Result.Text == App.Text("InventoryDns"));
        window.Close();
        SynchronizationContext.SetSynchronizationContext(null);
        check("no answer file stays on the target", AnswerFiles().Length == 0);
    }

    /// <summary>Answers that say something about this machine and nothing about the command.</summary>
    internal static bool Excused(string command, string said)
    {
        bool Off(string service) => !Output("sc.exe", "query", service).Contains("RUNNING");
        return command switch
        {
            // An option of Windows Server that is not installed there.
            "BitLockerStatus" => !File.Exists(Path.Combine(Environment.SystemDirectory, "manage-bde.exe")),
            // The time service of a Windows 11 without a domain runs now and then only, and then the answer is that it does not.
            "TimeSync" => said.Contains("0x80070426") && Off("W32Time"),
            // It may also know nobody to ask for the time.
            "TimeResync" => said.Contains("0x80070426") && Off("W32Time") || said.Contains("no time data was available"),
            // A machine without a wireless network has no service for it.
            "Wifi" => Off("wlansvc"),
            "WhoAmI" => OwnGroupsUnread(said),
            _ => false
        };
    }

    /// <summary>The target's drives in the app, over its administrative share and with the chosen account.</summary>
    private static void Files(MainWindow window, string target)
    {
        Program.Press(window.Session.Files);
        var opened = Program.Tool(window, "Files");
        var files = (FilesPanel)opened.Current!;
        Program.Until(() => files.Grid.Items.Count > 0, 30);
        Console.WriteLine("  files: " + files.State.Text);
        check("the drive of the target opens in the app", files.IsVisible && files.Place == @"C:\" && files.Grid.Items.Cast<FileRow>().Any(r => r.Name == "Windows"));
        Shot(opened, "gercek-dosyalar");

        var here = Directory.CreateTempSubdirectory("beradmin-here").FullName;
        var name = "BerAdmin denemesi ğış";
        var there = Path.Combine(@"C:\", name);
        files.Confirm = (_, _) => true;
        var sent = Path.Combine(here, "büyük.bin");
        File.WriteAllBytes(sent, Enumerable.Range(0, 3_000_000).Select(i => (byte)(i * 7 >> 3)).ToArray());
        T Done<T>(Task<T> task) { Program.Until(() => task.IsCompleted, 60); Console.WriteLine("  files: " + files.State.Text); return task.IsCompletedSuccessfully ? task.Result : throw new InvalidOperationException("Not finished.", task.Exception); }
        check("a folder is made on the target", Done(files.CreateAsync(name)) && Directory.Exists(there));
        Done(Went(files.GoAsync(there)));
        check("a file is sent there unchanged", Done(files.SendAsync([sent])) && File.ReadAllBytes(Path.Combine(there, "büyük.bin")).SequenceEqual(File.ReadAllBytes(sent)) && File.GetLastWriteTimeUtc(sent) == File.GetLastWriteTimeUtc(Path.Combine(there, "büyük.bin")));
        check("a file is renamed there", Done(files.RenameAsync("büyük.bin", "yeni.bin")) && File.Exists(Path.Combine(there, "yeni.bin")));
        check("a file is saved here", Done(files.SaveAsync([files.Grid.Items.Cast<FileRow>().Single().Entry], here)) && File.ReadAllBytes(Path.Combine(here, "yeni.bin")).SequenceEqual(File.ReadAllBytes(sent)));
        Program.Press(files.Up);
        Program.Until(() => files.Place == @"C:\", 20);
        check("a folder is deleted there", Done(files.DeleteAsync([files.Grid.Items.Cast<FileRow>().First(r => r.Name == name).Entry])) && !Directory.Exists(there));
        opened.Close();
        Directory.Delete(here, true);
        check("nobody had to sign in to a share for it", !Output("net.exe", "use").Contains(target, StringComparison.OrdinalIgnoreCase));
    }

    private static Task<bool> Went(Task task) => Program.Went(task);

    private static void Resources(MainWindow window)
    {
        var clock = Stopwatch.StartNew();
        var opened = Program.Tool(window, "ResourceMonitor");
        var usage = (ResourcePanel)opened.Current!;
        Program.Until(() => usage.Readings.Count > 0, 60);
        Console.WriteLine($"  first measurement after {clock.Elapsed.TotalSeconds:N1} s");
        Program.Until(() => usage.Readings.Count >= 15, 60);
        Console.WriteLine($"  resources: {usage.State.Text}; {usage.Readings.Count} in {clock.Elapsed.TotalSeconds:N1} s; {usage.CpuNow.Text}, {usage.MemoryNow.Text}, {usage.DiskNow.Text}, {usage.NetworkNow.Text}; {usage.MemoryNote.Text}");
        var last = usage.Readings.LastOrDefault();
        check("the resource monitor follows the target", usage.Readings.Count >= 15 && last is { Processes.Length: > 20, Disks.Length: > 0, Networks.Length: > 0 } && last.Cores.Length == Environment.ProcessorCount && last.MemoryPercent is > 5 and < 100 &&
            usage.Readings.Any(r => r.Cpu > 0) && Math.Abs(last.Uptime.TotalMinutes - TimeSpan.FromMilliseconds(Environment.TickCount64).TotalMinutes) < 2);
        Shot(opened, "gercek-kaynak-izleyicisi");
        opened.Close();
        var ended = Stopwatch.StartNew();
        check("it leaves nothing running on the target", Until(60, () => { Program.Pump(100); return AnswerFiles().Length == 0; }));
        Console.WriteLine($"  ended there after {ended.Elapsed.TotalSeconds:N1} s");
    }

    private static string RegistryService() => Output("powershell.exe", "-NoProfile", "-NonInteractive", "-Command", "$s = Get-CimInstance Win32_Service | Where-Object Name -eq RemoteRegistry; $s.State + ' ' + $s.StartMode").Trim();

    /// <summary>From a target whose Remote Registry service is switched off, as Windows 11 ships it, to its open registry.</summary>
    private static void RegistryOf(MainWindow window)
    {
        PowerShell("Stop-Service RemoteRegistry -Force; Set-Service RemoteRegistry -StartupType Disabled");
        check("the service is off before", RegistryService() == "Stopped Disabled");
        var clock = Stopwatch.StartNew();
        var opened = Program.Tool(window, "Registry");
        var registry = (RegistryPanel)opened.Current!;
        Program.Until(() => opened.Ready.IsCompleted, 120);
        Console.WriteLine($"  registry in the app: {registry.State.Text}; {clock.Elapsed.TotalSeconds:N1} s; service {RegistryService()}");
        check("the registry window starts the service and shows the target's registry", registry.Path == RegistryPath.Machine && registry.Tree.SelectedItem is RegistryNode { Children.Count: > 3 });
        check("the service runs, and is as switched off as before for the next start", RegistryService() == "Running Disabled");
        Edited(opened, registry);

        var before = Ids("regedit");
        clock.Restart();
        var note = opened.Bar.Note;
        var opening = opened.OpenNativeAsync();
        Program.Until(() => opening.IsCompleted, 120);
        using var editor = Process.GetProcessesByName("regedit").FirstOrDefault(p => !before.Contains(p.Id));
        var address = editor is null ? "" : RegistryEditor.Address(editor);
        Console.WriteLine($"  Registry Editor: {note.Text}; {clock.Elapsed.TotalSeconds:N1} s; address '{address}'");
        check("Registry Editor opens from there with the target's registry", note.Text.EndsWith(App.Text("RegistryReady")) && address.Contains("beradmin-target", StringComparison.OrdinalIgnoreCase));
        editor?.Kill();
        opened.Close();
    }

    /// <summary>First use again, three times, with a file that the user brings instead of the download.</summary>
    private static void Supplied(MainWindow window, string target)
    {
        var (page, home) = (window.TargetPage, PsExec.Folder);
        var genuine = Wait(PsExec.FindAsync()).Path!;
        Console.WriteLine($"  PsExec {FileVersionInfo.GetVersionInfo(genuine).FileVersion}");
        var work = Directory.CreateTempSubdirectory("beradmin-supplied").FullName;
        // As a browser leaves them: marked as coming from the internet.
        var program = Path.Combine(work, "PsExec64 (1).exe");
        File.Copy(genuine, program);
        File.WriteAllText(program + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
        var zip = Path.Combine(work, "PSTools.zip");
        using (var archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
            System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(archive, genuine, "PsExec64.exe");

        void Use(string way, Action before, Action<PsExecWindow> bring, bool consent, string place)
        {
            PsExec.Folder = Directory.CreateDirectory(Path.Combine(work, way)).FullName;
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\Sysinternals\PsExec", false);
            before();
            var (asked, brought, offered) = (0, false, "");
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (_, _) =>
            {
                if (System.Windows.Application.Current.Windows.OfType<PsExecWindow>().FirstOrDefault() is not { } dialog) return;
                if (!brought) { brought = true; asked++; bring(dialog); }
                else if (dialog.Accept.IsVisible)
                {
                    timer.Stop();
                    offered = dialog.State.Text;
                    Shot(dialog, "gercek-psexec-hazir");
                    check($"{way}: a file that is there needs no download", !dialog.Choices.IsVisible);
                    Program.Press(dialog.Accept);
                }
                else if (asked++ > 20) { offered = "gave up: " + dialog.State.Text; dialog.Close(); }
            };
            page.Host.Text = target;
            timer.Start();
            Program.Press(page.Connect);
            Program.Until(() => page.Connect.IsEnabled, 200);
            timer.Stop();
            Console.WriteLine($"  {way}: {offered}; {page.Result.Text}");
            var path = Path.Combine(PsExec.Folder, place);
            check($"{way}: the computer opens with it", brought && window.Workspace.IsVisible && File.Exists(path) && offered == (consent ? string.Format(App.Text("PsExecFound"), path) : ""));
            check($"{way}: nothing is asked again", PsExec.Accepted && Wait(PsExec.FindAsync()).Path == path);
            window.Leave();
        }
        Use("added", () => { }, dialog => _ = dialog.AddAsync(program), false, "PsExec64.exe");
        Use("zip-before", () => File.Copy(zip, Path.Combine(PsExec.Folder, "PSTools.zip")), _ => { }, true, "PsExec64.exe");
        Use("unpacked-meanwhile", () => { }, dialog =>
        {
            var place = Directory.CreateDirectory(Path.Combine(PsExec.Folder, "PSTools")).FullName;
            File.Copy(program, Path.Combine(place, "PsExec64.exe"));
            check("the mark of the internet is still on it", File.ReadAllText(Path.Combine(place, "PsExec64.exe:Zone.Identifier")).Contains("ZoneId=3"));
            _ = dialog.LookAsync();
        }, true, @"PSTools\PsExec64.exe");
        PsExec.Folder = home;
        // PsExec may still be running for a moment.
        check("the copies can be removed", Until(30, () => { try { Directory.Delete(work, true); return true; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } }));
    }

    private static void Shot(Pane pane, string name) => Shot(System.Windows.Window.GetWindow(pane)!, name);

    private static void Shot(System.Windows.Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("BERADMIN_SHOTS") is { Length: > 0 } shots) Program.Shot(window, Directory.CreateDirectory(shots).FullName, name);
    }

    /// <summary>A window of another program, as it is on the screen.</summary>
    private static void ShotOf(IntPtr window, string name)
    {
        if (Environment.GetEnvironmentVariable("BERADMIN_SHOTS") is not { Length: > 0 } shots || !GetWindowRect(window, out var at) || at.Right <= at.Left) return;
        SetForegroundWindow(window);
        Program.Pump(500);
        var (wide, high) = (at.Right - at.Left, at.Bottom - at.Top);
        IntPtr screen = GetDC(0), memory = CreateCompatibleDC(screen), picture = CreateCompatibleBitmap(screen, wide, high), old = SelectObject(memory, picture);
        try
        {
            BitBlt(memory, 0, 0, wide, high, screen, at.Left, at.Top, 0x00CC0020 /* SRCCOPY */);
            var image = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(picture, 0, System.Windows.Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
            using var file = File.Create(Path.Combine(Directory.CreateDirectory(shots).FullName, name + ".png"));
            encoder.Save(file);
        }
        finally { SelectObject(memory, old); DeleteObject(picture); DeleteDC(memory); _ = ReleaseDC(0, screen); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Edges { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Edges at);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr device);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr device);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr device, int width, int height);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr device, IntPtr item);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr to, int x, int y, int width, int height, IntPtr from, int left, int top, int how);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr item);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr device);

    /// <summary>The target is this machine, so what a list says can be held against what Windows says here.</summary>
    private static bool Complete(string list, ListRow[] rows)
    {
        bool All(IEnumerable<string> expected, int column)
        {
            var missing = expected.Except(rows.Select(r => Convert.ToString(r.Cells[column]) ?? ""), StringComparer.OrdinalIgnoreCase).ToArray();
            if (missing.Length > 0) Console.WriteLine($"  {list} lacks: {string.Join("; ", missing.Take(8))}");
            return missing.Length == 0;
        }
        return list switch
        {
            "Services" => All(["EventLog", "LanmanServer", "Schedule", "WinRM", "Winmgmt"], 1),
            "Processes" => All(["explorer", "BerAdmin.UiChecks", "lsass"], 0) && rows.Count(r => r.Cells[4] is string { Length: > 0 }) > rows.Length / 2,
            "Disks" => All(DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.Name[..2]), 0),
            "Adapters" => rows.Any(r => ((string)r.Cells[4]!).Contains('.')),
            "ComputerPolicies" => All(["Configure Automatic Updates", "Do not display the lock screen", "Example"], 0) && rows.Any(r => r.Cells[0] is "Configure Automatic Updates" && r.Cells[1] is Word { Key: "StateDisabled" }) && All(["Local Group Policy"], 3),
            "UserPolicies" => All(["Remove Notifications and Action Center", "Enable screen saver"], 0) && rows.All(r => r.Cells[4] is string { Length: > 0 }),
            "PolicyObjects" => All(["Local Group Policy"], 0) && rows.All(r => r.Cells[2] is Word { Key: "GpoApplied" }),
            "Firewall" => rows.Length > 100, "Tasks" => rows.Length > 50, "Certificates" => rows.Length > 10, "Devices" => rows.Length > 30,
            _ => true
        };
    }

    /// <summary>What the pages cannot show from outside: work side by side, giving up, ending a process, both ways in.</summary>
    private static void Remote(string target)
    {
        using (var computer = Connect(target, account))
        {
            check("connected through PsExec with the account", computer is { Route: "PsExec", AccountName: AccountName } && computer.Endpoint.Fqdn == target);
            var clock = Stopwatch.StartNew();
            var both = new[] { TargetLists.Services, TargetLists.Applications }.Select(l => Task.Run(() => computer.ReadAsync(l, CancellationToken.None))).ToArray();
            Matches(Wait(both[1]), target);
            check("two lists are read at the same time", Wait(both[0]).Rows.Length > 50);
            Console.WriteLine($"  both lists: {clock.Elapsed.TotalSeconds:N1} s");

            // Turkish letters, a failing program and an error must arrive as they were on the target.
            var answer = Wait(Run(computer, "Write-Output 'ğüşıöç İ'; & ([Environment]::SystemDirectory + '\\cmd.exe') /c exit 3"));
            check("text and exit code arrive unchanged", answer is { Text: "ğüşıöç İ", Exit: 3 });
            answer = Wait(Run(computer, "Get-Item 'C:\\no such file'"));
            check("an error on the target is reported", answer.Exit == 1 && answer.Text.Contains("no such file"));

            using (var victim = Process.Start(new ProcessStartInfo("ping.exe", "-n 600 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!)
            {
                answer = Wait(Run(computer, TargetLists.EndProcess([victim.Id], "notepad")));
                check("a process that has another name by now is left alone", answer.Exit == 1 && !victim.HasExited);
                var listed = Wait(Task.Run(() => computer.ReadAsync(TargetLists.Processes, CancellationToken.None))).Rows.Any(r => r.Cells[1] is decimal id && id == victim.Id);
                var clean = Wait(Task.Run(() => computer.EndAsync([victim.Id], "ping", CancellationToken.None)));
                check("a process from the list can be ended", listed && clean is null && victim.WaitForExit(5000) && !computer.NeedsSystem);
                check("one that is gone already is no error", Wait(Task.Run(() => computer.EndAsync([victim.Id], "ping", CancellationToken.None))) is null);
                answer = Wait(Task.Run(() => computer.RunAsync("[Security.Principal.WindowsIdentity]::GetCurrent().User.Value", TimeSpan.FromMinutes(1), CancellationToken.None, system: true)));
                check("SYSTEM of the target can be used", answer is { Exit: 0, Text: "S-1-5-18" });
            }
            GivenUp(computer);
            // The target is this same machine, where Windows uses the sign-in that is there already. Test-SeparateAccount.ps1 looks at the account.
            Scripts.Work(check, computer, Environment.MachineName + "/" + Environment.UserName);
            Scripts.Endless(check, computer);
        }
        foreach (var (name, signedIn) in new[] { (target.Split('.')[0], false), (Dns.GetHostAddresses(target).Single().ToString(), true) })
            using (var computer = Connect(name, signedIn ? account : null))
                check($"connected through PsExec to {name}", computer.Route == "PsExec" && computer.Snapshot.ComputerName == Environment.MachineName &&
                    computer.AccountName == (signedIn ? AccountName : Environment.UserDomainName + "\\" + Environment.UserName));

        var failure = "";
        try { Connect(target, account, Path.Combine(Environment.SystemDirectory, "no-such-program.exe")).Dispose(); failure = "connected"; }
        catch (RemoteFailure e) { failure = e.Key; }
        Console.WriteLine("  with a PsExec that does not start: " + failure);
        check("no answer file stays on the target after all this", Until(30, () => AnswerFiles().Length == 0));
    }

    private static Task<RemoteAnswer> Run(RemoteComputer computer, string body, IProgress<string>? live = null, CancellationToken cancellation = default) =>
        Task.Run(() => computer.RunAsync(body, TimeSpan.FromMinutes(2), cancellation, live: live));

    /// <summary>A command that is given up must end on the target too, and take its answer file along.</summary>
    private static void GivenUp(RemoteComputer computer)
    {
        using var stop = new CancellationTokenSource();
        var before = Ids("PING");
        var seen = "";
        var clock = Stopwatch.StartNew();
        var run = Run(computer, "Write-Output 'started'; & ([Environment]::SystemDirectory + '\\ping.exe') -n 600 127.0.0.1", new Now(text => seen = text), stop.Token);
        var live = Until(40, () => seen.Contains("started") && seen.Contains("127.0.0.1"));
        var running = Ids("PING").Except(before).Count();
        Console.WriteLine($"  live output over {computer.Route} after {clock.Elapsed.TotalSeconds:N1} s: {Head(seen)}; {running} running");
        check($"output arrives over {computer.Route} while the command runs", live && running == 1 && !run.IsCompleted);
        clock.Restart();
        stop.Cancel();
        var canceled = false;
        try { Wait(run); } catch (OperationCanceledException) { canceled = true; }
        check($"giving up over {computer.Route} returns at once", canceled && clock.Elapsed.TotalSeconds < 5);
        check($"the command given up over {computer.Route} ends on the target and leaves nothing", Until(60, () => !Ids("PING").Except(before).Any() && AnswerFiles().Length == 0));
        Console.WriteLine($"  after {clock.Elapsed.TotalSeconds:N1} s {Ids("PING").Except(before).Count()} running there");

        // Given up while it may still be on its way: then it must not begin after all, or not go on.
        before = Ids("PING");
        foreach (var wait in new[] { 100, 900, 1700 })
        {
            using var early = new CancellationTokenSource(wait);
            try { Wait(Run(computer, "& ([Environment]::SystemDirectory + '\\ping.exe') -n 600 127.0.0.1", cancellation: early.Token)); } catch (OperationCanceledException) { }
        }
        Thread.Sleep(12_000);
        check($"a command that was given up at once does not go on over {computer.Route}", Until(60, () => !Ids("PING").Except(before).Any()));
        Console.WriteLine($"  of those given up at once {Ids("PING").Except(before).Count()} running there");

        // What measures in a loop would otherwise go on for as long as it may.
        if (computer.Route == "WinRM")
        {
            before = Ids("wsmprovhost");
            var follows = Follows(computer);
            check("the resource monitor over WinRM ends on the target as well", follows && Until(60, () => !Ids("wsmprovhost").Except(before).Any()));
        }

        // PsExec removes its service after each use, which gets in the way of whatever comes next.
        foreach (var pause in new[] { 0, 400, 800, 1200, 1600 })
        {
            using var again = new CancellationTokenSource();
            run = Run(computer, "Start-Sleep 60", cancellation: again.Token);
            Thread.Sleep(2500);
            again.Cancel();
            try { Wait(run); } catch (OperationCanceledException) { }
            Thread.Sleep(pause);
            clock.Restart();
            string next;
            try { next = Wait(Run(computer, "Write-Output 'here'")).Text; }
            catch (Exception e) when (e is RemoteFailure or TimeoutException) { next = ConnectedComputerExtensions.Explain(e); }
            Console.WriteLine($"  next command: {next}, {clock.Elapsed.TotalSeconds:N1} s");
            check($"the next command over {computer.Route} works {pause} ms after one was given up", next == "here");
        }
    }

    private sealed class Now(Action<string> report) : IProgress<string> { public void Report(string value) => report(value); }

    /// <summary>The target is this machine, so the list can be held against its registry.</summary>
    private static void Matches(Listing read, string name)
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
        var got = read.Rows.Select(r => r.Cells[0] + "|" + r.Cells[1]).ToArray();
        var missing = expected.Except(got).Concat(got.Except(expected)).ToArray();
        if (missing.Length > 0) Console.WriteLine("  differs: " + string.Join("; ", missing.Take(10)));
        check($"application list on {name} is complete", read.Machine == Environment.MachineName && got.Length == expected.Count && missing.Length == 0);
    }

    /// <summary>Only the program that Microsoft signed is started, whatever lies in the folder.</summary>
    private static void Forged()
    {
        var folder = PsExec.Folder;
        PsExec.Folder = Directory.CreateTempSubdirectory("beradmin").FullName;
        try
        {
            var place = Path.Combine(PsExec.Folder, "PsExec64.exe");
            check("an empty folder has no PsExec", Wait(PsExec.FindAsync()) is { Path: null, Refused: null });
            File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), place);
            check("another Microsoft program under its name is refused", Wait(PsExec.FindAsync()) is { Path: null, Refused.Key: "PsExecOther" });
            var bytes = File.ReadAllBytes(tool);
            bytes[bytes.Length / 2] ^= 1;
            File.WriteAllBytes(place, bytes);
            var changed = Wait(PsExec.FindAsync());
            Console.WriteLine($"  changed: {changed.Refused?.Key} {changed.Refused?.Message}");
            check("a changed PsExec is refused", changed is { Path: null, Refused.Key: "PsExecUnsigned" });
            var message = "";
            try { Wait(Task.Run(async () => { await PsExec.DownloadAsync(CancellationToken.None, "https://download.sysinternals.com/files/no-such-file.zip"); return 0; })); }
            catch (Exception e) when (e is System.Net.Http.HttpRequestException or InvalidDataException) { message = e.Message; }
            Console.WriteLine("  failed download: " + message);
            check("a failed download is reported and leaves nothing behind", message.Length > 0 && Directory.GetFiles(PsExec.Folder).SequenceEqual([place]));
            File.Copy(tool, Path.Combine(PsExec.Folder, "PsExec.exe"));
            check("a copy put there by hand is taken", Wait(PsExec.FindAsync()).Path?.EndsWith(@"\PsExec.exe") == true);
            // The folder now holds a changed copy and a good one.
            check("a bad copy does not hide a good one in a folder that is added", Wait(PsExec.AddAsync(PsExec.Folder)) == place && Wait(PsExec.FindAsync()).Path == place);
        }
        finally { Directory.Delete(PsExec.Folder, true); PsExec.Folder = folder; }
    }

    // ---- Consoles on the target ----

    private static void Consoles(string target)
    {
        // It ends by itself after some minutes without use.
        PowerShell(RemoteRegistry.Start);
        var address = Dns.GetHostAddresses(target).Single();
        foreach (var (name, signedIn) in new[] { (target, true), (target.Split('.')[0], false), (address.ToString(), false) })
            foreach (var kind in Enum.GetValues<HandoffKind>())
            {
                if (Handoff.IsShell(kind)) continue; // Shells() types into these.
                if (kind == HandoffKind.RemoteAssistance && !File.Exists(Path.Combine(Environment.SystemDirectory, "msra.exe")))
                {
                    if (name == target) Console.WriteLine("  Remote Assistance is not part of this Windows edition");
                    continue;
                }
                // Remote Assistance allows one session at a time, and the last one can outlive its window.
                foreach (var last in Process.GetProcessesByName("msra")) { last.Kill(); last.WaitForExit(10_000); }
                var label = $"{kind} on {name}{(signedIn ? " with the account" : "")}";
                using var launcher = Launcher(signedIn);
                var endpoint = Wait(TargetResolver.ResolveAsync(name, CancellationToken.None));
                var windows = Opened(() => Wait(Task.Run(async () => { await Handoff.RunAsync(endpoint, kind, launcher, CancellationToken.None, later: Heard); return 0; })),
                    window => Names(kind, window, endpoint.Fqdn) && Saved(kind, endpoint.Fqdn, signedIn), out var seen);
                Console.WriteLine($"  {label}: {seen}");
                check("console " + label, windows);
                if (signedIn && kind == HandoffKind.Rdp) check("the account for Remote Desktop is forgotten with its window", Until(20, () => SavedCredential.Read("TERMSRV/" + endpoint.Fqdn) is null));
            }
    }

    private static bool Saved(HandoffKind kind, string name, bool signedIn) => kind != HandoffKind.Rdp || !signedIn ||
        SavedCredential.Read("TERMSRV/" + name) is { Persist: SavedCredential.Session } saved && saved.User.EndsWith(@"\remoteadmin");

    /// <summary>The console names the target itself, so a console that quietly shows this computer does not pass.</summary>
    private static bool Names(HandoffKind kind, IntPtr window, string name)
    {
        var title = Title(window);
        bool Has(string text) => text.Contains(name, StringComparison.OrdinalIgnoreCase);
        return kind switch
        {
            // The address bar starts with the computer whose registry it is.
            HandoffKind.Registry => title == "Registry Editor" && Labels(window).Any(text => text.StartsWith(IPAddress.TryParse(name, out _) ? name : name.Split('.')[0], StringComparison.OrdinalIgnoreCase)),
            // These find out that the target is this very machine. Misdirected() shows that they do follow a name.
            HandoffKind.EventViewer => Labels(window).Any(text => Has(text) || text == "Event Viewer (Local)"),
            HandoffKind.LocalUsers => Has(title) || title.Contains("Users and Groups (Local)"),
            HandoffKind.SystemInformation => title == "System Information" && Labels(window).Any(text => text.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)),
            // Windows 11 refuses a desktop session to the machine it runs on. Misdirected() shows that the name is followed.
            HandoffKind.Rdp => Has(title) || Labels(window).Any(text => Has(text) || text.Contains("already have a console session in progress")) || CertificateOf(window),
            // It never shows the name. By address the offer is accepted: the target opens its own side, and because that is this
            // machine, Windows then says a session is open already. By name this machine refuses its own sign-in.
            HandoffKind.RemoteAssistance => Labels(window).Any(text =>
                text is "Your offer to help could not be sent" or "You already have a Remote Assistance session open"),
            _ => Has(title) || Labels(window).Any(Has)
        };
    }

    /// <summary>
    /// Signed in with the saved account, Remote Desktop next asks about the certificate that the target has shown. The window
    /// with the name can be gone by then, and this one keeps the name to itself, but it does say whose certificate it is.
    /// </summary>
    private static bool CertificateOf(IntPtr window) => Labels(window) is var texts && texts.Any(t => t.StartsWith("Name in the certificate from the remote computer")) &&
        texts.Contains(Environment.MachineName, StringComparer.OrdinalIgnoreCase);

    /// <summary>A name that does not exist must reach the console. One that ignores it would show this computer instead.</summary>
    private static void Misdirected()
    {
        foreach (var signedIn in new[] { true, false })
            foreach (var kind in new[] { HandoffKind.ComputerManagement, HandoffKind.ServiceConsole, HandoffKind.EventViewer, HandoffKind.LocalUsers,
                HandoffKind.GroupPolicy, HandoffKind.SystemInformation, HandoffKind.Rdp })
            {
                using var launcher = Launcher(signedIn);
                var follows = Opened(() => Start(launcher, kind, Nobody),
                    window => Labels(window).Append(Title(window)).Any(text => text.Contains(Nobody.Fqdn, StringComparison.OrdinalIgnoreCase)), out var seen);
                Console.WriteLine($"  {kind} on a missing computer: {seen}");
                check($"console {kind} never shows this computer instead{(signedIn ? ", with the account" : "")}", follows);
            }

        // Registry Editor always begins with this computer, so a failure must be said and leave the question with the name open.
        var failure = "";
        var asks = Opened(() => { try { using var launcher = Launcher(signedIn: true); Start(launcher, HandoffKind.Registry, Nobody); } catch (RemoteFailure e) { failure = e.Key + ": " + e.Message; } },
            window => Labels(window).Any(text => text.Contains("no-such-machine", StringComparison.OrdinalIgnoreCase)), out var shown);
        Console.WriteLine($"  Registry on a missing computer: {failure}; {shown}");
        check("the registry of a missing computer is reported and still asked for", failure.StartsWith("RegistryNotConnected") && asks);
    }

    private static void Start(WindowsClientLauncher launcher, HandoffKind kind, InventoryEndpoint on)
    {
        heard = "";
        Wait(Task.Run(async () => { await launcher.StartAsync(kind, on, Heard, CancellationToken.None); return 0; }));
    }

    /// <summary>What BerAdmin says about a command window after it was opened.</summary>
    private static string heard = "";
    private static void Heard(string text) { heard = text; Console.WriteLine("  later: " + text); }

    private static InventoryEndpoint Nobody { get; } = new("no-such-machine.lab.test", IPAddress.Parse("10.255.255.1"));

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

    private const string Where = "\"$((Get-Process -Id (Get-CimInstance Win32_Process -Filter \"ProcessId=$PID\").ParentProcessId).ProcessName) $env:USERNAME $($PWD.Path)\" | Set-Content '{0}'";
    private const string Over = "\"$((Get-Process -Id $PID).ProcessName) $($PSSenderInfo.ConnectionString)\" | Set-Content '{0}'";
    private const string Prompt = "echo %COMPUTERNAME% %PROMPT%> \"{0}\"";
    private static string Prompted => $"{Environment.MachineName} [{Environment.MachineName}] $P$G";

    private static void ThroughPsExec(string target)
    {
        foreach (var (name, signedIn) in new[] { (target, true), (target.Split('.')[0], false), (Dns.GetHostAddresses(target).Single().ToString(), true) })
        {
            using var launcher = Launcher(signedIn);
            Shells(name, "through PsExec" + (signedIn ? " with the account" : ""), launcher, false,
                (HandoffKind.PowerShell, "powershell", Where, $@"PSEXESVC {Environment.UserName} C:\"),
                (HandoffKind.CommandPrompt, "cmd", Prompt, Prompted));
        }
        ClosedWithTheMouse(target);
    }

    private static void WithoutAdminShare(string target)
    {
        PowerShell("net.exe share 'ADMIN$' /delete /y");
        try
        {
            using var computer = Connect(target, account);
            check("WinRM takes over when the target has no administrative share", computer.Route == "WinRM" && computer.Snapshot.ComputerName == Environment.MachineName);
        }
        catch (Exception e) when (e is RemoteFailure or TimeoutException)
        {
            Console.WriteLine("  " + ConnectedComputerExtensions.Explain(e));
            check("WinRM takes over when the target has no administrative share", false);
        }
        // Windows sets the administrative shares up again with the service.
        finally { PowerShell("Restart-Service LanmanServer -Force"); }
        check("the administrative share is back", Until(20, () => Directory.Exists($@"\\{target}\ADMIN$\Temp")));
    }

    /// <summary>The credential for Remote Desktop makes way for whatever was there, unless the user has changed it since.</summary>
    private static void TakenBack()
    {
        const string place = "TERMSRV/beradmin-check.lab.test";
        var signIn = new NetworkSignIn(null, "remoteadmin", () => App.Accounts.Password(account));
        var (old, later) = (new SavedCredential("before", [1, 2, 3, 4], SavedCredential.Session), new SavedCredential("later", [5, 6, 7, 8], SavedCredential.Session));
        try
        {
            signIn.Save(place)();
            check("a credential that was not there before is gone afterwards", SavedCredential.Read(place) is null);
            old.Write(place);
            var takeBack = signIn.Save(place);
            check("Remote Desktop finds the chosen account", SavedCredential.Read(place)?.User == "remoteadmin");
            takeBack();
            check("the credential from before is back", SavedCredential.Read(place)?.Mark == old.Mark);
            takeBack = signIn.Save(place);
            later.Write(place);
            takeBack();
            check("a credential that the user changed meanwhile stays", SavedCredential.Read(place)?.Mark == later.Mark);
            takeBack = signIn.Save(place);
            SavedCredential.Delete(place);
            takeBack();
            check("a credential that the user removed meanwhile stays away", SavedCredential.Read(place) is null);
        }
        finally { SavedCredential.Delete(place); }
    }

    /// <summary>The way in when PsExec does not work on the target, on both ports of WinRM.</summary>
    private static void ThroughWinRm(string target)
    {
        foreach (var port in new[] { 5986, 5985 })
        {
            if (port == 5985) PowerShell("Get-ChildItem WSMan:\\localhost\\Listener | Where-Object { $_.Keys -contains 'Transport=HTTPS' } | Remove-Item -Recurse -Force");
            foreach (var signedIn in new[] { true, false })
            {
                // Another program in PsExec's place stands for a target where PsExec is blocked.
                using (var computer = Connect(target, signedIn ? account : null, Path.Combine(Environment.SystemDirectory, "whoami.exe")))
                {
                    check($"WinRM on {port} takes over when PsExec does not work", computer.Route == "WinRM" && computer.Snapshot.ComputerName == Environment.MachineName);
                    foreach (var list in TargetLists.All)
                    {
                        var clock = Stopwatch.StartNew();
                        int rows;
                        try { rows = Wait(Task.Run(() => computer.ReadAsync(list, CancellationToken.None))).Rows.Length; }
                        catch (Exception e) when (e is RemoteFailure or FormatException) { Console.WriteLine("  " + ConnectedComputerExtensions.Explain(e)); rows = -1; }
                        Console.WriteLine($"  list {list.Id} over {port}: {rows} rows, {clock.Elapsed.TotalSeconds:N1} s");
                        check($"list {list.Id} over {port}", rows > 0 || rows == 0 && Program.MayBeEmpty(list));
                    }
                    check($"the resource monitor over {port}", Follows(computer));
                    if (signedIn) GivenUp(computer);
                    Scripts.Work(check, computer, Environment.MachineName + "/" + Environment.UserName);
                    foreach (var id in new[] { "IpConfig", "WhoAmI", "Users", "GpResult", "Klist" })
                    {
                        var answer = Wait(Run(computer, Toolbox.Command(id).TargetBody));
                        Console.WriteLine($"  {id} over {port}: {answer.Exit}: {Head(answer.Text)}");
                        check($"ready command {id} over {port}", answer.Exit == 0 || signedIn && id == "WhoAmI" && OwnGroupsUnread(answer.Text));
                    }
                }
                if (signedIn) Lines(target, port);
                using var launcher = Launcher(signedIn, winRm: true, port == 5986);
                Shells(target, $"over {port}{(signedIn ? " with the account" : "")}", launcher, true,
                    // Each window has a process of its own on the target side, which exists only while a remote session is open.
                    (HandoffKind.PowerShell, "wsmprovhost", Over, $"wsmprovhost http{(port == 5986 ? "s" : "")}://{target}:{port}/"),
                    (HandoffKind.CommandPrompt, "winrshost", Prompt, Prompted));
                if (!signedIn) continue;
                using var plain = Launcher(signedIn, winRm: true, port == 5986, withoutPowerShell: true);
                Shells(target, $"over {port} without this computer's PowerShell", plain, true, (HandoffKind.PowerShell, "winrshost", Where, "cmd " + Environment.UserName));
            }
        }
    }

    /// <summary>Waits for some measurements and gives up the rest.</summary>
    internal static bool Follows(IConnectedComputer computer)
    {
        using var stop = new CancellationTokenSource();
        var meter = new ResourceMeter();
        var (lines, readings) = (0, 0);
        var clock = Stopwatch.StartNew();
        var run = Task.Run(() => computer.FollowAsync(ResourceMeter.Body, ResourceMeter.Budget, new Now(line => { lines++; if (meter.Next(line, DateTime.Now) is { Processes.Length: > 10, MemoryPercent: > 0 }) readings++; }), stop.Token));
        var follows = Until(60, () => readings >= 4 || run.IsCompleted) && readings >= 4;
        Console.WriteLine($"  resources over {computer.Route}: {readings} of {lines} after {clock.Elapsed.TotalSeconds:N1} s {run.Exception?.InnerException?.Message}");
        stop.Cancel();
        try { Wait(run); return false; } catch (OperationCanceledException) { return follows; } catch (RemoteFailure e) { Console.WriteLine("  " + e.Text); return false; }
    }

    /// <summary>
    /// The cross in the corner gives PsExec no time to tidy up. The shell on the target must end all the same, and the
    /// service that stays behind must go with the next use.
    /// </summary>
    private static void ClosedWithTheMouse(string name)
    {
        var before = Windows();
        var shells = Ids("cmd");
        using var launcher = Launcher(signedIn: true);
        Start(launcher, HandoffKind.CommandPrompt, new(name, IPAddress.Loopback));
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
        Connect(name, account).Dispose();
        check("the next use leaves no service behind", Until(20, () => Ids("PSEXESVC").Count == 0 && !File.Exists(Environment.ExpandEnvironmentVariables(@"%SystemRoot%\PSEXESVC.exe"))));
    }

    /// <summary>Opens a remote PowerShell and CMD window the way the app does, types a command and reads what it wrote.</summary>
    private static void Shells(string name, string way, WindowsClientLauncher launcher, bool winRm, params (HandoffKind Kind, string Host, string Command, string Expected)[] cases)
    {
        foreach (var (kind, host, command, expected) in cases)
        {
            var label = $"{kind} on {name} {way}";
            var file = Path.Combine(Path.GetTempPath(), $"beradmin-{Guid.NewGuid():N}.txt");
            var hosts = Ids(host);
            // Only PowerShell's own session still needs a shell of this computer.
            var program = !winRm ? "PsExec64" : kind == HandoffKind.PowerShell && !launcher.WithoutPowerShell ? "powershell" : "winrs";
            var windows = Ids(program);
            var endpoint = Wait(TargetResolver.ResolveAsync(name, CancellationToken.None));
            heard = "";
            Wait(Task.Run(async () => { await Handoff.RunAsync(endpoint, kind, launcher, CancellationToken.None, later: Heard); return 0; }));
            var window = 0;
            Until(20, () => (window = Newest(program, windows)) != 0);
            // The other end of the session, which runs on this machine too.
            bool Session() => Ids(host).Except(hosts).Any(id => id != window);
            var connected = Until(40, Session);
            // A second try has a window of its own.
            window = Newest(program, windows);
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
            check("the window goes with the session: " + label, Until(20, () => !Ids(program).Contains(window)));
        }
    }

    /// <summary>A window that could not connect must not take the next command on this computer.</summary>
    private static void NoLocalPrompt()
    {
        foreach (var winRm in new[] { false, true })
            foreach (var kind in Enum.GetValues<HandoffKind>().Where(Handoff.IsShell))
            {
                var signedIn = kind != HandoffKind.CommandPrompt;
                var label = $"{kind}{(winRm ? "" : " through PsExec")} on a missing computer";
                var windows = Ids("powershell");
                using var launcher = Launcher(signedIn, winRm);
                Start(launcher, kind, Nobody);
                if (winRm && kind == HandoffKind.PowerShell)
                {
                    Until(20, () => Ids("powershell").Except(windows).Any());
                    StaysRemote(Newest("powershell", windows), label);
                    continue;
                }
                var ended = App.Text("ShellEnded").Split('{')[0];
                check("the window closes and BerAdmin says why: " + label, Until(60, () => heard.StartsWith(ended)) && heard.Length > ended.Length + 12 && !Ids("powershell").Except(windows).Any());
            }
    }

    private static void StaysRemote(int window, string label)
    {
        var told = Until(60, () => Closed(Screen(window)));
        if (!told || label.EndsWith("missing computer")) Console.WriteLine($"  {label} shows:{Environment.NewLine}{Screen(window)}");
        check("says that there is no session: " + label, told);
        var file = Path.Combine(Path.GetTempPath(), $"beradmin-local-{Guid.NewGuid():N}.txt");
        Type(window, $"Set-Content '{file}' local");
        check("closes instead of running a command here: " + label, Until(20, () => !Ids("powershell").Contains(window)) && !File.Exists(file));
    }

    /// <summary>The message is longer than a line of the window.</summary>
    internal static bool Closed(string screen) => screen.Contains(App.Text("ShellClosed").Split('.')[0]);

    /// <summary>The window. A PowerShell on the target runs on this machine as well, but starts later.</summary>
    internal static int Newest(string program, HashSet<int> before) =>
        Process.GetProcessesByName(program).Where(p => !before.Contains(p.Id)).MinBy(p => p.StartTime)?.Id ?? 0;

    internal static HashSet<int> Ids(string process) => Process.GetProcessesByName(process).Select(p => p.Id).ToHashSet();

    internal static bool Until(int seconds, Func<bool> done)
    {
        for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < seconds; Thread.Sleep(500)) if (done()) return true;
        return done();
    }

    /// <summary>Types a line into another process's console window, as a person would.</summary>
    internal static void Type(int process, string line) => InConsole(process, "CONIN$", console =>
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

    internal static string Screen(int process) => InConsole(process, "CONOUT$", console =>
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
    [DllImport("kernel32.dll")] internal static extern bool FreeConsole();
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

    private static void ChangingCommands(string target)
    {
        foreach (var command in Toolbox.Commands.Where(c => c.ChangesSystem && !c.NeedsElevation))
        {
            var result = Wait(Task.Run(() => CommandRunner.RunAsync(command.Plan(), CancellationToken.None)));
            Console.WriteLine($"  {command.Id}: exit {result.ExitCode}: {Head(result.Output)}");
            check("changing command " + command.Id, result.ExitCode == 0 || Excused(command.Id, result.Output));
        }

        // The long repairs run once, on the target; here only the way to an administrator differs.
        foreach (var command in Toolbox.Commands.Where(c => c.NeedsElevation && c.Id is not ("SfcScan" or "DismRestore" or "DismCleanup" or "DismScan" or "DismAnalyze" or "DefenderScan" or "WinsockReset")))
        {
            var clock = Stopwatch.StartNew();
            // These machines have no prompt for an administrator; everything else is the way that people take.
            var (code, output) = Wait(Task.Run(() => ElevatedHost.RunAsync(command, OutputPanel.Budget(command, false), new Now(_ => { }), CancellationToken.None))) ?? new(-1, "declined");
            Console.WriteLine($"  {command.Id}: exit {code}, {clock.Elapsed.TotalSeconds:N0} s: {Head(output)}");
            // No ConfigMgr or Intune client here: those two can only show that the failure is reported.
            if (command.Id is "SccmMachinePolicy" or "RestartIntune") check($"{command.Id} reports a missing client", code != 0);
            else check("administrator command " + command.Id, code == 0 || Excused(command.Id, output));
        }

        using var computer = Connect(target, account);
        // Settings first: a Winsock reset at the end is the only step that wants a restart.
        foreach (var command in Toolbox.Commands.Where(c => c.ChangesSystem).OrderBy(c => c.Id == "WinsockReset"))
        {
            var clock = Stopwatch.StartNew();
            string text;
            int? exit = null;
            var reports = 0;
            try
            {
                var answer = Wait(Task.Run(() => computer.RunAsync(command.TargetBody, OutputPanel.Budget(command, true), CancellationToken.None, command.PrintsUnicode,
                    command.ShowsProgress, new Now(_ => reports++))));
                (text, exit) = (answer.Text, answer.Exit);
            }
            catch (Exception e) when (e is RemoteFailure or TimeoutException) { text = ConnectedComputerExtensions.Explain(e); }
            Console.WriteLine($"  on the target {command.Id}: exit {exit}, {clock.Elapsed.TotalSeconds:N0} s, {reports} looks in between");
            foreach (var line in text.Split('\n').Take(command.ShowsProgress ? 20 : 4)) Console.WriteLine("    | " + line.TrimEnd());
            if (command.Id is "SccmMachinePolicy" or "RestartIntune") check($"{command.Id} on the target reports a missing client", exit is > 0 && text.Length > 20);
            // Windows says nothing when it begins or stops counting down to a restart.
            else check("changing command on the target " + command.Id, (exit == 0 || Excused(command.Id, text)) && (text.Length > 10 || command.Id is "Restart" or "RestartCancel") && text.Split('\n').Length < 40);
            if (command.Category == CommandCategory.Disk)
            {
                var planned = Said("(Get-ItemProperty 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\Session Manager').BootExecute -join ' / '");
                Console.WriteLine("    before Windows starts: " + planned);
                check("what Windows does before it starts, after " + command.Id, planned.Contains("autocheck autochk") && planned.Contains(@"\??\C:", StringComparison.OrdinalIgnoreCase) == (command.Id != "ChkdskCancel"));
                var waits = Wait(Task.Run(() => computer.RunAsync(Toolbox.Command("PendingReboot"), TimeSpan.FromMinutes(2), null, CancellationToken.None)));
                check("and what waits for a restart says so", waits.Text.Contains("Disk check") == (command.Id != "ChkdskCancel"));
            }
        }
    }

    // ---- What a company forbids on this computer ----

    /// <summary>
    /// AppLocker as a company sets it up: the user who sits here may start neither PowerShell nor the consoles, the account
    /// may. BerAdmin then starts them as the account altogether, the way "Run as different user" does.
    /// </summary>
    private static void Forbidden(string target)
    {
        var folder = Directory.CreateTempSubdirectory("beradmin-rules").FullName;
        string At(string name) => Path.Combine(folder, name);
        var me = System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;
        static string Rule(string action, string who, string path) => $"<FilePathRule Id='{Guid.NewGuid()}' Name='{path}' Description='' UserOrGroupSid='{who}' Action='{action}'>" +
            $"<Conditions><FilePathCondition Path='{path}'/></Conditions></FilePathRule>";
        static string Rules(string mode, string rules) => $"<AppLockerPolicy Version='1'><RuleCollection Type='Exe' EnforcementMode='{mode}'>{rules}</RuleCollection></AppLockerPolicy>";
        File.WriteAllText(At("on.xml"), Rules("Enabled", Rule("Allow", "S-1-1-0", "*") + Rule("Deny", me, @"%SYSTEM32%\mmc.exe") + Rule("Deny", me, @"%SYSTEM32%\WindowsPowerShell\v1.0\powershell.exe")));
        File.WriteAllText(At("off.xml"), Rules("NotConfigured", ""));
        PowerShell(RemoteRegistry.Start);

        // One PowerShell for both changes: it is running already when the rule comes that forbids the next one.
        // A policy becomes rules in a task of Windows, which a change to the local policy does not start, and which is
        // disabled on some servers. There the service does it, if it runs already when the policy changes.
        const string task = @"-TaskPath '\Microsoft\Windows\AppID\' -TaskName PolicyConverter";
        const string convert = $"gpupdate.exe /target:computer /force | Out-Null; Start-ScheduledTask {task}";
        using var rules = Process.Start(new ProcessStartInfo(CommandRunner.ProgramPath("powershell.exe"), ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command",
            $"$ErrorActionPreference = 'Stop'; Start-Service AppIDSvc; Enable-ScheduledTask {task} | Out-Null; Set-AppLockerPolicy -XmlPolicy '{At("on.xml")}'; {convert}; while (!(Test-Path '{At("done")}')) {{ Start-Sleep 1 }}; Set-AppLockerPolicy -XmlPolicy '{At("off.xml")}'; {convert}"])
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true })!;
        System.ComponentModel.Win32Exception? refused = null;
        bool IsForbidden()
        {
            try { using var quiet = Process.Start(new ProcessStartInfo(CommandRunner.ProgramPath("powershell.exe"), "-NoProfile -Command exit") { UseShellExecute = false, CreateNoWindow = true }); return false; }
            catch (System.ComponentModel.Win32Exception e) { refused = e; return true; }
        }
        try
        {
            var forbidden = Until(120, IsForbidden);
            Console.WriteLine($"  AppLocker: {refused?.NativeErrorCode} {refused?.Message}; the rules are {(rules.HasExited ? "gone: " + rules.StandardError.ReadToEnd() : "in force")}");
            check("a company's refusal is recognized", forbidden && LocalPolicy.Refuses(refused!));
            if (!forbidden) return;

            var endpoint = Wait(TargetResolver.ResolveAsync(target, CancellationToken.None));
            string Failure(WindowsClientLauncher launcher, HandoffKind kind)
            {
                try { Start(launcher, kind, endpoint); return "opened"; }
                catch (RemoteFailure e) { Console.WriteLine($"  {kind}: {e.Text}"); return e.Key; }
            }
            using (var launcher = Launcher(signedIn: false)) check("a forbidden console is named", Failure(launcher, HandoffKind.ServiceConsole) == "LocalBlocked");
            foreach (var kind in new[] { HandoffKind.ServiceConsole, HandoffKind.EventViewer, HandoffKind.ComputerManagement })
            {
                using var launcher = Launcher(signedIn: true);
                var opened = Opened(() => Start(launcher, kind, endpoint), window => Names(kind, window, endpoint.Fqdn), out var seen);
                Console.WriteLine($"  forbidden here, allowed to the account: {kind}: {seen}");
                check($"{kind} opens as the account where it is forbidden to the user", opened);
            }

            // PsExec holds these windows, so the rule does not matter to them. On this target, which is the same machine, PowerShell itself is forbidden as well.
            using (var launcher = Launcher(signedIn: true))
                Shells(target, "through PsExec under a company's rules", launcher, false, (HandoffKind.CommandPrompt, "cmd", Prompt, Prompted));
            using (var launcher = Launcher(signedIn: true, winRm: true))
            {
                var sessions = Ids("wsmprovhost");
                var opened = Opened(() => Start(launcher, HandoffKind.PowerShell, endpoint), window => Title(window).Contains("PowerShell") && Ids("wsmprovhost").Except(sessions).Any(), out var seen);
                Console.WriteLine("  PowerShell over WinRM: " + seen);
                check("PowerShell over WinRM opens as the account where it is forbidden to the user", opened);
            }

            const string policies = @"Software\Microsoft\Windows\CurrentVersion\Policies\System";
            using (var system = Registry.CurrentUser.CreateSubKey(policies)) system.SetValue("DisableRegistryTools", 1);
            try
            {
                using (var launcher = Launcher(signedIn: false)) check("a forbidden Registry Editor is named", Failure(launcher, HandoffKind.Registry) == "RegistryBlocked");
                using var own = Launcher(signedIn: true);
                var opened = Opened(() => Start(own, HandoffKind.Registry, endpoint), window => Names(HandoffKind.Registry, window, endpoint.Fqdn), out var seen);
                Console.WriteLine("  Registry Editor forbidden to the user: " + seen);
                check("Registry Editor opens as the account where it is forbidden to the user", opened);
            }
            finally { using var system = Registry.CurrentUser.CreateSubKey(policies); system.DeleteValue("DisableRegistryTools", false); }
        }
        finally
        {
            File.WriteAllText(At("done"), "");
            rules.WaitForExit(120_000);
            check("the company's rules are gone again", Until(60, () => !IsForbidden()));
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

    /// <summary>
    /// With an account chosen, a machine that is its own target signs in with a copy of the current user's sign-in, and
    /// whoami cannot read the groups of that. Separate.cs has the same command read them from another computer.
    /// </summary>
    private static bool OwnGroupsUnread(string printed) => printed.Contains(@"\" + Environment.UserName, StringComparison.OrdinalIgnoreCase) && printed.Contains("Unable to get group membership information");

    internal static string Output(string program, params string[] arguments) => Execute(program, arguments).Output;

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
