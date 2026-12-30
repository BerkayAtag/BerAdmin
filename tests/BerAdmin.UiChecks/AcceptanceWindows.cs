// What the app opens itself on a real target: every part of every tool, what can be done there, command lines and Remote Desktop.
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows.Controls;
using System.Windows.Interop;
using BerAdmin.Core;
using BerAdmin.Desktop;
using BerAdmin.Desktop.Views;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

internal static partial class Acceptance
{
    /// <summary>What the last part of a script printed.</summary>
    private static string Said(string script) => Output("powershell.exe", "-NoProfile", "-NonInteractive", "-Command", script).Trim();

    private static bool Went(Task task, int seconds)
    {
        Program.Until(() => task.IsCompleted, seconds);
        return task.IsCompletedSuccessfully;
    }

    /// <summary>Every tool with all of its parts, each of which was read on the target.</summary>
    private static void EveryWindow(MainWindow window)
    {
        var known = new HashSet<string>();
        foreach (var tool in Toolbox.TargetTools.Where(t => t.Views.Any(v => v.Panel is ToolPanel.List or ToolPanel.Events)))
        {
            var clock = Stopwatch.StartNew();
            var opened = Program.Tool(window, tool.Id);
            foreach (var view in tool.Views)
            {
                var first = view == tool.Views[0];
                // The same part of another tool asks the same question; the long way there once is enough.
                if (!known.Add(view.List ?? view.Panel.ToString()) && !first || view.Panel == ToolPanel.Resources) continue;
                if (!first) clock.Restart();
                var going = first ? opened.Ready : opened.Choose(view);
                Program.Until(() => going.IsCompleted, 200);
                var list = opened.Current is EventsPanel events ? events.List : (ListPanel)opened.Current!;
                var rows = list.Read?.Rows ?? [];
                var label = $"{tool.Id}/{view.List ?? view.Panel.ToString()}";
                Console.WriteLine($"  window {label}: {list.State.Text}, {clock.Elapsed.TotalSeconds:N1} s; {(rows.Length > 0 ? string.Join(" | ", rows[0].Cells.Take(12)) : "no row")}");
                check("window on the target " + label, going.IsCompleted && opened.IsVisible && window.Front == opened && opened.Title.EndsWith(Titles.Name(window.Desk!.Computer)) && (rows.Length > 0 && list.State.Text.StartsWith(Environment.MachineName) || list.Read is not null && (view.List is null || Program.MayBeEmpty(TargetLists.Get(view.List)))) &&
                    (view.List is null || rows.Length == 0 || Complete(view.List, rows)));
                if (view.List is "Applications" or "ComputerPolicies" or "PolicyObjects" or "Tasks" or "Services" or "Users") Shot(opened, "gercek-" + view.List);
            }
            if (tool.Id == "EventViewer") Logs(opened);
            opened.Close();
        }
        AtOnce(window);
    }

    private static void Logs(ToolPane opened)
    {
        var events = (EventsPanel)opened.Current!;
        Console.WriteLine($"  {events.Log.Items.Count} event logs {events.Note.Text}");
        check("every event log with entries can be chosen", events.Log.Items.Count > 20 && events.Note.Text == "");
        foreach (var (log, kind, hours) in new[] { ("Application", EventKind.All, 0), ("Security", EventKind.All, 24), ("System", EventKind.All, 720), ("Microsoft-Windows-GroupPolicy/Operational", EventKind.All, 0) })
        {
            var clock = Stopwatch.StartNew();
            var going = events.Show(log, kind, hours);
            Program.Until(() => going.IsCompleted, 120);
            var rows = events.List.Read?.Rows ?? [];
            Console.WriteLine($"  log {log}: {events.List.State.Text}, {clock.Elapsed.TotalSeconds:N1} s; {(rows.Length > 0 ? string.Join(" | ", rows[0].Cells.Take(6)) : "no row")}");
            check("event log " + log, rows.Length > 0);
        }
        Shot(opened, "gercek-olaylar");
        events.List.Grid.SelectedIndex = 0;
        var details = events.List.ShowDetails()!;
        check("an entry has its whole text", details.Values.Any(v => v.Text.Length > 60));
        details.Close();
    }

    /// <summary>People open several windows without waiting for the first one.</summary>
    private static void AtOnce(MainWindow window)
    {
        var clock = Stopwatch.StartNew();
        T Out<T>(T pane) where T : Pane { window.Desk!.TakeOut(pane); return pane; }
        var usage = Out(Program.Tool(window, "ResourceMonitor"));
        // Taken out while they are still being read.
        var opened = new[] { "Services", "ProgramsAndFeatures", "TaskManager", "EventViewer", "LocalUsers", "DeviceManager" }.Select(id => Out(Program.Tool(window, id))).ToArray();
        var command = Out(Program.Command(window, "IpConfig"));
        Program.Until(() => opened.All(o => o.Ready.IsCompleted) && command.Running.IsCompleted && ((ResourcePanel)usage.Current!).Readings.Count >= 3, 240);
        foreach (var one in opened) Console.WriteLine($"  at once {one.Tool.Id}: {(one.Current is EventsPanel events ? events.List : (ListPanel)one.Current!).State.Text}");
        Console.WriteLine($"  at once: {command.Output.State.Text}, {((ResourcePanel)usage.Current!).Readings.Count} measurements, {clock.Elapsed.TotalSeconds:N1} s");
        check("eight windows work at the same time", window.Desk!.Panes.Count(p => p.Own is { IsVisible: true }) == 8 && opened.All(o => (o.Current is EventsPanel events ? events.List : (ListPanel)o.Current!).Read is not null) && command.Output.State.Text == App.Text("OutcomeDone") &&
            ((ResourcePanel)usage.Current!).Readings.Count >= 3);
        foreach (var one in opened.Append(usage)) one.Close();
        command.Close();
        check("nothing of them stays behind", Until(60, () => { Program.Pump(100); return AnswerFiles().Length == 0; }));
    }

    /// <summary>The registry window changes the registry of the target.</summary>
    private static void Edited(ToolPane opened, RegistryPanel registry)
    {
        const string place = @"HKEY_LOCAL_MACHINE\SOFTWARE\BerAdmin check";
        registry.Confirm = (_, _) => true;
        bool Done(Task<bool> task) { Program.Until(() => task.IsCompleted, 60); Console.WriteLine("  registry: " + registry.State.Text); return task.IsCompletedSuccessfully && task.Result; }
        object? Now(string name) { using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\BerAdmin check"); return key?.GetValue(name); }
        Went(registry.GoAsync(@"HKEY_LOCAL_MACHINE\SOFTWARE"), 60);
        check("a key is made on the target", Done(registry.CreateKeyAsync("BerAdmin check")) && registry.Path == place && Registry.LocalMachine.OpenSubKey(@"SOFTWARE\BerAdmin check") is not null);
        check("values are written there", Done(registry.SetAsync(new("Ad", RegistryType.Text, RegistryValue.Parse(RegistryType.Text, "ğüşıöç İ")))) && Now("Ad") is "ğüşıöç İ" &&
            Done(registry.SetAsync(new("Sayı", RegistryType.Number, RegistryValue.Parse(RegistryType.Number, "42")))) && Now("Sayı") is 42);
        check("and removed", Done(registry.RemoveAsync(registry.Values.First(v => v.Name == "Ad"))) && Now("Ad") is null);
        check("the key goes with everything in it", Done(registry.RemoveKeyAsync()) && Registry.LocalMachine.OpenSubKey(@"SOFTWARE\BerAdmin check") is null);
        Went(registry.GoAsync(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion"), 60);
        check("what Windows says about itself is shown", registry.Values.Any(v => v.Name == "ProductName" && v.Display.StartsWith("Windows")));
        Shot(opened, "gercek-kayit-defteri");
        var file = Path.Combine(Path.GetTempPath(), "beradmin-check.reg");
        check("a branch is saved here", Done(registry.ExportAsync(file)) && new FileInfo(file).Length > 100_000);
        File.Delete(file);
        // Windows ends the service after ten quiet minutes; the window starts it again by itself.
        PowerShell("Stop-Service RemoteRegistry -Force");
        Went(registry.GoAsync(@"HKEY_USERS"), 60);
        Console.WriteLine("  after the service has ended: " + registry.State.Text);
        check("a service that has ended meanwhile is started again", registry.Path == RegistryPath.Users && RegistryService() == "Running Disabled");
    }

    [DllImport("advapi32.dll", EntryPoint = "LogonUserW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool LogonUser(string user, string domain, string password, int kind, int provider, out SafeAccessTokenHandle token);

    /// <summary>The buttons of the lists, on things that were made for it.</summary>
    private static void Changes(MainWindow window, string target)
    {
        const string name = "BerAdmin-check";
        PowerShell($$"""
            $ErrorActionPreference = 'Stop';
            New-LocalUser '{{name}}' -Password (ConvertTo-SecureString ('Old1!' + [guid]::NewGuid().ToString('N')) -AsPlainText -Force) | Out-Null;
            New-LocalGroup '{{name}}s' | Out-Null;
            New-NetFirewallRule -DisplayName '{{name}}' -Direction Inbound -Protocol TCP -LocalPort 54321 -Action Block | Out-Null;
            New-Item -ItemType Directory 'C:\{{name}}' | Out-Null;
            New-SmbShare '{{name}}' -Path 'C:\{{name}}' -FullAccess ([Security.Principal.SecurityIdentifier]::new('S-1-1-0').Translate([Security.Principal.NTAccount]).Value) | Out-Null;
            & sc.exe create '{{name}}' binPath= 'C:\Windows\System32\ping.exe' start= demand | Out-Null;
            Register-ScheduledTask '{{name}}' -Action (New-ScheduledTaskAction -Execute ping.exe -Argument '-n 600 127.0.0.55') -User SYSTEM | Out-Null;
            """);

        // Does one thing with one row, as its button does, and says what the window said.
        ListPanel Act(string tool, string list, string row, string key, string entered = "", bool refused = false)
        {
            var opened = Program.Tool(window, tool);
            var view = opened.Tool.Views.First(v => v.List == list);
            Went(opened.Ready, 120);
            if (opened.Tool.Views.Length > 1) Went(opened.Choose(view), 120);
            var panel = (ListPanel)opened.Current!;
            panel.AskAction = (_, _, _, _) => entered;
            var action = RowActions.For(TargetLists.Get(list)).Single(a => a.Key == key);
            panel.Grid.SelectedItem = panel.Grid.Items.Cast<ListRow>().FirstOrDefault(r => r.Cells.Any(c => c is string text && (text.Equals(row, StringComparison.OrdinalIgnoreCase) || text.EndsWith("\\" + row, StringComparison.OrdinalIgnoreCase))));
            var done = panel.ActAsync(action);
            Went(done, 180);
            Console.WriteLine($"  {key} {row}: {panel.State.Text}");
            if (refused) check($"what Windows does not offer is explained: {key} {row}", done.IsCompletedSuccessfully && panel.State.Text == App.Text($"Act_{key}_Refused"));
            else check($"done on the target: {key}", done.IsCompletedSuccessfully && panel.State.Text.StartsWith(App.Text("Act_" + key) + ": " + App.Text("OutcomeDone")));
            return panel;
        }
        bool Is(string script, string expected) { var said = Said(script); if (said != expected) Console.WriteLine($"    there: '{said}' and not '{expected}'"); return said == expected; }

        const string spooler = "$s = Get-CimInstance Win32_Service | Where-Object Name -eq Spooler; $s.State + ' ' + $s.StartMode";
        PowerShell("Set-Service Spooler -StartupType Automatic; Start-Service Spooler");
        Act("Services", "Services", "Spooler", "ServiceStop");
        check("the service has stopped", Is(spooler, "Stopped Auto"));
        Act("Services", "Services", "Spooler", "ServiceManual");
        check("it starts on demand", Is(spooler, "Stopped Manual"));
        Act("Services", "Services", "Spooler", "ServiceStart");
        check("it runs again", Is(spooler, "Running Manual"));
        Act("Services", "Services", "Spooler", "ServiceRestart");
        Act("Services", "Services", "Spooler", "ServiceDelayed", refused: true);
        check("and nothing was changed", Is(spooler, "Running Manual"));
        Act("Services", "Services", name, "ServiceDelayed");
        check("it starts late", Is($"$s = Get-ItemProperty 'HKLM:\\SYSTEM\\CurrentControlSet\\Services\\{name}'; [string]$s.Start + ' ' + $s.DelayedAutostart", "2 1"));
        Act("Services", "Services", name, "ServiceDisabled");
        check("it does not start any more", Is($"(Get-Service '{name}').StartType", "Disabled"));
        Act("Services", "Services", "Spooler", "ServiceAutomatic");
        check("it starts with Windows", Is(spooler, "Running Auto"));

        const string task = $"(Get-ScheduledTask '{name}').State";
        Act("TaskScheduler", "Tasks", name, "TaskRun");
        check("the task runs", Is(task, "Running"));
        Act("TaskScheduler", "Tasks", name, "TaskEnd");
        check("the task has ended", Is(task, "Ready"));
        Act("TaskScheduler", "Tasks", name, "TaskDisable");
        check("the task is switched off", Is(task, "Disabled"));
        Act("TaskScheduler", "Tasks", name, "TaskEnable");
        check("the task is switched on", Is(task, "Ready"));

        const string rule = $"(Get-NetFirewallRule -DisplayName '{name}').Enabled";
        Act("Firewall", "Firewall", name, "RuleDisable");
        check("the firewall rule is off", Is(rule, "False"));
        Act("Firewall", "Firewall", name, "RuleEnable");
        check("the firewall rule is on", Is(rule, "True"));
        Act("DeviceManager", "Devices", "", "DeviceScan");
        Act("GroupPolicy", "ComputerPolicies", "", "PolicyRefresh");

        const string enabled = $"(Get-LocalUser '{name}').Enabled", members = $"@(Get-LocalGroupMember '{name}s').Name -replace '.*\\\\', '' -join ','";
        Act("LocalUsers", "Users", name, "UserDisable");
        check("the user is switched off", Is(enabled, "False"));
        Act("LocalUsers", "Users", name, "UserEnable");
        check("the user is switched on", Is(enabled, "True"));
        var secret = "Yeni-Şifre 1!" + Guid.NewGuid().ToString("N");
        Act("LocalUsers", "Users", name, "UserPassword", secret);
        var signsIn = LogonUser(name, ".", secret, 3, 0, out var token);
        token.Dispose();
        check("the user signs in with the new password, which is in no record", signsIn && !App.Log.Entries.Any(e => (e.Title + e.Command + e.Outcome + e.Output).Contains(secret)));
        var refused = Program.Tool(window, "LocalUsers");
        var users = (ListPanel)refused.Current!;
        users.AskAction = (_, _, _, _) => "a";
        PowerShell("net.exe accounts /minpwlen:8 | Out-Null");
        users.Grid.SelectedItem = users.Grid.Items.Cast<ListRow>().First(r => r[0] is name);
        Went(users.ActAsync(RowActions.For(TargetLists.Users).Single(a => a.Key == "UserPassword")), 60);
        Console.WriteLine("  a password that is too short: " + users.State.Text);
        check("a password that the target does not accept is named", users.State.Text.StartsWith(App.Text("NativePasswordRefused").Split('(')[0]));
        Act("LocalUsers", "Groups", name + "s", "GroupAdd", name);
        check("the group has a new member", Is(members, name));
        Act("LocalUsers", "Groups", name + "s", "GroupRemove", Environment.MachineName + "\\" + name);
        check("the group is empty again", Is(members, ""));

        // Somebody else at the target's shares: the new user, with a file open.
        var net = Path.Combine(@"\\127.0.0.1", name);
        File.WriteAllText($@"C:\{name}\open.txt", "open");
        check("a share is in use", Execute("net.exe", ["use", net, secret, "/user:" + Environment.MachineName + "\\" + name]).Code == 0);
        using (var file = File.OpenRead(Path.Combine(net, "open.txt")))
        {
            Act("ComputerManagement", "OpenFiles", @$"C:\{name}\open.txt", "OpenFileClose");
            check("the file is no longer open", Is($"@(Get-SmbOpenFile | Where-Object Path -like '*{name}\\open.txt').Count", "0"));
        }
        Act("ComputerManagement", "ShareSessions", name, "SessionClose");
        Act("ComputerManagement", "Shares", name, "ShareRemove");
        check("the folder is not shared any more", Is($"@(Get-SmbShare | Where-Object Name -eq '{name}').Count", "0"));
        Execute("net.exe", ["use", net, "/delete", "/y"]);

        // A program on the target that is ended from the list.
        using (var victim = Process.Start(new ProcessStartInfo("ping.exe", "-n 600 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!)
        {
            var opened = Program.Tool(window, "TaskManager");
            var panel = (ListPanel)opened.Current!;
            Went(opened.Ready, 120);
            panel.AskEnd = (_, id, _, _) => [id];
            panel.Grid.SelectedItem = panel.Grid.Items.Cast<ListRow>().FirstOrDefault(r => r[1] is decimal id && id == victim.Id);
            Went(panel.EndAsync(), 120);
            Console.WriteLine("  end: " + panel.State.Text);
            check("a program is ended from its window", victim.WaitForExit(5000));
        }
        foreach (var one in window.Desk!.Tools.ToArray()) one.Close();
        PowerShell($"sc.exe delete '{name}' | Out-Null; Remove-LocalUser '{name}'; Remove-LocalGroup '{name}s'; Remove-NetFirewallRule -DisplayName '{name}'; Unregister-ScheduledTask '{name}' -Confirm:$false; Remove-Item 'C:\\{name}' -Recurse -Force");
        check("the target is still connected", Dns.GetHostAddresses(target).Length > 0 && window.Workspace.IsVisible);
    }

    // ----- Command windows of the app.

    private static bool Shows(TerminalPane shell, string text) => shell.View.Screen.Text().Contains(text, StringComparison.OrdinalIgnoreCase);

    private static void CommandLines(MainWindow window)
    {
        var session = window.Session;
        var shells = new List<TerminalPane>();
        foreach (var (button, line) in new[] { (session.PowerShell, "[Environment]::MachineName + '/' + [Environment]::UserName"), (session.CommandPrompt, "echo %COMPUTERNAME%/%USERNAME%") })
        {
            var clock = Stopwatch.StartNew();
            var shell = Program.Terminal(window, button);
            shells.Add(shell);
            Program.Until(() => Shows(shell, "[" + Environment.MachineName + "]") || shell.Session is { IsCompleted: true }, 60);
            Console.WriteLine($"  {button.Name} in the app: {clock.Elapsed.TotalSeconds:N1} s; {shell.Bar.Note.Text}");
            Program.Type(shell.View, line);
            var works = Went(Shown(shell, $"{Environment.MachineName}/{Environment.UserName}", 30), 40);
            Program.Type(shell.View, "ipconfig");
            Went(Shown(shell, "Windows IP Configuration", 20), 30);
            Program.Pump(1000);
            Console.WriteLine(string.Join(Environment.NewLine, shell.View.Screen.Text().Split(Environment.NewLine).Select(l => "    | " + l)));
            check(button.Name + " works inside the app", works && Shows(shell, "Windows IP Configuration") && shell.IsLive);
            Shot(shell, "gercek-" + button.Name.ToLowerInvariant());
        }
        check("Windows opened no console window for them", !Windows().Any(w => Title(w).Contains("PsExec", StringComparison.OrdinalIgnoreCase)));

        // Lists come and go through the same service of PsExec. The open command lines must not notice.
        foreach (var id in new[] { "Services", "DiskManagement", "NetworkConnections" })
        {
            var opened = Program.Tool(window, id);
            Went(opened.Ready, 120);
            check("a list is read beside open command windows: " + id, ((ListPanel)opened.Current!).Read is not null);
            opened.Close();
        }
        // One of them goes on in a window of its own, the other one here behind what is opened next.
        Program.Press(shells[0].Bar.Move);
        Program.Press(shells[1].Bar.Back);
        Program.Pump(3000);
        check("one is taken out and one is out of sight", shells[0] is { IsVisible: true, Own: not null } && shells[1] is { IsVisible: false, IsLive: true } && window.Front is null && session.CommandPromptLight.IsVisible);
        foreach (var shell in shells)
        {
            // Only the answer has the name in it, not what is typed. PsExec mixes the two when somebody types ahead.
            Program.Type(shell.View, shell == shells[0] ? "'still-' + [Environment]::UserName" : "echo still-%USERNAME%");
            var goesOn = Went(Shown(shell, "still-" + Environment.UserName, 20), 30) && shell.IsLive;
            check("the command window goes on: " + shell.Title, goesOn);
            if (!goesOn) Console.WriteLine(string.Join(Environment.NewLine, shell.View.Screen.Text().Split(Environment.NewLine).Select(l => "    | " + l)));
        }
        var programs = Ids("PsExec64").Count;
        Program.Type(shells[0].View, "exit");
        Program.Until(() => shells[0].IsClosed, 30);
        check("exit closes the window", shells[0].IsClosed && shells[0].Own is null);
        var there = Ids("cmd");
        check("its button brings the other one back", Program.Terminal(window, session.CommandPrompt) == shells[1] && shells[1].IsVisible);
        shells[1].Close();
        check("closing it ends the session on the target", Until(60, () => { Program.Pump(100); return Ids("cmd").Count < there.Count && Ids("PsExec64").Count == 0; }));
        Console.WriteLine($"  {programs} PsExec before, {Ids("PsExec64").Count} after; {Ids("BerAdmin.Desktop").Count} hidden BerAdmin");
        check("no hidden BerAdmin stays behind", Until(20, () => { Program.Pump(100); return Ids("BerAdmin.Desktop").Count == 0; }));
    }

    private static async Task Shown(TerminalPane shell, string text, int seconds)
    {
        for (var clock = Stopwatch.StartNew(); !Shows(shell, text); await Task.Delay(200))
            if (clock.Elapsed.TotalSeconds > seconds) throw new TimeoutException(text);
    }

    /// <summary>The command lines of the app over WinRM.</summary>
    private static void Lines(string target, int port)
    {
        using var computer = Connect(target, account, Path.Combine(Environment.SystemDirectory, "whoami.exe"));
        foreach (var (kind, line) in new[] { (HandoffKind.PowerShell, "[Environment]::MachineName + '/' + [Environment]::UserName"), (HandoffKind.CommandPrompt, "echo %COMPUTERNAME%/%USERNAME%") })
            Line(check, computer, kind, line, $"{Environment.MachineName}/{Environment.UserName}", $"{kind} over {port}");
        Broken(computer, port);
    }

    /// <summary>A session that breaks off says so and leaves nobody at a prompt of this computer.</summary>
    private static void Broken(IConnectedComputer computer, int port)
    {
        var screen = new TerminalScreen(110, 30);
        string Text() { lock (screen) return screen.Text(); }
        var before = Ids("wsmprovhost");
        using var terminal = Wait(Task.Run(() => computer.TerminalAsync(HandoffKind.PowerShell, 110, 30, CancellationToken.None)));
        screen.Replied += terminal.Send;
        terminal.Listen(text => { lock (screen) screen.Write(text); });
        Until(60, () => Text().TrimEnd().EndsWith('>') || terminal.Ended.IsCompleted);
        foreach (var id in Ids("wsmprovhost").Except(before)) Process.GetProcessById(id).Kill();
        terminal.Send("hostname\r");
        var told = Until(90, () => Closed(Text()));
        Console.WriteLine(string.Join(Environment.NewLine, Text().Split(Environment.NewLine).Select(l => "    | " + l)));
        check("a session that has broken off says so: " + port, told && !terminal.Ended.IsCompleted);
        terminal.Send("\r");
        check("and closes instead of running commands here: " + port, Until(20, () => terminal.Ended.IsCompleted));
    }

    /// <summary>Opens a command line, types into it and leaves it again.</summary>
    internal static void Line(Action<string, bool> check, IConnectedComputer computer, HandoffKind kind, string line, string expected, string label)
    {
        var screen = new TerminalScreen(110, 30);
        string Text() { lock (screen) return screen.Text(); }
        var ended = -1;
        try
        {
            using var terminal = Wait(Task.Run(() => computer.TerminalAsync(kind, 110, 30, CancellationToken.None)));
            // Some programs ask the console where its cursor stands and wait for the answer.
            screen.Replied += terminal.Send;
            terminal.Listen(text => { lock (screen) screen.Write(text); });
            Until(60, () => Text().TrimEnd().EndsWith('>') || terminal.Ended.IsCompleted);
            terminal.Send(line + "\r");
            var works = Until(30, () => Text().Contains(expected, StringComparison.OrdinalIgnoreCase));
            terminal.Send("exit\r");
            var closes = Until(40, () => terminal.Ended.IsCompleted);
            ended = closes ? terminal.Ended.Result : -1;
            check($"command line in the app: {label}", works && closes && ended == 0);
        }
        catch (Exception e) when (ConnectedComputerExtensions.IsExpected(e))
        {
            Console.WriteLine("  " + ConnectedComputerExtensions.Explain(e));
            check($"command line in the app: {label}", false);
        }
        Console.WriteLine($"  {label} ended with {ended}{Environment.NewLine}" + string.Join(Environment.NewLine, Text().Split(Environment.NewLine).Select(l => "    | " + l)));
    }

    // ----- Remote Desktop.

    /// <summary>
    /// Windows Server lets somebody else sign in to it while it is in use, also from itself. Windows 11 shows its desktop to
    /// one person at a time and refuses that to itself, which the window has to say.
    /// </summary>
    private static void DesktopOf()
    {
        var name = Environment.MachineName;
        // Windows asks before it goes on to a computer whose certificate nobody vouches for. Here somebody does.
        PowerShell("Get-ChildItem 'Cert:\\LocalMachine\\Remote Desktop' | ForEach-Object { $s = [Security.Cryptography.X509Certificates.X509Store]::new('Root', 'LocalMachine'); $s.Open('ReadWrite'); $s.Add([Security.Cryptography.X509Certificates.X509Certificate2]::new($_.RawData)); $s.Close() }");
        using var computer = new FakeComputer { Endpoint = new(name, IPAddress.Loopback), SignIn = (name, account.User, App.Accounts.Password(account)) };
        using var desk = new Desk(computer);
        // Something to be taken out of, as the main window is.
        var stage = new Grid();
        var main = new System.Windows.Window { Content = stage, Width = 1280, Height = 860, Left = 20, Top = 20, Title = "Main" };
        main.Show();
        desk.Shown += pane => { stage.Children.Add(pane); pane.Stand(PanePlace.Page); };
        desk.Left += stage.Children.Remove;
        using var asked = new Questions();
        var clock = Stopwatch.StartNew();
        var opened = desk.OpenDesktop()!;
        // Said is empty once the desktop is there, and holds the reason when there will be none.
        Program.Until(() => opened.IsLive == (opened.Said == "") && (opened.IsLive || opened.Control is null), 120);
        Console.WriteLine($"  Remote Desktop in the app: '{opened.Said}', {(opened.IsLive ? "open" : "not open")} after {clock.Elapsed.TotalSeconds:N1} s; asked: {asked.Said}");
        if (opened.IsLive) Program.Pump(8000);
        ShotOf(new WindowInteropHelper(main).Handle, "gercek-uzak-masaustu");
        var sessions = Said("quser.exe 2>&1 | Out-String");
        Console.WriteLine(sessions);
        if (Said("(Get-CimInstance Win32_OperatingSystem).ProductType") == "1")
            check("Windows 11 says why it does not show its desktop to itself", !opened.IsLive && opened.Said.Length > App.Text("RdpClosed").Length || opened.IsLive && opened.Said == "");
        else check("the desktop opens inside the app, signed in with the account", opened is { IsLive: true, Said: "" } && sessions.Contains(account.User, StringComparison.OrdinalIgnoreCase));
        if (opened.IsLive)
        {
            // The session on the target must not notice that its picture moves to another window and back.
            string Session() => sessions.Split('\n').FirstOrDefault(l => l.Contains(account.User, StringComparison.OrdinalIgnoreCase))?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(w => w.StartsWith("rdp-tcp#")) ?? "none";
            var (before, control, records) = (Session(), opened.Control, App.Log.Entries.Count);
            desk.TakeOut(opened);
            Program.Pump(5000);
            ShotOf(new WindowInteropHelper(opened.Own!).Handle, "gercek-uzak-masaustu-ayri");
            sessions = Said("quser.exe 2>&1 | Out-String");
            Console.WriteLine($"  taken out: {before}, {Session()}; '{opened.Said}'");
            check("taking the desktop out does not disturb the session", opened is { IsLive: true, Said: "", Own.IsVisible: true } && opened.Control == control && before != "none" && Session() == before && App.Log.Entries.Count == records && stage.Children.Count == 0);
            desk.PutBack(opened);
            Program.Pump(3000);
            sessions = Said("quser.exe 2>&1 | Out-String");
            check("nor does putting it back", opened is { IsLive: true, Said: "", Own: null } && opened.Control == control && Session() == before && stage.Children.Count == 1);
        }
        opened.Close();
        main.Close();
        check("closing it ends the connection", Until(30, () => { Program.Pump(100); return !Said("quser.exe 2>&1 | Out-String").Split('\n').Any(l => l.Contains(account.User, StringComparison.OrdinalIgnoreCase) && l.Contains("rdp-tcp#")); }));
        PowerShell($"(quser.exe 2>$null) | Select-String '^\\s*{account.User}\\s' | ForEach-Object {{ $id = ($_.Line.Trim() -split '\\s+' | Where-Object {{ $_ -match '^\\d+$' }})[0]; logoff.exe $id }}; exit 0");
    }
}
