// Windows-only checks of the real window: every page renders, the ready commands run,
// and screenshots are written from the live visual tree.
// Usage: BerAdmin.UiChecks [screenshot-folder] | acceptance <target>
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BerAdmin.Core;
using BerAdmin.Desktop;
using BerAdmin.Desktop.Views;

internal static class Program
{
    private static int passed;
    private static readonly List<string> failures = [];

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["acceptance", var target])
        {
            try { Acceptance.Run(Check, target); }
            catch (Exception e) { failures.Add(e.ToString()); }
            return Report();
        }
        var folder = Path.GetFullPath(args.Length > 0 ? args[0] : "screenshots");
        Directory.CreateDirectory(folder);
        // Awaits started from this thread must come back to it, as they do inside the running app.
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new App();
        app.InitializeComponent();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var unhandled = new List<string>();
        app.DispatcherUnhandledException += (_, e) => { unhandled.Add(e.Exception.ToString()); e.Handled = true; };

        var window = new MainWindow { Width = 1280, Height = 860, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
        window.Show();
        try
        {
            Strings();
            Catalog();
            Commands();
            Pages(window, folder);
        }
        catch (Exception e) { failures.Add(e.ToString()); }
        Check("no unhandled UI exception", unhandled.Count == 0);
        foreach (var error in unhandled) Console.WriteLine(error);
        window.Close();
        app.Shutdown();

        return Report();
    }

    private static int Report()
    {
        Console.WriteLine($"{passed} UI checks passed, {failures.Count} failed.");
        foreach (var failure in failures) Console.WriteLine("FAIL " + failure);
        return failures.Count == 0 ? 0 : 1;
    }

    private static void Check(string name, bool ok)
    {
        if (ok) { passed++; Console.WriteLine("PASS " + name); }
        else { failures.Add(name); Console.WriteLine("FAIL " + name); }
    }

    private static void Strings()
    {
        var keys = Toolbox.Commands.SelectMany(c => new[] { "Cmd_" + c.Id, "Cmd_" + c.Id + "_Desc" })
            .Concat(Toolbox.Scenarios.Select(s => "Scn_" + s.Id))
            .Concat(Toolbox.Tools.Select(t => "Tool_" + t.Id))
            .Concat(Enum.GetNames<CommandCategory>().Select(n => "Cat_" + n))
            .Concat(["FindingGood", "FindingDisk", "FindingMemory", "FindingReboot", "FindingUptime"])
            .Concat(new[] { "Running", "Done", "DoneWithCode", "Canceled", "Timeout", "Failed", "Elevated" }.Select(o => "Outcome" + o))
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
            if (!File.Exists(CommandRunner.ProgramPath(command.Program)))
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
        foreach (var command in Toolbox.Commands.Where(c => c.CapturesOutput))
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
                var result = Wait(CommandRunner.RunAsync(plan, CancellationToken.None));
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

        // Elevated commands open a window in the app; here only their scripts are parsed.
        foreach (var command in Toolbox.Commands.Where(c => c.NeedsElevation))
        {
            var start = new ProcessStartInfo(CommandRunner.ProgramPath("powershell.exe")) { UseShellExecute = false, RedirectStandardOutput = true };
            start.Environment["BERADMIN_SCRIPT"] = CommandRunner.ElevatedScript(command.Plan());
            foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command",
                "$e=$null; [void][System.Management.Automation.Language.Parser]::ParseInput($env:BERADMIN_SCRIPT,[ref]$null,[ref]$e); $e.Count" })
                start.ArgumentList.Add(a);
            using var process = Process.Start(start)!;
            var count = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit();
            Check("elevated script parses " + command.Id, count == "0");
        }
        // The runner is already an administrator: run one read-only repair check the way the elevated window would.
        var dism = new ProcessStartInfo(CommandRunner.ProgramPath("powershell.exe")) { UseShellExecute = false, RedirectStandardOutput = true };
        foreach (var a in new[] { "-NoLogo", "-NoProfile", "-Command", CommandRunner.ElevatedScript(Toolbox.Command("DismCheck").Plan()) })
            dism.ArgumentList.Add(a);
        using var check = Process.Start(dism)!;
        var printed = check.StandardOutput.ReadToEnd();
        check.WaitForExit();
        Console.WriteLine($"  DismCheck (elevated form): exit {check.ExitCode}");
        Check("elevated form runs DismCheck", check.ExitCode == 0 && printed.Contains("Deployment Image"));
    }

    private static void Pages(MainWindow window, string folder)
    {
        void Shot(string name)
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

        window.Navigate(AppPage.Overview);
        Pump(1500);
        Check("overview filled", window.Overview.Stats.Children.Count == 6 && window.Overview.Findings.Children.Count > 0);
        Shot("genel-bakis");

        window.Navigate(AppPage.Commands);
        Pump(300);
        var commands = window.Commands;
        var total = Toolbox.Commands.Count(c => !c.NeedsTarget);
        Check("all ready commands listed", commands.List.Children.Count == total);
        commands.Search.Text = "dns";
        Pump(200);
        Check("search filters commands", commands.List.Children.Count is > 0 and < 8);
        commands.Search.Text = "zzzz";
        Pump(200);
        Check("search without match says so", commands.List.Children.Count == 1);
        commands.Search.Text = "";
        commands.ShowScenario("SlowComputer");
        Pump(300);
        Check("scenario shows its steps", commands.List.Children.Count == 5);

        // Press a real Run button and wait for the output panel.
        commands.ShowScenario("NoNetwork");
        Pump(300);
        Press(Find<Button>(commands.List).First(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "Run_IpConfig"));
        Until(() => App.Log.Entries.Count > 0, 30);
        Check("run button shows output", commands.Output.Body.Text.Contains("> ipconfig /all") &&
            commands.Output.Body.Text.Length > 100);
        Check("run is logged", App.Log.Entries.Count == 1 && App.Log.Entries[0].Output.Length > 0);
        Shot("hazir-komutlar");

        window.Navigate(AppPage.Tools);
        Check("all tools listed", window.Tools.Tiles.Children.Count == Toolbox.Tools.Count);
        Shot("windows-araclari");

        window.Navigate(AppPage.Target);
        Pump(300);
        var target = window.TargetPage;
        Check("target actions locked without consent", !target.Clients.IsEnabled && !target.RemoteCommands.IsEnabled && !target.Probe.IsEnabled);
        target.Host.Text = "8.8.8.8";
        target.Consent.IsChecked = true;
        Check("public address stays locked", !target.RemoteCommands.IsEnabled && !target.Probe.IsEnabled);
        var address = PrivateAddress() ?? "10.0.0.1";
        target.Host.Text = address;
        Check("new target clears consent", target.Consent.IsChecked == false && !target.Clients.IsEnabled);
        target.Consent.IsChecked = true;
        Check("consent unlocks target actions", target.Clients.IsEnabled && target.RemoteCommands.IsEnabled && target.Probe.IsEnabled);
        var before = App.Log.Entries.Count;
        Press(target.RemoteCommands.Children.OfType<Button>().First());
        Until(() => App.Log.Entries.Count > before, 30);
        Check("remote quick test runs", target.RemoteOutput.Body.Text.Contains("> ping -n 4 " + address));
        Shot("uzak-bilgisayar");

        // Consoles are open to a short name too; only inventory asks for the full one.
        target.Host.Text = "PC-07";
        target.Consent.IsChecked = true;
        Check("short name unlocks consoles", target.Clients.IsEnabled && !target.Inventory.IsEnabled);
        Check("remote PowerShell and CMD are offered", target.RemotePowerShell.IsEnabled && target.RemoteCmd.IsEnabled);

        // A name that does not lead to one private address gets no command at all.
        target.Host.Text = "dns.google";
        target.Consent.IsChecked = true;
        before = App.Log.Entries.Count;
        Press(target.RemoteCommands.Children.OfType<Button>().First());
        Until(() => target.RemoteCommands.IsEnabled && target.Result.Text != App.Text("VerifyClient"), 10);
        Pump(1000);
        var refusals = new[] { "Ambiguous", "OutsideLab", "DnsFailed", "DnsTimedOut" }.Select(App.Text);
        Check("public name is refused: " + target.Result.Text,
            App.Log.Entries.Count == before && refusals.Contains(target.Result.Text));

        window.Navigate(AppPage.History);
        Check("history holds the runs", window.History.Report.Text.Contains("ipconfig /all"));
        Shot("oturum-kaydi");

        App.SetTheme(true);
        window.Navigate(AppPage.Overview);
        Shot("genel-bakis-koyu");
        window.Navigate(AppPage.Commands);
        Shot("hazir-komutlar-koyu");

        App.SetLanguage(true);
        window.Navigate(AppPage.Overview);
        Pump(300);
        Check("english switches built text", Find<TextBlock>(window.Overview).Any(t => t.Text == "What needs attention"));
        Shot("overview-en-dark");
        App.SetLanguage(false);
        App.SetTheme(false);
    }

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Find<T>(child)) yield return nested;
        }
    }

    private static void Press(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void Until(Func<bool> done, int seconds)
    {
        var clock = Stopwatch.StartNew();
        while (!done() && clock.Elapsed < TimeSpan.FromSeconds(seconds)) Pump(200);
    }

    private static T Wait<T>(Task<T> task)
    {
        while (!task.IsCompleted) Pump(100);
        return task.GetAwaiter().GetResult();
    }
}
