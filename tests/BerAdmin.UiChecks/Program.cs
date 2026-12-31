// Windows-only checks of the real window: every page renders, the ready commands run,
// and screenshots are written from the live visual tree.
// Usage: BerAdmin.UiChecks [screenshot-folder] | acceptance <target> <password-file> | separate <target> <password-file> | here <what> <password-file>
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BerAdmin.Core;
using BerAdmin.Desktop;
using BerAdmin.Desktop.Views;

internal static partial class Program
{
    private static int passed;
    private static readonly List<string> failures = [];
    private static long lastWord = Environment.TickCount64;

    [STAThread]
    private static int Main(string[] args)
    {
        // The repair commands of the real target take many minutes; nothing else does.
        Watch(TimeSpan.FromMinutes(args is ["acceptance" or "separate" or "here", _, _] ? 25 : 6));
        if (args is ["acceptance" or "separate" or "here", _, _])
        {
            try
            {
                if (args[0] == "acceptance") Acceptance.Run(Check, args[1], args[2]);
                else if (args[0] == "separate") Separate.Run(Check, args[1], args[2]);
                else OwnComputer.Run(Check, args[1], args[2]);
            }
            catch (Exception e) { failures.Add(e.ToString()); }
            return Report();
        }
        folder = Path.GetFullPath(args.Length > 0 ? args[0] : "screenshots");
        Directory.CreateDirectory(folder);
        // Awaits started from this thread must come back to it, as they do inside the running app.
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new App();
        app.InitializeComponent();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var unhandled = new List<string>();
        app.DispatcherUnhandledException += (_, e) => { unhandled.Add(e.Exception.ToString()); e.Handled = true; };

        var accounts = Directory.CreateTempSubdirectory("beradmin-accounts").FullName;
        App.Accounts = new(Path.Combine(accounts, "accounts.dat"), new WindowsProtector());
        var window = new MainWindow { Width = 1280, Height = 860, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
        window.Show();
        // Nothing on the pictures is highlighted by a pointer that happens to be there.
        SetCursorPos(5000, 5000);
        try
        {
            Strings();
            Catalog();
            Commands();
            Here();
            Pages(window);
        }
        catch (Exception e) { failures.Add(e.ToString()); }
        Check("no unhandled UI exception", unhandled.Count == 0);
        foreach (var error in unhandled) Console.WriteLine(error);
        window.Confirm = _ => true;
        window.Close();
        app.Shutdown();
        Directory.Delete(accounts, recursive: true);

        return Report();
    }

    /// <summary>A window that waits for an answer would hold up the checks until the machine is taken away, and nobody would know why.</summary>
    private static void Watch(TimeSpan patience) => new Thread(() =>
    {
        while (Environment.TickCount64 - Volatile.Read(ref lastWord) < patience.TotalMilliseconds) Thread.Sleep(5000);
        Console.WriteLine($"STUCK: no check for {patience.TotalMinutes} minutes. On the screen:");
        // A thread that does not come back does not say what its windows are called either.
        var screen = Task.Run(Acceptance.Screen);
        Console.WriteLine(screen.Wait(TimeSpan.FromSeconds(30)) ? screen.Result : "  its windows do not answer");
        foreach (var failure in failures.ToArray()) Console.WriteLine("FAIL " + failure);
        Console.Out.Flush();
        Process.GetCurrentProcess().Kill();
    }) { IsBackground = true }.Start();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    private static int Report()
    {
        Console.WriteLine($"{passed} UI checks passed, {failures.Count} failed.");
        foreach (var failure in failures) Console.WriteLine("FAIL " + failure);
        return failures.Count == 0 ? 0 : 1;
    }

    private static void Check(string name, bool ok)
    {
        Volatile.Write(ref lastWord, Environment.TickCount64);
        if (ok) { passed++; Console.WriteLine("PASS " + name); }
        else { failures.Add(name); Console.WriteLine("FAIL " + name); }
    }

    private static void Strings()
    {
        var keys = Toolbox.Commands.SelectMany(c => new[] { "Cmd_" + c.Id, "Cmd_" + c.Id + "_Desc" })
            .Concat(Toolbox.Scenarios.Select(s => "Scn_" + s.Id))
            .Concat(Toolbox.Tools.Select(t => "Tool_" + t.Id))
            .Concat(Toolbox.TargetTools.SelectMany(t => new[] { "Tool_" + t.Id, "Tool_" + t.Id + "_Desc" }))
            .Concat(Toolbox.TargetTools.SelectMany(t => t.Views).Select(v => v.Name))
            .Concat(TargetLists.All.Append(TargetLists.Events("System", EventKind.All, 0)).SelectMany(l => l.Columns).Select(c => c.Key))
            .Concat(RowActions.All.SelectMany(a => new[] { "Act_" + a.Key, a.Group is null ? "Act_" + a.Key : "Act_" + a.Group, a.Asks || a.Input != ActionInput.None ? "Act_" + a.Key + "_Ask" : "Act_" + a.Key }))
            .Concat(RowActions.All.Where(a => a.Refusal != 0).Select(a => "Act_" + a.Key + "_Refused"))
            .Concat(Enum.GetNames<EventKind>().Select(k => "Events_" + k))
            .Concat(new[] { 1, 24, 168, 720, 0 }.Select(h => "EventHours_" + h))
            .Concat(new[] { "System", "Application", "Security", "Setup" }.Select(l => "EventLog_" + l))
            .Concat(new[] { 5, 2, 1722, 2245, 1 }.Select(code => Native.Failure(new System.ComponentModel.Win32Exception(code)).Key))
            .Concat(new[] { 5, 86, 1219, 1311, 1326, 1327, 1330, 1331, 1909, 2 }.Select(code => RemoteComputer.Failure(code, "", "").Key))
            .Concat(new[] { 5, 86, 1058, 1311, 1326, 1330, 1331, 1385, 1909, 740, 1260 }.Select(code => AccountComputer.Failure(new(code)).Key))
            .Concat(new[] { "Declined", "Other", "Unreadable", "Gone", "Done" }.Select(n => "Here" + n)).Concat(["StepHereSignIn", "StepHereStart", "StepConsent", "SessionHere", "SessionHereLimited"])
            .Concat(new[] { 5, 2, 32, 112, 183, 53, 1 }.Select(code => RemoteComputer.FileFailure(code, "").Key))
            .Concat(new[] { "Applied", "Skipped", "Denied", "Filtered", "Empty", "Disabled", "LinkDisabled", "Unreadable" }.Select(n => "Gpo" + n))
            .Concat(["PoliciesNone", "PoliciesNoneUser", "PoliciesNoneObjects", "PoliciesNobody", "StateEnabled", "StateDisabled", "ScopeComputer", "AnswerYes", "AnswerNo",
                "RegistryServiceFailed", "RegistryBlocked", "RegistryNotConnected", "RegistryOpening", "RegistryReady",
                "LocalBlocked", "ShellEnded", "ShellRetry", "ClientRefused", "EndRefused", "EndCritical", "EndDone", "AsSystem"])
            .Concat(Enum.GetNames<ProbeState>())
            .Concat(Enum.GetNames<CommandCategory>().Select(n => "Cat_" + n))
            .Concat(new[] { "Other", "Unsigned", "Old", "NotInside", "Unreadable", "Found", "FailedDownload" }.Select(n => "PsExec" + n))
            .Concat(["FindingGood", "FindingDisk", "FindingMemory", "FindingReboot", "FindingUptime"])
            .Concat(new[] { "Running", "Done", "DoneWithCode", "Canceled", "Timeout", "Failed" }.Select(o => "Outcome" + o))
            .ToArray();
        foreach (var english in new[] { false, true })
        {
            App.SetLanguage(english);
            var missing = keys.Where(k => Application.Current.TryFindResource(k) is not string).ToArray();
            Check($"catalog strings {(english ? "EN" : "TR")} {string.Join(",", missing)}", missing.Length == 0);
        }
        App.SetLanguage(false);
    }

    private static void Catalog()
    {
        var system = Environment.SystemDirectory;
        foreach (var command in Toolbox.Commands)
            if (!command.IsPortTest && !File.Exists(CommandRunner.ProgramPath(command.Program)))
                Check("program exists " + command.Program, false);
        foreach (var tool in Toolbox.Tools)
        {
            var program = Path.Combine(tool.Program == "regedit.exe"
                ? Environment.GetFolderPath(Environment.SpecialFolder.Windows) : system, tool.Program);
            var argument = Path.HasExtension(tool.Argument) ? Path.Combine(system, tool.Argument!) : null;
            // gpedit.msc is absent on Home editions; the app reports that when it is opened.
            Check("tool present " + tool.Id, File.Exists(program) && (argument is null || File.Exists(argument)));
        }
        var health = HealthCollector.Collect();
        Console.WriteLine($"health: {health.Windows}; disks {health.Disks.Length}; reboot {health.RebootPending}");
        Check("health snapshot", health.ComputerName.Length > 0 && health.Disks.Length > 0 &&
            health.MemoryTotal > health.MemoryFree && health.MemoryFree > 0 && health.Uptime > TimeSpan.Zero);
    }

    private static string? PrivateAddress() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up)
        .SelectMany(n => n.GetIPProperties().UnicastAddresses)
        .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
        .Select(a => a.Address.ToString())
        .FirstOrDefault(a => LabAccess.Select(a) is not null);

    private static void Commands()
    {
        var address = PrivateAddress();
        Check("private address available for target commands", address is not null);
        foreach (var command in Toolbox.Commands.Where(c => !c.NeedsElevation))
        {
            // The runner is disposable, but its network and policy state should stay untouched.
            if (command.ChangesSystem) continue;
            if (command.NeedsTarget && address is null) continue;
            var plan = command.NeedsTarget
                ? Wait(command.PlanAsync(address, true, CancellationToken.None)).Plan!
                : command.Plan();
            var clock = Stopwatch.StartNew();
            try
            {
                var result = Wait(CommandRunner.RunAsync(plan, CancellationToken.None, TimeSpan.FromMinutes(5)));
                var head = string.Join(" | ", result.Output.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(3));
                Console.WriteLine($"  {command.Id}: exit {result.ExitCode}, {clock.ElapsedMilliseconds} ms: {head}");
                var broken = new[] { "ParserError", "is not recognized as", "CommandNotFoundException", "ParameterBindingException" }
                    .Any(result.Output.Contains);
                Check("command runs " + command.Id, !broken);
                // These list what exists; a missing service or a quiet log is not a failure.
                if (command.Id is "ClientServices" or "RecentErrors" or "StoppedServices" or "Volumes")
                    Check("clean exit " + command.Id, result.ExitCode == 0);
            }
            catch (Exception e)
            {
                Check($"command runs {command.Id}: {e.Message}", false);
            }
        }
        // An unreadable event log must not be reported as a quiet one; a quiet one must not be an error.
        foreach (var (errorId, exit) in new[] { ("NoMatchingEventsFound", 0), ("AccessDenied", 1) })
        {
            var fake = "function Get-WinEvent { [CmdletBinding()] param($FilterHashtable, $MaxEvents) " +
                $"Write-Error -Message 'fixture' -ErrorId {errorId} }}; ";
            var events = Toolbox.Command("RecentErrors").Plan();
            var result = Wait(CommandRunner.RunAsync(events with { Arguments = [.. events.Arguments[..^1], fake + events.Arguments[^1]] },
                CancellationToken.None));
            Check($"recent errors with {errorId}", result.ExitCode == exit &&
                result.Output.Contains("No critical or error events") == (exit == 0));
        }

        // The runner is already an administrator, so Windows starts the second BerAdmin without a prompt.
        var looks = 0;
        var clock2 = Stopwatch.StartNew();
        var check = Wait(ElevatedHost.RunAsync(Toolbox.Command("DismCheck"), TimeSpan.FromMinutes(5), new Now(_ => looks++), CancellationToken.None));
        Console.WriteLine($"  DismCheck as administrator: exit {check?.ExitCode}, {clock2.ElapsedMilliseconds} ms, {looks} looks: {check?.Output.Split('\n').LastOrDefault(l => l.Trim().Length > 0)}");
        Check("a command for administrators runs through the second BerAdmin", check is { ExitCode: 0 } && check.Output.Contains("Deployment Image"));
        Check("the second BerAdmin runs nothing but the commands for administrators", ElevatedHost.Run(["--elevated", "IpConfig", "x"]) == 87 && ElevatedHost.Run(["--elevated", "cmd.exe", "x"]) == 87);
        using var stop = new CancellationTokenSource();
        var given = ElevatedHost.RunAsync(Toolbox.Command("ChkdskScan"), TimeSpan.FromMinutes(5), new Now(_ => { }), stop.Token);
        Until(() => Process.GetProcessesByName("chkdsk").Length > 0 || given.IsCompleted, 40);
        var began = Process.GetProcessesByName("chkdsk").Length > 0;
        stop.Cancel();
        try { Wait(given); began = false; } catch (OperationCanceledException) { }
        Until(() => Process.GetProcessesByName("chkdsk").Length == 0, 20);
        Check("a command for administrators can be stopped", began && Process.GetProcessesByName("chkdsk").Length == 0);
    }

    private sealed class Now(Action<string> report) : IProgress<string> { public void Report(string value) => report(value); }

    /// <summary>What the windows for this computer read, with nothing but its own Windows PowerShell.</summary>
    private static void Here()
    {
        using var here = new LocalComputer();
        foreach (var list in TargetLists.All.Append(TargetLists.Events("System", EventKind.All, 0)))
        {
            var clock = Stopwatch.StartNew();
            Listing? read = null;
            try { read = Wait(here.ReadAsync(list, CancellationToken.None)); }
            catch (Exception e) when (ConnectedComputerExtensions.IsExpected(e)) { Console.WriteLine("  " + ConnectedComputerExtensions.Explain(e)); }
            Console.WriteLine($"  here {list.Id}: {read?.Rows.Length} rows, {clock.Elapsed.TotalSeconds:N1} s: {string.Join(" | ", read?.Rows.FirstOrDefault()?.Cells.Take(6) ?? [])}");
            Check("list of this computer " + list.Id, read is not null && read.Machine == Environment.MachineName && (read.Rows.Length > 0 || MayBeEmpty(list) || list.Id.StartsWith("Policy") || list.Id.EndsWith("Policies")));
        }
        global::Scripts.Work(Check, here, Environment.MachineName + "/" + Environment.UserName);
        global::Scripts.Leaving(Check, here);
    }

    /// <summary>The window in which something stands, whole.</summary>
    internal static void Shot(Pane pane, string folder, string name) => Shot(Window.GetWindow(pane)!, folder, name);

    internal static void Shot(Window window, string folder, string name)
    {
        Pump(600);
        var root = (FrameworkElement)window.Content;
        // Twice the size on screen, so text stays sharp on GitHub.
        var bitmap = new RenderTargetBitmap((int)root.ActualWidth * 2, (int)root.ActualHeight * 2, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        encoder.Save(file);
        Console.WriteLine($"  screenshot {name} {bitmap.PixelWidth}x{bitmap.PixelHeight}");
    }

    /// <summary>The first-use window with files that are not PsExec. Acceptance brings the real one.</summary>
    private static void PsExecDialog(MainWindow owner, string folder)
    {
        var home = PsExec.Folder;
        var known = Directory.Exists(home);
        var dialog = new PsExecWindow { Owner = owner };
        dialog.Show();
        Shot(dialog, folder, "psexec");
        Check("first-use window offers the file and the download", dialog.Add.IsVisible && dialog.Download.IsVisible && !dialog.Accept.IsVisible && !dialog.State.IsVisible &&
            dialog.FolderPath.Text == home && (string)dialog.PackageLink.Tag == PsExec.Package && (string)dialog.LicenseLink.Tag == PsExec.License);
        Check("nothing is written before consent", Directory.Exists(home) == known);

        var work = Directory.CreateTempSubdirectory("beradmin-tool").FullName;
        PsExec.Folder = Path.Combine(work, "own");
        try
        {
            void Refused(string name, Task work, string key, string file)
            {
                Until(() => work.IsCompleted, 20);
                Console.WriteLine($"  {name}: {dialog.State.Text}");
                Check(name, work.IsCompletedSuccessfully && dialog.IsVisible && dialog.Choices.IsVisible && dialog.Choices.IsEnabled && !dialog.Accept.IsVisible &&
                    dialog.State.Text.StartsWith(string.Format(App.Text(key), file, "|").Split('|')[0]));
            }
            var other = Path.Combine(work, "PsExec64.exe");
            File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), other);
            Refused("another program is not added", dialog.AddAsync(other), "PsExecOther", other);
            var zip = Path.Combine(work, "photos.zip");
            using (var archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create)) archive.CreateEntry("a.txt");
            Refused("a ZIP without PsExec is not added", dialog.AddAsync(zip), "PsExecNotInside", zip);
            File.WriteAllText(zip, "no archive");
            Refused("a broken ZIP is not added", dialog.AddAsync(zip), "PsExecUnreadable", zip);
            Refused("a missing file is not added", dialog.AddAsync(Path.Combine(work, "gone.exe")), "PsExecUnreadable", Path.Combine(work, "gone.exe"));
            Check("a refused file leaves nothing behind", !Directory.EnumerateFileSystemEntries(PsExec.Folder).Any());
            var placed = Path.Combine(PsExec.Folder, "PsExec64.exe");
            File.Copy(other, placed);
            Refused("a wrong file in the folder is named", dialog.LookAsync(), "PsExecOther", placed);

            var page = owner.TargetPage;
            owner.Navigate(AppPage.Accounts);
            owner.Navigate(AppPage.Target);
            Until(() => page.ToolMissing.IsVisible, 10);
            Check("the first page says that PsExec is missing", page.ToolMissing.IsVisible && page.AddTool.IsVisible);
        }
        finally { dialog.Close(); PsExec.Folder = home; Directory.Delete(work, recursive: true); }
    }

    private static string folder = "";

    private static void Pages(MainWindow window)
    {
        void Shot(string name) => Program.Shot(window, folder, name);
        Theme(window);
        Accounts(window, Shot);
        Connecting(window, Shot);
        Remote(window, Shot);
        Scripts(window);
        Desktops(window);
        PsExecDialog(window, folder);
        Local(window);

        App.SetTheme(true);
        window.Open(new FakeComputer());
        Shot("genel-bakis-koyu");
        window.Navigate(AppPage.Commands);
        var output = Command(window, "IpConfig");
        Until(() => output.Output.CopyButton.Visibility == Visibility.Visible, 10);
        Program.Shot(output, folder, "hazir-komut-koyu");
        window.Navigate(AppPage.Tools);
        var monitor = Tool(window, "ResourceMonitor");
        Until(() => ((ResourcePanel)monitor.Current!).Readings.Count == 150, 20);
        Program.Shot(monitor, folder, "kaynak-izleyicisi-koyu");
        Program.Shot(Tool(window, "ComputerManagement"), folder, "bilgisayar-yonetimi-koyu");
        window.Leave();
        window.TargetPage.Host.Text = "pc-0427";
        window.TargetPage.Account.IsDropDownOpen = true;
        Shot("uzak-bilgisayar-koyu");
        window.TargetPage.Account.IsDropDownOpen = false;

        App.SetLanguage(true);
        window.Open(new FakeComputer());
        Pump(300);
        Check("english switches built text", Find<TextBlock>(window.Overview).Any(t => t.Text == "What needs attention") &&
            window.Session.Details.Text.Contains("Account:"));
        Shot("overview-en-dark");
        window.Navigate(AppPage.Tools);
        Check("english switches the tools", Find<TextBlock>(window.Tools).Any(t => t.Text == "Registry Editor"));
        Shot("tools-en-dark");
        var services = Tool(window, "Services");
        Check("english reaches what is open", services.Title == "Services · " + FakeComputer.Name && services.Bar.Heading.Text == "Services" && Find<TextBlock>(services.Bar.Back).Any(t => t.Text == "Back"));
        App.SetLanguage(false);
        Check("what is open follows the language", services.Title == "Hizmetler · " + FakeComputer.Name && services.Bar.Heading.Text == "Hizmetler" && ((ListPanel)services.Current!).Heading.Text == "Hizmetler");
        App.SetTheme(false);
        window.Leave();
    }

    /// <summary>The button for light and dark is a square with a sign, like the one that takes a tool out.</summary>
    private static void Theme(MainWindow window)
    {
        var button = window.ThemeButton;
        Pump(100);
        var (sign, dark) = (button.Content as string, App.Dark);
        Check("the theme button is a square with a sign and no word", button is { IsVisible: true, ActualWidth: 32, ActualHeight: 32 } && sign is { Length: 1 } && sign[0] >= '\uE700' && (string)button.ToolTip == App.Text("Theme") &&
            button.FontFamily.Source.Contains("Segoe") && window.LanguageButton.ActualHeight == 32);
        Press(button);
        Check("it changes the theme, and its sign with it", App.Dark != dark && button.Content is string { Length: 1 } other && other != sign);
        Press(button);
        Check("and back", App.Dark == dark && button.Content as string == sign);
    }

    private static Button Run(CommandsView commands, string id) => Named(commands.List, "Run_" + id);
    internal static Button Named(DependencyObject root, string id) =>
        Find<Button>(root).First(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == id);

    /// <summary>The page for the administrator accounts, with Windows' real data protection underneath.</summary>
    private static void Accounts(MainWindow window, Action<string> shot)
    {
        Check("the first page asks for the computer", window.NavTarget.IsChecked == true && window.TargetPage.IsVisible && !window.Workspace.IsVisible && !window.Session.IsVisible);
        var target = window.TargetPage;
        Check("without an account the Windows session is used", target.Account.Items.Count == 1 && target.Account.SelectedItem is AccountChoice { Account: null });
        Press(target.AddAccount);
        Pump(300);
        var page = window.AccountsPage;
        Check("adding an account opens its page", page.IsVisible && page.Editor.IsVisible && !target.IsVisible);
        Press(page.Save);
        Check("an empty account is refused", page.Problem.IsVisible && page.Problem.Text == App.Text("AccountNeedsName") && App.Accounts.Accounts.Count == 0);
        (page.AccountName.Text, page.Domain.Text, page.User.Text, page.Password.Password) = ("Atölye yönetici", "ATOLYE", "destek.admin", "Örnek-Şifre 1");
        Press(page.Save);
        Pump(300);
        Check("the new account is chosen for the connection", target.IsVisible && target.Account.SelectedItem is AccountChoice { Name: "Atölye yönetici", Detail: @"ATOLYE\destek.admin", Account: not null } &&
            target.Account.Items.Count == 2);
        Check("Windows data protection keeps and returns the password", App.Accounts.Password(App.Accounts.Accounts[0]) == "Örnek-Şifre 1");
        Check("the password box does not keep it", page.Password.Password == "");

        window.Navigate(AppPage.Accounts);
        page.StartNew();
        (page.AccountName.Text, page.Domain.Text, page.User.Text, page.Password.Password) = ("Şube yerel yönetici", "", "Administrator", "x");
        Press(page.Save);
        page.StartNew();
        (page.AccountName.Text, page.User.Text, page.Password.Password) = ("şube YEREL yönetici", "y", "y");
        Press(page.Save);
        Check("a name can be used once", page.Problem.Text == App.Text("AccountNameTaken") && App.Accounts.Accounts.Count == 2);
        (page.AccountName.Text, page.Domain.Text, page.User.Text, page.Password.Password) = ("Merkez yönetici", "MERKEZ", "adm.destek", "Örnek-Şifre 2");
        page.Problem.Visibility = Visibility.Collapsed;
        shot("yetkili-hesaplar");
        Press(page.Save);
        Check("three accounts are listed", page.Cards.Children.Count == 3 && !page.Editor.IsVisible);
        Press(Find<Button>(page.Cards).First());
        Pump(300);
        Check("editing shows everything but the password", page.AccountName.Text == "Atölye yönetici" && page.Domain.Text == "ATOLYE" && page.Password.Password == "" && page.KeepPassword.IsVisible);
        page.User.Text = "destek.adm";
        Press(page.Save);
        Check("editing keeps the password", App.Accounts.Find("Atölye yönetici") is { User: "destek.adm" } edited && App.Accounts.Password(edited) == "Örnek-Şifre 1");
        window.Navigate(AppPage.Target);
    }

    private static void Connecting(MainWindow window, Action<string> shot)
    {
        var target = window.TargetPage;
        Check("nothing to connect to yet", !target.Connect.IsEnabled && !target.Tests.IsEnabled);
        foreach (var wrong in new[] { "8.8.8.8", "pc & calc" })
        {
            target.Host.Text = wrong;
            Press(target.Connect);
            Check($"[{wrong}] is refused", target.Result.IsVisible && target.Result.Text == App.Text("Invalid") && !target.Tests.IsEnabled && !window.Workspace.IsVisible);
        }

        // The tests run from here and need neither an account nor a connection.
        var address = PrivateAddress() ?? "10.0.0.1";
        target.Host.Text = address;
        Check("typing takes the last message away", !target.Result.IsVisible && target.Connect.IsEnabled && target.Tests.IsEnabled);
        var before = App.Log.Entries.Count;
        Press(target.Tests.Children.OfType<Button>().First());
        Until(() => App.Log.Entries.Count > before, 30);
        var test = target.Test;
        Pump(100);
        Check("a connection test prints below its button", test is { IsVisible: true, Own: null } && target.IsVisible && test.Output.Body.Text.Contains("> ping -n 4 " + address) && test.Output.Heading is { IsVisible: true } heading && heading.Text == App.Text("Cmd_Ping"));
        Press(target.Tests.Children.OfType<Button>().Last());
        Until(() => App.Log.Entries.Count > before + 1, 30);
        Pump(100);
        Check("the next test takes its place", target.Test is { IsVisible: true } last && last != test && test!.IsClosed && last.Output.Body.Text.Contains("TCP"));
        shot("baglanti-testi");
        test = target.Test!;
        Press(test.Output.TakeOut);
        Pump(100);
        Check("a test can be taken out of the page", test.Own is { IsVisible: true } own && own.Title.StartsWith(App.Text("Cmd_Ports")) && test.Bar.Heading is { IsVisible: false } && !target.TestPlace.IsVisible);
        test.Own!.Close();
        // While the way to one computer is still being followed, the way to another one is a test of its own.
        var trace = target.Tests.Children.OfType<Button>().ElementAt(1);
        target.Host.Text = "10.255.255.1";
        Press(trace);
        Until(() => target.Test is not null, 10);
        Pump(300);
        test = target.Test!;
        var followed = test.IsLive;
        Press(trace);
        Pump(300);
        Check("a second press leaves a running test alone", target.Test == test && test.Output.Body.Text.Contains("10.255.255.1") && (!followed || test.IsLive));
        target.Host.Text = address;
        Press(trace);
        Until(() => test.Output.Body.Text.Contains(address) && !test.IsLive, 60);
        Check("the same test of another computer is run", target.Test == test && test.Output.Body.Text.StartsWith("> tracert") && test.Output.Body.Text.Contains(address) && !test.Output.Body.Text.Contains("10.255.255.1") && test.Output.State.Text == App.Text("OutcomeDone"));
        test.Close();
        Pump(300);
        target.Host.Text = "dns.google";
        before = App.Log.Entries.Count;
        Press(target.Tests.Children.OfType<Button>().First());
        Until(() => target.Result.IsVisible, 10);
        var refusals = new[] { "Ambiguous", "OutsideLab", "DnsFailed", "DnsTimedOut" }.Select(App.Text);
        Check("public name is refused: " + target.Result.Text, App.Log.Entries.Count == before && refusals.Contains(target.Result.Text));
        Check("a refused test prints nothing", target.Test is null && !target.TestPlace.IsVisible);

        var asked = new List<(string, string?)>();
        var answer = new TaskCompletionSource<IConnectedComputer>();
        target.Connector = (input, account, step, cancellation) =>
        {
            asked.Add((input, account?.Name));
            step("StepSignIn");
            return answer.Task.WaitAsync(cancellation);
        };
        target.Host.Text = " pc-0427 ";
        target.Select("Atölye yönetici");
        shot("uzak-bilgisayar");
        Press(target.Connect);
        Pump(200);
        Check("the chosen account is used and the step is shown", asked.SequenceEqual([("pc-0427", "Atölye yönetici")]) && target.Result.Text == App.Text("StepSignIn"));
        Check("while connecting nothing else can be changed", !target.Form.IsEnabled && !target.Connect.IsEnabled && target.Cancel.IsVisible);
        Press(target.Cancel);
        Pump(300);
        Check("connecting can be given up", target.Result.Text == App.Text("ConnectCanceled") && target.Connect.IsEnabled && !target.Cancel.IsVisible && !window.Workspace.IsVisible);
        answer = new();
        Press(target.Connect);
        answer.SetException(RemoteComputer.Failure(1326, "", ""));
        Pump(300);
        Check("a wrong password is named", target.Result.Text.Contains("1326") && !window.Workspace.IsVisible);
        answer = new();
        Press(target.Connect);
        var computer = new FakeComputer();
        answer.SetResult(computer);
        Pump(500);
        Check("connecting opens the computer's pages", window.Workspace.IsVisible && window.NavOverview.IsChecked == true && window.Session.IsVisible && window.WorkspaceName.Text == FakeComputer.Name);
        Check("the account is offered again the next time", App.Accounts.Last == "Atölye yönetici");
        OwnButton(window);
    }

    /// <summary>The button for the computer in front of the user goes the way of the chosen account too.</summary>
    private static void OwnButton(MainWindow window)
    {
        var target = window.TargetPage;
        var asked = new List<string>();
        var answer = new TaskCompletionSource<IConnectedComputer>();
        target.LocalConnector = (account, step, cancellation) =>
        {
            asked.Add(account.Name);
            step("StepConsent");
            return answer.Task.WaitAsync(cancellation);
        };
        window.Leave();
        target.Host.Text = "";
        target.Select("Atölye yönetici");
        Press(target.Local);
        Pump(200);
        Check("this computer is opened with the chosen account", asked is ["Atölye yönetici"] && target.Result.Text == App.Text("StepConsent") && !window.Workspace.IsVisible && target.Cancel.IsVisible);
        answer.SetException(new RemoteFailure("HereDeclined"));
        Pump(300);
        Check("a prompt that was answered with no is explained", target.Result.Text == App.Text("HereDeclined") && target.Local.IsEnabled && !window.Workspace.IsVisible);
        foreach (var name in new[] { Environment.MachineName, "localhost" })
        {
            answer = new();
            target.Host.Text = name;
            Press(target.Connect);
            Pump(200);
            Check("so is its own name: " + (name == "localhost" ? name : "computer name"), asked.Count == (name == "localhost" ? 3 : 2) && target.Cancel.IsVisible);
            if (name != "localhost") { Press(target.Cancel); Pump(200); }
        }
        var computer = new FakeComputer { IsHere = true, Endpoint = new(FakeComputer.Name, System.Net.IPAddress.Loopback) };
        answer.SetResult(computer);
        Pump(500);
        var session = window.Session;
        Check("the account has PowerShell, CMD and files here, and no desktop of its own", window.Workspace.IsVisible && window.Desk!.Target == computer && session.PowerShell.IsVisible && session.CommandPrompt.IsVisible && session.Files.IsVisible && !session.Rdp.IsVisible &&
            session.Details.Text == string.Format(App.Text("SessionHere"), "Atölye yönetici") && (string)session.Close.Content == App.Text("SessionLeave"));
        var shell = Terminal(window, session.CommandPrompt);
        Until(() => shell.IsOpen, 5);
        Check("its command line is the account's", computer.Terminals.Count == 1 && shell.IsLive);
        shell.Close();
        window.Navigate(AppPage.Tools);
        Pump(200);
        Check("every tool but assistance is offered here", Find<Button>(window.Tools.Tiles).Count() == Toolbox.TargetTools.Count - 1);
        var services = Tool(window, "Services");
        Wait(Went(services.Ready));
        Wait(Went(services.OpenNativeAsync()));
        Check("Windows' own window opens as the account as well", computer.Tools is ["Services"] && computer.Opened.Count == 0 && services.Bar.Note.Text.EndsWith(App.Text("ClientStarted")) && App.Log.Entries[^1].Title.Contains("Atölye yönetici"));
        services.Close();
        var command = Command(window, "IpConfig");
        Wait(Went(command.Running));
        Check("ready commands run as the account", computer.Bodies.Contains(Toolbox.Command("IpConfig").TargetBody));
        window.Leave();
        target.Host.Text = "";
    }

    private static void Remote(MainWindow window, Action<string> shot)
    {
        var computer = new FakeComputer();
        window.Open(computer);
        Pump(300);
        var session = window.Session;
        Check("the bar names computer, address and account", session.Computer.Text == FakeComputer.Name && session.Details.Text.Contains("10.20.4.27") &&
            session.Details.Text.Contains("Atölye yönetici") && session.PowerShell.IsVisible && session.Rdp.IsVisible);
        var stats = Find<TextBlock>(window.Overview.Stats).Select(t => t.Text).ToArray();
        Check("the overview is the remote computer's", window.Overview.Stats.Children.Count == 6 && stats.Contains(FakeComputer.Name) && stats.Contains(@"ATOLYE\ayse.yilmaz") &&
            !stats.Contains(Environment.MachineName) && window.Overview.Disks.Children.Count == 4 && window.Overview.Findings.Children.Count == 3);
        shot("genel-bakis");
        Press(window.Overview.Refresh);
        Pump(300);
        Check("refreshing reads again", window.Overview.Findings.Children.Count == 2);
        Terminals(window, computer);

        window.Navigate(AppPage.Tools);
        Pump(300);
        var tools = window.Tools;
        Check("every tool is offered for the computer", Find<Button>(tools.Tiles).Count() == Toolbox.TargetTools.Count && Find<Button>(tools.Tiles).All(b => b.IsEnabled));
        shot("windows-araclari");
        ToolPanes(window, computer);
        Ways(window, computer);
        Assistance(window, computer);
        Files(window, computer);
        Resources(window, computer);
        Actions(window, computer);
        Events(window, computer);
        RegistryWindow(window, computer);

        window.Navigate(AppPage.Commands);
        Pump(300);
        var commands = window.Commands;
        Check("every ready command is offered for the computer", commands.List.Children.Count == Toolbox.Commands.Count(c => !c.NeedsTarget) &&
            commands.Help.Text.Contains(FakeComputer.Name) && commands.Help.Text.Contains("Atölye yönetici"));
        Check("no administrator prompt of this computer is announced", !Find<TextBlock>(commands.List).Any(t => t.Text == App.Text("BadgeAdmin")));
        shot("hazir-komutlar");
        Check("before the first command its place says what comes there", commands.Idle.IsVisible && !commands.Runs.IsVisible);
        foreach (var id in Toolbox.Commands.Where(c => !c.NeedsTarget && !c.ChangesSystem).Select(c => c.Id))
        {
            var opened = Command(window, id);
            Wait(Went(opened.Running));
            Check("command goes to the computer, and its answer stands beside the list: " + id, computer.Bodies[^1] == Toolbox.Command(id).TargetBody && opened is { IsVisible: true, Own: null, Where: PanePlace.Beside } && commands.Front == opened && commands.List.IsVisible &&
                window.Front is null && opened.Output.Heading is { IsVisible: true } heading && heading.Text == App.Text("Cmd_" + id) && opened.Output.TakeOut.IsVisible && !commands.Idle.IsVisible && App.Log.Entries[^1].Title.Contains(FakeComputer.Name));
            if (id != "IpConfig") opened.Close();
        }
        computer.SystemBodies.Clear();
        computer.Guarded = true;
        foreach (var id in new[] { "Klist", "WhoAmI" }) Wait(Went(Command(window, id).Running));
        Check("only what is SYSTEM's own is asked as SYSTEM", computer.SystemBodies.SequenceEqual([Toolbox.Command("Klist").TargetBody]) && Command(window, "WhoAmI") is { } who && Wait(Went(who.Running)) && who.Output.State.Text == App.Text("OutcomeDone"));
        computer.Guarded = false;
        var output = Command(window, "IpConfig");
        Wait(Went(output.Running));
        Pump(50);
        Check("the computer's answer is shown", output.Output.Body.Text.Contains("10.20.4.27(Preferred)") && output.Output.State.Text == App.Text("OutcomeDone"));
        Check("the same command again uses its place", window.Desk!.Commands.Count() == 3 && commands.Beside.Length == 3 && output == Command(window, "IpConfig"));
        Wait(Went(output.Running));
        Pump(50);
        Shot(output, folder, "hazir-komut");
        var klist = window.Desk!.Commands.Single(c => c.Command.Id == "Klist");
        Check("what the last commands printed can be chosen", commands.Runs.IsVisible && commands.Runs.Items.Count == 3 && commands.Runs.SelectedIndex == 0 && Says(commands.Runs, App.Text("Cmd_IpConfig")) && !klist.IsVisible);
        commands.Runs.SelectedIndex = Array.IndexOf(commands.Beside, klist);
        Pump(50);
        Check("and is shown then", klist.IsVisible && !output.IsVisible && commands.Front == klist && Says(commands.Runs, App.Text("Cmd_Klist")));
        var printed = klist.Output.Body.Text;
        Press(klist.Output.TakeOut);
        Pump(100);
        Check("an output can be taken out of the page", klist is { IsVisible: true, Where: PanePlace.Window, Own: { IsVisible: true, Owner: null, ShowInTaskbar: true } own } && own.Title == App.Text("Cmd_Klist") + " · " + FakeComputer.Name && klist.Bar.Computer.IsVisible &&
            !klist.Output.TakeOut.IsVisible && klist.Output.Body.Text == printed && commands.Beside.Length == 2 && commands.Front is { IsVisible: true });
        Shot(klist, folder, "hazir-komut-ayri-pencere");
        Press(klist.Bar.Move);
        Pump(100);
        Check("and put back", klist is { IsVisible: true, Own: null, Where: PanePlace.Beside } && commands.Front == klist && commands.Beside.Length == 3);

        var (ask, question, allowed, questions) = (OutputPanel.Ask, "", false, 0);
        OutputPanel.Ask = (_, _, message) => { question = message; questions++; return allowed; };
        var sent = computer.Bodies.Count;
        Press(Run(commands, "GpUpdate"));
        Pump(200);
        Check("what changes something asks first", question.Contains(FakeComputer.Name) && question.Contains("gpupdate") && computer.Bodies.Count == sent && window.Desk!.Commands.All(c => c.Command.Id != "GpUpdate"));
        Press(Run(commands, "ChkdskRepair"));
        Pump(200);
        Check("a question about a script says what it does instead of showing it", question.Contains(App.Text("Cmd_ChkdskRepair")) && question.Contains(App.Text("Cmd_ChkdskRepair_Desc")) && !question.Contains("Invoke-CimMethod") && question.Length < 400 && computer.Bodies.Count == sent);
        allowed = true;
        computer.Hold = new();
        window.Navigate(AppPage.Tools);
        Press(Named(tools.Tiles, "Open_DiskCleanup"));
        Pump(400);
        var cleanup = window.Front as CommandPane;
        Check("disk cleanup runs in place of the tools", question.Contains(FakeComputer.Name) && computer.Bodies[^1] == Toolbox.Command("DismCleanup").TargetBody && window.Desk!.Commands.Count() == 4 && cleanup is { IsVisible: true, IsLive: true, Where: PanePlace.Page, Command.Id: "DismCleanup" } &&
            cleanup.Bar.Back.IsVisible && cleanup.Bar.Heading.Text == App.Text("Cmd_DismCleanup") && !cleanup.Output.Heading.IsVisible);
        (sent, var questioned, var stopped) = (computer.Bodies.Count, questions, computer.Canceled);
        Press(cleanup!.Bar.Back);
        Pump(100);
        Check("going back does not stop a command", window.Tools.IsVisible && cleanup is { IsClosed: false, IsLive: true, IsVisible: false } && computer.Canceled == stopped);
        Press(Named(tools.Tiles, "Open_DiskCleanup"));
        Pump(100);
        Check("its tile brings it back and does not start it again", window.Front == cleanup && cleanup.IsLive && computer.Bodies.Count == sent && questions == questioned);
        computer.Hold.SetResult();
        computer.Hold = null;
        Wait(Went(cleanup.Running));
        Press(cleanup.Bar.Back);
        Check("once it has ended, going back closes it", cleanup.IsClosed && window.Tools.IsVisible);
        OutputPanel.Ask = ask;
        window.Navigate(AppPage.Commands);

        computer.Hold = new();
        var canceled = computer.Canceled;
        var netstat = Command(window, "Netstat");
        Pump(400);
        Check("output appears while the command runs", netstat.Output.Body.Text.Contains("half of the answer") && netstat.Output.StopButton.IsVisible && Says(commands.Runs, App.Text("Cmd_Netstat") + " · " + App.Text("OutcomeRunning")));
        Press(netstat.Output.StopButton);
        Pump(300);
        Check("a running command can be stopped", computer.Canceled == canceled + 1 && netstat.Output.State.Text == App.Text("OutcomeCanceled") && !netstat.IsLive);
        Command(window, "Netstat");
        var second = Command(window, "Arp");
        Pump(200);
        Check("two commands run side by side", netstat.IsLive && second.IsLive && second.Output.StopButton.IsVisible);
        second.Close();
        Pump(300);
        Check("closing its place gives a command up", computer.Canceled == canceled + 2 && netstat.IsLive && netstat.IsVisible);

        window.Navigate(AppPage.History);
        Check("history holds the runs with their computer", window.History.Report.Text.Contains("> ipconfig /all") && window.History.Report.Text.Contains(FakeComputer.Name + " (Atölye yönetici)"));
        Check("no page of the computer is hidden behind the bar", !session.IsVisible);
        shot("oturum-kaydi");

        window.Navigate(AppPage.Overview);
        Tool(window, "Services");
        // One session in the main window, one in a window of its own.
        computer.Hold.SetResult();
        computer.Hold = null;
        Wait(Went(netstat.Running));
        var kept = Terminal(window, session.PowerShell);
        Until(() => kept.IsOpen, 5);
        Press(kept.Bar.Move);
        Pump(100);
        var lost = Terminal(window, session.CommandPrompt);
        Until(() => lost.IsOpen, 5);
        question = "";
        window.Confirm = message => { question = message; return false; };
        window.Navigate(AppPage.Target);
        var connector = window.TargetPage.Connector;
        var tried = 0;
        window.TargetPage.Connector = (_, _, _, _) => { tried++; return Task.FromException<IConnectedComputer>(RemoteComputer.Failure(1326, "", "")); };
        window.TargetPage.Host.Text = "pc-0428";
        Press(window.TargetPage.Connect);
        Pump(100);
        Check("another connection asks before it ends an open command line", tried == 0 && question.Contains(lost.Title) && !question.Contains(kept.Title) && lost.IsLive);
        window.TargetPage.Connector = connector;
        window.Confirm = message => { question = message; return true; };
        window.Navigate(AppPage.Overview);
        computer.Hold = new();
        canceled = computer.Canceled;
        Command(window, "Netstat");
        var policies = Tool(window, "GroupPolicy");
        policies.Bar.Move.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump(100);
        question = "";
        Press(session.Close);
        Pump(300);
        Check("disconnecting stops the work and closes the pages and windows", computer.Disposed && computer.Canceled == canceled + 2 && !window.Workspace.IsVisible && !session.IsVisible && window.NavTarget.IsChecked == true && window.Front is null &&
            question.Contains(lost.Title) && lost.IsClosed && policies.IsClosed && Desk.Everything.SequenceEqual([kept]));
        Check("a command line in a window of its own stays, with no way back", kept is { IsVisible: true, IsLive: true, Own.IsVisible: true } && !kept.Bar.Move.IsVisible && Application.Current.Windows.OfType<PaneWindow>().Count() == 1);
        kept.Own!.Close();
        Check("until its window is closed", kept.IsClosed && Desk.Everything.Count == 0 && computer.Terminals.All(t => t.Closed || t.Ended.IsCompleted));
        window.Confirm = _ => true;
    }

    private static void Applications(ListPanel panel, Action<string> shot)
    {
        string[] Names() => panel.Grid.Items.Cast<ListRow>().Select(r => (string)r[0]!).ToArray();
        Check("application list is sorted and leaves hidden entries out", Names() is { Length: 7 } names && names[0].StartsWith("7-Zip"));
        shot("uygulama-listesi");
        panel.Hidden.IsChecked = true;
        Check("hidden entries can be shown", Names().Length == 8);
        panel.Search.Text = "microsoft code";
        Check("search narrows the list", Names() is ["Visual Studio Code (User)"]);
        Press(panel.Copy);
        var copied = Clipboard.GetText().Split(Environment.NewLine);
        Check("copied list has a header and the shown rows", copied.Length == 2 && copied.All(line => line.Split('\t').Length == 7) && copied[1].Contains("\t420\t"));
        App.SetLanguage(true);
        Check("the list follows the language", (string)panel.Grid.Columns[2].Header == "Publisher" && panel.Grid.Items.Count == 1);
        App.SetLanguage(false);
    }

    /// <summary>Every heading can be clicked, whatever stands below it; the list opens in its own order.</summary>
    private static void Sorted(ListPanel panel)
    {
        var sorting = panel.Grid.Items.SortDescriptions;
        var own = sorting.Count == 0;
        var rows = panel.Grid.Items.Cast<ListRow>().ToArray();
        foreach (var column in panel.Grid.Columns)
        {
            sorting.Clear();
            sorting.Add(new(column.SortMemberPath, System.ComponentModel.ListSortDirection.Descending));
            Pump(20);
            own &= panel.Grid.Items.Cast<ListRow>().ToHashSet().SetEquals(rows);
        }
        panel.Search.Text = " ";
        own &= sorting.Count == 1 && panel.Grid.Columns[^1].SortDirection == System.ComponentModel.ListSortDirection.Descending;
        panel.Search.Text = "";
        sorting.Clear();
        panel.Grid.Columns[^1].SortDirection = null;
        Check("each column can be sorted", own && panel.Grid.Items.Cast<ListRow>().SequenceEqual(rows));
    }

    private static void Processes(FakeComputer computer, ListPanel panel, Action<string> shot)
    {
        Check("nothing can be ended before a row is chosen", panel.End.IsVisible && !panel.End.IsEnabled);
        panel.Grid.Items.SortDescriptions.Add(new(panel.Grid.Columns[1].SortMemberPath, System.ComponentModel.ListSortDirection.Ascending));
        Pump(200);
        Check("numbers are sorted as numbers", panel.Grid.Items.Cast<ListRow>().Select(r => (decimal)r[1]!).ToArray() is [868m, 3312m, 5880m, 7044m, 9120m, 9204m]);
        Check("a process number has no separators", Find<TextBlock>(panel.Grid).Any(t => t.Text == "3312"));
        panel.Grid.SelectedIndex = 1;
        Check("a chosen process can be ended", panel.End.IsEnabled && panel.EndItem.IsEnabled);
        Check("the list needs nobody but the account", computer.SystemBodies.Count == 0 && !computer.NeedsSystem);
        shot("islemler");

        void Choose(int id) => panel.Grid.SelectedItem = panel.Grid.Items.Cast<ListRow>().First(r => (decimal)r[1]! == id);
        var asked = new List<string>();
        var ask = panel.AskEnd;
        int[] answer = [];
        panel.AskEnd = (name, id, same, on) => { asked.Add($"{name} {id} [{string.Join(' ', same)}] {on}"); return answer; };
        var before = computer.Bodies.Count;
        Choose(868);
        Wait(Went(panel.EndAsync()));
        Check("what Windows cannot do without is not ended", asked.Count == 0 && panel.State.Text == string.Format(App.Text("EndCritical"), "lsass"));
        Choose(9120);
        Wait(Went(panel.EndAsync()));
        Check("a program is ended as a whole, after a question", asked is ["chrome 9120 [9120 9204] PC-0427"] && computer.Bodies.Count == before);
        Choose(3312);
        Wait(Went(panel.EndAsync()));
        Check("services are ended one by one", asked[^1] == "MsMpEng 3312 [3312] PC-0427");
        answer = [9120, 9204];
        Choose(9120);
        Wait(Went(panel.EndAsync()));
        Check("ending is confirmed and the list read again", computer.Bodies[before..] is [var end, var again] && end == TargetLists.EndProcess(answer, "chrome") && again == TargetLists.Processes.Body &&
            panel.State.Text.StartsWith(string.Format(App.Text("EndDone"), "chrome", 2)) && panel.Reload.IsEnabled && computer.SystemBodies.Count == 0);

        answer = [5880];
        computer.Protected = true;
        Choose(5880);
        Wait(Went(panel.EndAsync()));
        Check("a refusal is explained and can be tried again", panel.State.Text == string.Format(App.Text("EndRefused"), "Access is denied") && panel.End.IsEnabled && panel.Reload.IsEnabled &&
            panel.Grid.SelectedItem is ListRow && !computer.NeedsSystem);
        (computer.Protected, computer.Guarded) = (false, true);
        Wait(Went(panel.EndAsync()));
        Check("what the account may not end is ended as SYSTEM, and that is said", computer.NeedsSystem && computer.SystemBodies is [.., var ended, var whole] && ended == TargetLists.EndProcess(answer, "explorer") && whole == TargetLists.Processes.Body &&
            panel.State.Text.StartsWith(string.Format(App.Text("EndDone"), "explorer", 1)) && panel.State.Text.EndsWith(App.Text("AsSystem")));
        computer.NeedsSystem = false;
        computer.SystemBodies.Clear();
        Press(panel.Reload);
        Until(() => panel.Reload.IsEnabled, 5);
        Check("a list without the accounts is read again as SYSTEM", computer.NeedsSystem && computer.SystemBodies.Count == 1 && panel.Grid.Items.Cast<ListRow>().All(r => r[4] is string { Length: > 0 }));
        shot("islemler-system");
        (computer.Guarded, computer.NeedsSystem) = (false, false);

        // The real question, answered by its buttons.
        panel.AskEnd = ask;
        foreach (var (button, expected) in new[] { ("All", new[] { 9120, 9204 }), ("One", [9120]), ("Cancel", []) })
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            var pressed = false;
            timer.Tick += (_, _) =>
            {
                if (Application.Current.Windows.OfType<EndWindow>().FirstOrDefault() is not { } question) return;
                // Nobody else would answer.
                if (pressed) { Check("the question goes after " + button, false); question.Close(); return; }
                pressed = true;
                if (button == "All") Shot(question, folder, "sonlandir");
                Check("the question names program and computer", question.Question.Text.Contains("chrome") && question.Question.Text.Contains(FakeComputer.Name) && question.One.IsVisible);
                // As a click does it: only that closes a window with its Cancel button.
                ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer((Button)question.FindName(button))).Invoke();
            };
            timer.Start();
            var chosen = ask("chrome", 9120, [9120, 9204], FakeComputer.Name);
            timer.Stop();
            Check("the question is answered with " + button, chosen.SequenceEqual(expected));
        }
    }

    /// <summary>A real double click, as the pointer makes it.</summary>
    private static void DoubleClick(FrameworkElement on)
    {
        var window = Window.GetWindow(on)!;
        window.Topmost = true;
        window.Activate();
        Pump(100);
        var at = on.PointToScreen(new Point(Math.Min(40, on.ActualWidth / 2), on.ActualHeight / 2));
        // Pressed in a console window beside this one, it would mark text there and hold up everything that prints.
        var mine = WindowFromPoint(new Spot { X = (int)at.X, Y = (int)at.Y }) == new System.Windows.Interop.WindowInteropHelper(window).Handle && SetCursorPos((int)at.X, (int)at.Y);
        Console.WriteLine("  double click with the " + (mine ? "pointer" : "event only, because another window is in front"));
        Pump(100);
        if (mine) for (var i = 0; i < 2; i++) { mouse_event(2 /* left down */, 0, 0, 0, 0); mouse_event(4 /* left up */, 0, 0, 0, 0); }
        else
        {
            // The first of two real clicks chooses the row.
            Ui.Above<DataGridRow>(on)!.IsSelected = true;
            Ui.Above<DataGrid>(on)!.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Control.MouseDoubleClickEvent, Source = on });
        }
        Pump(400);
        window.Topmost = false;
        SetCursorPos(5000, 5000);
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Spot { public int X, Y; }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint WindowFromPoint(Spot at);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern void mouse_event(uint what, uint x, uint y, uint data, nint extra);

    private static DataGridRow RowOf(DataGrid grid, object item)
    {
        grid.ScrollIntoView(item);
        grid.UpdateLayout();
        return (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(item);
    }

    private static DetailsWindow[] Opened() => Application.Current.Windows.OfType<DetailsWindow>().ToArray();

    /// <summary>What a double click on a row brings: everything about it, to select and copy from.</summary>
    private static void Devices(ListPanel panel, Action<string> shot)
    {
        shot("aygitlar");
        var row = panel.Grid.Items.Cast<ListRow>().First(r => ((string)r[0]!).Contains("I219"));
        Check("nothing to open before a row is chosen", !panel.Open.IsEnabled && panel.ShowDetails() is null && Opened().Length == 0);
        DoubleClick(RowOf(panel.Grid, row));
        Check("a double click opens the details", Opened().Length == 1);
        var details = Opened().FirstOrDefault() ?? panel.ShowDetails()!;
        Pump(300);
        var columns = TargetLists.Devices.Columns;
        Check("the details show every value, in a table", details.Heading.Text == (string)row[0]! && details.Values.Count == columns.Length && details.Table.RowDefinitions.Count == columns.Length &&
            Find<TextBlock>(details.Table).Any(t => t.Text == App.Text("HardwareIds")) && details.Values.Select(v => v.Text).SequenceEqual(row.Cells.Select(c => Convert.ToString(c, System.Globalization.CultureInfo.InvariantCulture))));
        var id = details.Values[Array.FindIndex(columns, c => c.Key == "DeviceId")];
        id.Focus();
        id.Select(0, 21);
        ApplicationCommands.Copy.Execute(null, id);
        Check("a part of a value can be selected and copied", id.IsReadOnly && Clipboard.GetText() == @"PCI\VEN_8086&DEV_550A");
        Press(Find<Button>(details.Table).First());
        Check("one value can be copied with its button", Clipboard.GetText() == (string)row[0]! && details.Note.Text.Contains(App.Text("Copied")));
        Press(details.CopyAll);
        Check("everything can be copied as a table", Clipboard.GetText().Split(Environment.NewLine) is { } lines && lines.Length == columns.Length && lines.All(l => l.Split('\t').Length == 2));
        details.Note.Text = "";
        id.Select(0, 21);
        Shot(details, folder, "ayrintilar");
        Press(details.Done);
        Pump(200);
        Check("the details close", Opened().Length == 0);
    }

    private static void Sheet(ListPanel panel)
    {
        panel.Grid.SelectedIndex = 3;
        var details = panel.ShowDetails()!;
        Check("names and values open as one", details.Heading.Text == FakeComputer.Name && details.Values.Count == panel.Grid.Items.Count);
        details.Close();
    }

    private static void Policies(ListPanel panel, Action<string> shot)
    {
        ListRow[] Rows() => panel.Grid.Items.Cast<ListRow>().ToArray();
        Check("policies show their state, value and object", Rows().Length == 7 && Rows().Any(r => r[0] is "Otomatik Güncelleştirmeleri Yapılandır" && r[1]!.ToString() == App.Text("StateEnabled") &&
            ((string)r[2]!).Contains("Yükleme saati: 3") && r[3] is "İstemci güvenliği"));
        shot("ilkeler");
        Check("overruled policies are offered", panel.Hidden.IsVisible && (string)panel.Hidden.Content == App.Text("ShowOverruled"));
        panel.Hidden.IsChecked = true;
        Check("overruled policies can be shown", Rows().Length == 8);
        panel.Search.Text = App.Text("StateDisabled");
        Check("a state can be searched for", Rows().Length == 2);
        panel.Search.Text = "";
        panel.Grid.SelectedItem = Rows().First(r => r[0] is "Otomatik Güncelleştirmeleri Yapılandır");
        var details = panel.ShowDetails()!;
        Check("a policy opens with its explanation", details.Values.Any(v => v.Text.StartsWith("Bu ilke ayarı")) && details.Values.Any(v => v.Text == "En az Windows 10"));
        Shot(details, folder, "ilke-ayrintisi");
        details.Close();
    }

    private static void PolicyObjects(ListPanel panel, Action<string> shot)
    {
        var rows = panel.Grid.Items.Cast<ListRow>().ToArray();
        Check("Group Policy objects of computer and user", rows.Length == 5 && rows.Count(r => r[1]!.ToString() == App.Text("ScopeComputer")) == 3 && rows.Count(r => r[1] is @"ATOLYE\ayse.yilmaz") == 2);
        Check("an object that was not applied says why", rows.Single(r => r[0] is "Yalnız sunucular")[2]!.ToString() == App.Text("GpoFiltered"));
        shot("gpo-listesi");
    }

    /// <summary>The drives of the computer in the app's own window.</summary>
    private static void Files(MainWindow window, FakeComputer computer)
    {
        window.Navigate(AppPage.Overview);
        Press(window.Session.Files);
        var place = window.Desk!.Tools.Single(t => t.Tool.Id == "Files");
        Until(() => place.Current is not null, 10);
        var files = (FilesPanel)place.Current!;
        Until(() => files.Grid.Items.Count > 0, 10);
        string[] Names() => files.Grid.Items.Cast<FileRow>().Select(r => r.Name).ToArray();
        FileEntry Entry(string name) => files.Grid.Items.Cast<FileRow>().First(r => r.Name == name).Entry;
        string There(string place) => computer.Share(place);
        Check("the drive opens over the page that is shown", window.NavOverview.IsChecked == true && window.Front == place && files.IsVisible && !window.Overview.IsVisible && place.Bar.Heading.Text == App.Text("Tool_Files") && files.Address.Text == @"C:\" && files.Drives.Children.Count == 2);
        Check("folders come first and Windows' own files stay hidden", Names() is ["Kurulum", ..] names && names[^1] == "kurulum-günlüğü.txt" && !names.Contains("pagefile.sys"));
        Shot(place, folder, "dosyalar");
        files.Protected.IsChecked = true;
        Check("Windows' own files can be shown", Names().Contains("pagefile.sys"));
        files.Protected.IsChecked = false;
        files.Search.Text = "kur günl";
        Check("a folder can be searched", Names() is ["kurulum-günlüğü.txt"]);
        files.Search.Text = "";
        DoubleClick(RowOf(files.Grid, files.Grid.Items.Cast<FileRow>().First(r => r.Name == "Kurulum")));
        Until(() => files.Place == @"C:\Kurulum", 5);
        Check("a double click opens a folder", files.Place == @"C:\Kurulum" && Names() is ["kur.exe", "oku.txt", "sürücü.zip"]);

        var work = Directory.CreateTempSubdirectory("beradmin-files").FullName;
        var asked = new List<string>();
        var answer = true;
        files.Confirm = (_, message) => { asked.Add(message); return answer; };
        Check("files are saved here", Wait(files.SaveAsync([Entry("sürücü.zip"), Entry("oku.txt")], work)) && new FileInfo(Path.Combine(work, "sürücü.zip")).Length == 5_242_880 && File.Exists(Path.Combine(work, "oku.txt")) &&
            asked.Count == 0 && files.State.Text == string.Format(App.Text("FilesSaved"), 2, work));
        answer = false;
        File.WriteAllText(Path.Combine(work, "oku.txt"), "mine");
        Check("nothing is replaced without asking", !Wait(files.SaveAsync([Entry("oku.txt")], work)) && asked.Count == 1 && File.ReadAllText(Path.Combine(work, "oku.txt")) == "mine");
        answer = true;

        var sent = Directory.CreateDirectory(Path.Combine(work, "yazıcı", "inf")).FullName;
        File.WriteAllText(Path.Combine(sent, "a.inf"), "a");
        Check("a folder is sent there", Wait(files.SendAsync([Path.Combine(work, "yazıcı")])) && File.ReadAllText(Path.Combine(There(@"C:\Kurulum"), "yazıcı", "inf", "a.inf")) == "a" && Names().Contains("yazıcı"));
        // A virus scanner opens a file the moment it appears and lets go of it soon after.
        var watched = There(@"C:\Kurulum\taranan.bin");
        var small = Path.Combine(work, "taranan.bin");
        File.WriteAllBytes(small, new byte[3_000_000]);
        FileStream? scanner = null;
        using (var scan = new FileSystemWatcher(There(@"C:\Kurulum")) { EnableRaisingEvents = true })
        {
            void Look(object _, FileSystemEventArgs e)
            {
                if (scanner is null) try { scanner = new(e.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); Task.Delay(700).ContinueWith(_ => scanner.Dispose()); } catch (IOException) { }
            }
            scan.Created += Look;
            Check("a scanner that looks at the new file does not disturb", Wait(files.SendAsync([small])) && new FileInfo(watched).Length == 3_000_000 && scanner is not null);
        }
        Until(() => { try { scanner?.Dispose(); return true; } catch (IOException) { return false; } }, 3);
        using (var held = new FileStream(watched, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            _ = Task.Delay(1000).ContinueWith(_ => held.Dispose());
            Check("a file in use for a moment is waited for", Wait(files.SendAsync([small])) && files.State.Text == string.Format(App.Text("FilesSent"), 1, @"C:\Kurulum"));
        }
        using (var held = new FileStream(watched, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var sending = files.SendAsync([small]);
            Press(place.Bar.Back);
            Pump(100);
            var (lit, hidden) = (window.Session.FilesLight.IsVisible, window.Front is null && window.Overview.IsVisible && !place.IsClosed);
            held.Dispose();
            var arrived = Wait(sending);
            Check("a copy goes on out of sight, and a light says for how long", lit && hidden && arrived && !window.Session.FilesLight.IsVisible);
            Press(window.Session.Files);
            Pump(100);
            Check("the files come back as they were", window.Front == place && files is { IsVisible: true, Place: @"C:\Kurulum" } && files.State.Text == string.Format(App.Text("FilesSent"), 1, @"C:\Kurulum"));
        }
        Check("nothing half stays behind", Directory.GetFiles(There(@"C:\Kurulum")).Length == 4 && Wait(files.DeleteAsync([Entry("taranan.bin")])));
        asked.Clear();
        Check("a folder is made", Wait(files.CreateAsync("yeni")) && Directory.Exists(There(@"C:\Kurulum\yeni")) && files.Grid.SelectedItem is FileRow { Name: "yeni" });
        Check("a name is not used twice", !Wait(files.CreateAsync("yeni")) && files.State.Text.Contains(string.Format(App.Text("FileExists"), 183, "").Trim()));
        Check("a file is renamed", Wait(files.RenameAsync("oku.txt", "beni oku.txt")) && File.Exists(There(@"C:\Kurulum\beni oku.txt")) && !Names().Contains("oku.txt"));
        asked.Clear();
        Check("files and folders are deleted after a question", Wait(files.DeleteAsync([Entry("yazıcı"), Entry("beni oku.txt")])) && asked.Count == 1 && asked[0].Contains(FakeComputer.Name) && !Directory.Exists(There(@"C:\Kurulum\yazıcı")) &&
            Names() is ["yeni", "kur.exe", "sürücü.zip"]);

        var opened = new List<string>();
        files.OpenFile = opened.Add;
        Check("a program is not started here", !Wait(files.OpenAsync(Entry("kur.exe"))) && opened.Count == 0 && files.State.Text == string.Format(App.Text("FileIsProgram"), "kur.exe"));
        files.Address.Text = @"\\pc-0427\c$\Users\ayse.yilmaz\Desktop";
        files.Address.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(files.Address)!, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
        Until(() => files.Place.EndsWith("Desktop"), 5);
        Check("an address can be typed", files.Place == @"C:\Users\ayse.yilmaz\Desktop" && Names() is ["rapor.docx"]);
        Check("a document opens as a copy that cannot be changed by mistake", Wait(files.OpenAsync(Entry("rapor.docx"))) && opened is [var copy] && File.Exists(copy) && (File.GetAttributes(copy) & FileAttributes.ReadOnly) != 0 && Path.GetFileName(copy) == "rapor.docx");
        Press(files.Up);
        Until(() => files.Place.EndsWith("yilmaz"), 5);
        Check("the folder above, with the last one marked", files.Place == @"C:\Users\ayse.yilmaz" && files.Grid.SelectedItem is FileRow { Name: "Desktop" });
        Wait(Went(files.GoAsync(@"C:\Yok")));
        Check("a folder that is not there is named and changes nothing", files.Place == @"C:\Users\ayse.yilmaz" && files.State.Text.StartsWith(@"C:\Yok: ") && files.Grid.Items.Count == 1);
        Wait(Went(files.GoAsync(@"C:\")));
        asked.Clear();
        Check("Windows itself is not deleted or renamed", !Wait(files.DeleteAsync([Entry("Windows")])) && !Wait(files.RenameAsync("Program Files", "x")) && asked.Count == 0 && Directory.Exists(There(@"C:\Windows\System32")) &&
            files.State.Text == string.Format(App.Text("FileProtected"), @"C:\Program Files"));
        computer.Fail = RemoteComputer.FileFailure(5, "");
        Wait(Went(files.GoAsync(@"D:\")));
        Check("a refused folder is explained", files.Place == @"C:\" && files.State.Text.Contains(string.Format(App.Text("FileDenied"), 5, "").Trim()));
        computer.Fail = null;
        Press(place.Bar.Back);
        Check("going back closes the files", place.IsClosed && window.Overview.IsVisible && window.Desk!.Tools.All(t => t != place));
        window.Navigate(AppPage.Tools);
        FilesPanel.Forget();
        Check("opened copies are removed", !File.Exists(opened[0]));
        string[] did = ["FilesSave", "FilesSend", "FilesSend", "FilesSend", "FilesSend", "FilesDelete", "FilesCreate", "FilesCreate", "FilesRename", "FilesDelete", "FilesOpen"];
        Check("the record names what was done with files", App.Log.Entries.Where(e => e.Title.StartsWith(App.Text("Tool_Files") + ": ")).Select(e => e.Title)
            .SequenceEqual(did.Select(key => Titles.On(App.Text("Tool_Files") + ": " + App.Text(key), computer))));

        var prompt = new PromptWindow(App.Text("FilesRename"), App.Text("FileNameAsk"), "rapor.docx", true) { Owner = window };
        prompt.Show();
        Pump(200);
        Check("a new name leaves the ending alone", prompt.Answer.SelectedText == "rapor" && prompt.Accept.IsEnabled && prompt.Problem.Text == "");
        prompt.Answer.Text = "a/b";
        Check("a name that Windows does not take is refused", !prompt.Accept.IsEnabled && prompt.Problem.Text == App.Text("FileNameInvalid"));
        prompt.Close();
        FileWork.Delete(work, CancellationToken.None);
    }

    internal static async Task<bool> Went(Task task) { await task; return true; }

    private static void Resources(MainWindow window, FakeComputer computer)
    {
        var place = Tool(window, "ResourceMonitor");
        var usage = (ResourcePanel)place.Current!;
        Until(() => usage.Readings.Count == 150, 20);
        Check("the monitor measures the computer", usage.IsVisible && computer.Bodies[^1] == ResourceMeter.Body && usage.Readings.Count == 150 && computer.Following == 1);
        Check("now, for processor, memory, disk and network", new[] { usage.CpuNow, usage.MemoryNow, usage.DiskNow, usage.NetworkNow }.All(t => t.Text.Any(char.IsDigit)) && usage.CpuNow.Text.StartsWith('%') && usage.NetworkNow.Text.Contains("bit/"));
        Check("every core and the busiest programs", usage.Cores.Items.Count == 14 && usage.TopCpu.Items.Count == 8 && ((ResourceRow)usage.TopCpu.Items[0]!).Name == "chrome (9120)" && usage.Disks.Items.Count == 2 && usage.Networks.Items.Count == 1);
        Shot(place, folder, "kaynak-izleyicisi");
        Press(usage.Copy);
        Check("the measurements can be copied", Clipboard.GetText().Split(Environment.NewLine) is { Length: 151 } lines && lines.All(l => l.Split('\t').Length == 9));
        Press(usage.Pause);
        Until(() => computer.Following == 0, 5);
        Check("a pause ends the work on the computer", computer.Following == 0 && usage.State.Text.Contains(App.Text("ResourcesPaused")));
        Press(usage.Pause);
        Until(() => computer.Following == 1, 5);
        window.Navigate(AppPage.Overview);
        Until(() => computer.Following == 0, 5);
        Check("nothing is measured behind another page", computer.Following == 0 && !place.IsClosed);
        window.Navigate(AppPage.Tools);
        Until(() => computer.Following == 1, 5);
        Check("it goes on when somebody looks again", computer.Following == 1 && usage.IsVisible && usage.Readings.Count == 150);
        Press(place.Bar.Move);
        Until(() => computer.Following == 1 && place.Own is not null, 5);
        window.Navigate(AppPage.Overview);
        Pump(500);
        Check("in a window of its own it goes on beside the pages", computer.Following == 1 && usage.IsVisible && window.Overview.IsVisible);
        window.Navigate(AppPage.Tools);
        computer.Fail = new RemoteFailure("FileNoShare", 53);
        Until(() => computer.Following == 0, 5);
        Pump(200);
        Check("a lost connection is said and can be tried again", usage.State.Text == ConnectedComputerExtensions.Explain(computer.Fail) && (string)usage.Pause.Content == App.Text("ResourcesResume"));
        computer.Fail = null;
        Press(usage.Pause);
        Until(() => computer.Following == 1, 5);
        place.Close();
        Until(() => computer.Following == 0, 5);
        Check("nothing is measured after its window has closed", computer.Following == 0);
        // Among the parts of Computer Management it rests while another part is shown.
        var management = Tool(window, "ComputerManagement");
        var views = management.Tool.Views;
        Wait(Went(management.Choose(views.First(v => v.Panel == ToolPanel.Resources))));
        Until(() => computer.Following == 1, 5);
        var looked = computer.Following == 1;
        Wait(Went(management.Choose(views[0])));
        Until(() => computer.Following == 0, 5);
        Check("nothing is measured while nobody looks", looked && computer.Following == 0);
        management.Close();
    }

    /// <summary>The same pages for the computer in front of the user.</summary>
    private static void Local(MainWindow window)
    {
        // Without an account it is the user who sits here.
        window.TargetPage.Select("");
        Press(window.TargetPage.Local);
        Pump(500);
        Check("this computer opens at once for the user who sits here", window.Workspace.IsVisible && window.Desk is { Target: null, Computer: LocalComputer } && window.Session.Details.Text.EndsWith(Environment.UserDomainName + @"\" + Environment.UserName));
        Check("local overview", window.Overview.Stats.Children.Count == 6 && Find<TextBlock>(window.Overview.Stats).Any(t => t.Text == Environment.MachineName) && window.Session.PowerShell.IsVisible && !window.Session.Rdp.IsVisible);
        var shell = Terminal(window, window.Session.CommandPrompt);
        Until(() => shell.IsOpen, 40);
        Type(shell.View, "echo here-%USERNAME%");
        Until(() => shell.View.Screen.Text().Contains("here-" + Environment.UserName, StringComparison.OrdinalIgnoreCase), 20);
        Check("CMD of this computer works in the app", shell.IsLive && shell.View.Screen.Text().Contains("here-" + Environment.UserName, StringComparison.OrdinalIgnoreCase));
        shell.Close();
        window.Navigate(AppPage.Tools);
        Pump(200);
        Check("all local tools listed", Find<Button>(window.Tools.Tiles).Count() == Toolbox.Tools.Count + 2 && Named(window.Tools.Tiles, "Open_Files").IsVisible && Named(window.Tools.Tiles, "Open_PowerShellIse").IsVisible);
        var services = Tool(window, "Services");
        Wait(Went(services.Ready));
        var list = (ListPanel)services.Current!;
        Console.WriteLine("  services here: " + list.State.Text);
        Check("a tool shows this computer in the main window", window.Front == services && services.Title == App.Text("Tool_Services") + " · " + Environment.MachineName && list.Grid.Items.Count > 50 && services.Native is { IsVisible: true });
        var registry = Tool(window, "Registry");
        Wait(Went(registry.Ready));
        bool Shown() => Find<TreeViewItem>(registry).Any(i => i.DataContext is RegistryNode { Name: "SOFTWARE" });
        // The tree draws what was read a moment later.
        Until(Shown, 5);
        Check("the registry of this computer opens in the app", ((RegistryPanel)registry.Current!).Path == RegistryPath.Machine && Shown());
        window.Navigate(AppPage.Commands);
        Pump(300);
        var commands = window.Commands;
        commands.Search.Text = "dns";
        Pump(200);
        Check("search filters commands", commands.List.Children.Count is > 0 and < 8);
        commands.Search.Text = "zzzz";
        Pump(200);
        Check("search without match says so", commands.List.Children.Count == 1);
        commands.Search.Text = "";
        window.Navigate(AppPage.Overview);
        Press(Find<Button>(window.Overview.Scenarios).First());
        Pump(300);
        Check("scenario shows its steps", window.NavCommands.IsChecked == true && commands.List.Children.Count == 5);
        var opened = Command(window, "IpConfig");
        Wait(Went(opened.Running));
        Check("a local command runs here", opened is { IsVisible: true, Where: PanePlace.Beside } && opened.Output.Body.Text.Contains("> ipconfig /all") && opened.Output.Body.Text.Length > 100 && !App.Log.Entries[^1].Title.Contains('('));
        window.Leave();
        Check("leaving closes what is open for this computer too", Desk.Everything.Count == 0 && !Application.Current.Windows.OfType<PaneWindow>().Any());
    }

    internal static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Find<T>(child)) yield return nested;
        }
    }

    internal static void Press(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    internal static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    internal static void Until(Func<bool> done, int seconds)
    {
        var clock = Stopwatch.StartNew();
        while (!done() && clock.Elapsed < TimeSpan.FromSeconds(seconds)) Pump(200);
    }

    internal static T Wait<T>(Task<T> task)
    {
        while (!task.IsCompleted) Pump(100);
        return task.GetAwaiter().GetResult();
    }
}
