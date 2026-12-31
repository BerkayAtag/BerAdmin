// What BerAdmin opens for its tools: in the main window with a way back, taken out into windows of their own, and what can
// be done in them.
using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BerAdmin.Core;
using BerAdmin.Desktop;
using BerAdmin.Desktop.Views;
using Microsoft.Win32;

internal static partial class Program
{
    /// <summary>Not every machine has a printer or somebody who uses its shares, and a virtual one may not know its memory.</summary>
    internal static bool MayBeEmpty(TargetList list) => list.Id is "Printers" or "ShareSessions" or "OpenFiles" or "Startup" or "Memory" or "Displays" or "Updates";

    /// <summary>Presses the tile of a tool and hands over what opens.</summary>
    internal static ToolPane Tool(MainWindow window, string id)
    {
        Press(Named(window.Tools.Tiles, "Open_" + id));
        var opened = window.Desk!.Tools.Single(t => t.Tool.Id == id);
        // Its first part is asked for once it is there.
        Until(() => opened.IsLoaded && opened.Current is not null, 10);
        return opened;
    }

    /// <summary>Presses a ready command and hands over what opens.</summary>
    internal static CommandPane Command(MainWindow window, string id)
    {
        Press(Named(window.Commands.List, "Run_" + id));
        return window.Desk!.Commands.Single(c => c.Command.Id == id);
    }

    /// <summary>Everything that has a tile opens in the main window, leads back to the tiles, and can be taken out.</summary>
    private static void ToolPanes(MainWindow window, FakeComputer computer)
    {
        var desk = window.Desk!;
        var windows = Application.Current.Windows.Count;
        foreach (var tool in Toolbox.TargetTools.Where(t => t.Views.Length > 0 && t.Command is null))
        {
            // The ones before stay open in windows of their own.
            var (around, others) = (Application.Current.Windows.Count, desk.Panes.Count);
            var opened = Tool(window, tool.Id);
            Wait(Went(opened.Ready));
            Pump(50);
            Check("opens in the main window: " + tool.Id, opened is { IsVisible: true, Own: null, Where: PanePlace.Page } && window.Front == opened && Window.GetWindow(opened) == window && Application.Current.Windows.Count == around &&
                !window.Tools.IsVisible && window.Session.IsVisible && window.NavTools.IsChecked == true);
            Check("says what it is, with a way back and a way out: " + tool.Id, opened.Bar.Heading is { IsVisible: true } heading && heading.Text == App.Text("Tool_" + tool.Id) && opened.Bar.Back.IsVisible &&
                opened.Bar.Move is { IsVisible: true } move && move.ActualWidth == move.ActualHeight && (string)move.ToolTip == App.Text("TakeOut") && !opened.Bar.Computer.IsVisible);
            Check("says its name once: " + tool.Id, tool.Views.Length > 1 || Find<TextBlock>(opened).Count(t => t.IsVisible && t.Text == App.Text("Tool_" + tool.Id)) == 1);
            Press(opened.Bar.Back);
            Pump(50);
            Check("going back leads to the tools: " + tool.Id, opened.IsClosed && window.Front is null && window.Tools.IsVisible && desk.Panes.Count == others);

            opened = Tool(window, tool.Id);
            Wait(Went(opened.Ready));
            Check("offers Windows' own window where there is one: " + tool.Id, opened.Native is not null == tool.Console is not null);
            Check("its parts are listed: " + tool.Id, opened.Side.IsVisible == tool.Views.Length > 1 && opened.Choices.Children.Count == (tool.Views.Length > 1 ? tool.Views.Length : 0));
            foreach (var view in tool.Views)
            {
                if (tool.Views.Length > 1) Wait(Went(opened.Choose(view)));
                if (opened.Current is not ListPanel panel) continue;
                var list = TargetLists.Get(view.List!);
                Check($"shows {view.List}: {tool.Id}", panel.IsVisible && computer.Bodies.Contains(list.Body) && panel.Grid.Columns.Count == list.Columns.Count(c => !c.Detail) &&
                    panel.Grid.Items.Count >= 1 && panel.State.Text.StartsWith(FakeComputer.Name) && panel.Heading.Text == App.Text(view.Name) && panel.Heading.IsVisible == tool.Views.Length > 1);
                Sorted(panel);
            }
            var asked = computer.Bodies.Count;
            if (tool.Views.Length > 1)
            {
                Wait(Went(opened.Choose(tool.Views[0])));
                Check("a part that was read stays as it was: " + tool.Id, computer.Bodies.Count == asked && opened.Current!.IsVisible);
            }

            var shown = opened.Current;
            Press(opened.Bar.Move);
            Pump(300);
            Check("can be taken out into a window of its own: " + tool.Id, opened is { IsVisible: true, Where: PanePlace.Window, Own: { IsVisible: true, Owner: null, ShowInTaskbar: true } own } && own.Title == App.Text("Tool_" + tool.Id) + " · " + FakeComputer.Name &&
                opened.Bar.Computer is { IsVisible: true } name && name.Text == FakeComputer.Name && opened.Bar.Details.Text.Contains("Atölye yönetici") && !opened.Bar.Back.IsVisible && (string)opened.Bar.Move.ToolTip == App.Text("PutBack"));
            Check("it is the same one there, and nothing is read again: " + tool.Id, opened.Current == shown && shown!.IsVisible && (shown is ResourcePanel || computer.Bodies.Count == asked));
            Check("the tools are back in the main window: " + tool.Id, window.Front is null && window.Tools.IsVisible);
        }
        var all = Toolbox.TargetTools.Count(t => t.Views.Length > 0 && t.Command is null);
        Check("all of them are open side by side", desk.Tools.Count() == all && desk.Tools.All(t => t.Own is { IsVisible: true }) && desk.Tools.Select(t => (t.Own!.Left, t.Own.Top)).Distinct().Count() >= 8);
        var again = desk.Tools.Single(t => t.Tool.Id == "Services");
        Check("a press on its tile brings the same window", Tool(window, "Services") == again && desk.Tools.Count() == all && again.Own is { IsVisible: true } && window.Front is null);
        var before = computer.Bodies.Count;
        var (left, had) = (again.Own!, again.Current);
        Press(again.Bar.Move);
        Pump(100);
        Check("it can be put back into the main window", again is { IsVisible: true, Own: null, IsClosed: false, Where: PanePlace.Page } && window.Front == again && !left.IsVisible && again.Current == had && computer.Bodies.Count == before && again.Bar.Back.IsVisible);
        again = desk.Tools.Single(t => t.Tool.Id == "Firewall");
        again.Own!.Close();
        Pump(50);
        Check("closing its window closes the tool", again.IsClosed && desk.Tools.All(t => t != again) && Tool(window, "Firewall") != again);

        // From here on in the main window, where people see them.
        ToolPane Pane(string id)
        {
            var pane = desk.Tools.Single(t => t.Tool.Id == id);
            if (pane.Own is not null) desk.PutBack(pane); else desk.Open(pane.Tool);
            Pump(50);
            return pane;
        }
        ListPanel Panel(string id) => (ListPanel)Pane(id).Current!;
        Action<string> Shots(string id) => name => Shot(Pane(id), folder, name);
        Applications(Panel("ProgramsAndFeatures"), Shots("ProgramsAndFeatures"));
        computer.SystemBodies.Clear();
        Processes(computer, Panel("TaskManager"), Shots("TaskManager"));
        Devices(Panel("DeviceManager"), Shots("DeviceManager"));
        Sheet(Panel("SystemProperties"));
        var policies = Pane("GroupPolicy");
        Policies(Panel("GroupPolicy"), Shots("GroupPolicy"));
        Wait(Went(policies.Choose(policies.Tool.Views[2])));
        PolicyObjects(Panel("GroupPolicy"), Shots("GroupPolicy"));
        Shots("ComputerManagement")("bilgisayar-yonetimi");
        Shots("SystemInformation")("sistem-bilgisi");
        // The way back is the way that has led here.
        var trail = new[] { "SystemInformation", "ComputerManagement", "GroupPolicy", "SystemProperties", "DeviceManager", "TaskManager", "ProgramsAndFeatures", "Firewall", "Services" };
        var way = new List<string>();
        for (; window.Front is ToolPane front && way.Count < 20; Press(front.Bar.Back)) way.Add(front.Tool.Id);
        Check("going back leads through all of them: " + string.Join(" ", way), way.SequenceEqual(trail) && window.Tools.IsVisible);

        computer.Fail = new FormatException();
        var firewall = (ListPanel)Tool(window, "Firewall").Current!;
        Until(() => firewall.Reload.IsEnabled, 5);
        Press(firewall.Reload);
        Pump(300);
        Check("an unreadable answer is said and can be asked for again", firewall.State.Text == App.Text("ListUnread") && firewall.Reload.IsEnabled);
        computer.Fail = null;

        foreach (var opened in desk.Tools.ToArray()) opened.Close();
        Pump(200);
        Check("closed windows are forgotten", desk.Panes.Count == 0 && computer.Following == 0 && !computer.Disposed && Application.Current.Windows.Count == windows);

        var canceled = computer.Canceled;
        computer.Hold = new();
        var impatient = Tool(window, "Services");
        Press(impatient.Bar.Back);
        Pump(300);
        Check("nobody has to wait for a list to go back", impatient.IsClosed && computer.Canceled == canceled + 1 && window.Tools.IsVisible);
        computer.Hold = null;
    }

    /// <summary>A click with everything that belongs to it, as the mouse makes one.</summary>
    private static void Click(ButtonBase button) => typeof(ButtonBase).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(button, null);

    /// <summary>What stands over each page, and the ways back.</summary>
    private static void Ways(MainWindow window, FakeComputer computer)
    {
        var (desk, session) = (window.Desk!, window.Session);
        Click(window.NavTools);
        var services = Tool(window, "Services");
        Wait(Went(services.Ready));
        Click(window.NavOverview);
        Pump(50);
        Check("another page is shown as it is", window.Overview.IsVisible && window.Front is null && !services.IsVisible && !services.IsClosed);
        Click(window.NavTools);
        Pump(50);
        Check("a page is found again as it was left", window.Front == services && services.IsVisible && !window.Tools.IsVisible);
        Press(session.Files);
        var files = desk.Tools.Single(t => t.Tool.Id == "Files");
        Check("a button of the bar opens over what is there", window.Front == files && files.IsVisible && !services.IsVisible);
        Press(session.Files);
        Check("and brings it back instead of opening it twice", window.Front == files && desk.Tools.Count() == 2);
        window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.BrowserBack) { RoutedEvent = Keyboard.KeyDownEvent });
        Check("the key for back leads to what was there before", files.IsClosed && window.Front == services && services.IsVisible);
        window.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.XButton1) { RoutedEvent = Mouse.PreviewMouseDownEvent });
        Check("so does the mouse button for back", services.IsClosed && window.Front is null && window.Tools.IsVisible);
        window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.BrowserBack) { RoutedEvent = Keyboard.KeyDownEvent });
        Check("nothing happens where there is no way back", window.Tools.IsVisible && window.NavTools.IsChecked == true);
        Tool(window, "Services");
        Press(session.Files);
        Pump(50);
        Click(window.NavTools);
        Check("a click on the page that is shown leads back to its beginning", window.Front is null && window.Tools.IsVisible && desk.Panes.Count == 0);

        // Something that goes on is not cut short by a look at something else.
        window.Navigate(AppPage.Overview);
        var shell = Terminal(window, session.PowerShell);
        Until(() => shell.IsOpen, 5);
        var (terminal, opened) = (computer.Terminals[^1], computer.Terminals.Count);
        Press(shell.Bar.Back);
        Pump(50);
        Check("an open command line goes on out of sight, which a light on its button says", !shell.IsVisible && shell is { IsClosed: false, IsLive: true } && !terminal.Closed && window.Overview.IsVisible && session.PowerShellLight.IsVisible && !session.CommandPromptLight.IsVisible);
        Shot(window, folder, "acik-oturum-isigi");
        window.Navigate(AppPage.Tools);
        Check("its button brings the same one back, over any page", Terminal(window, session.PowerShell) == shell && shell.IsVisible && computer.Terminals.Count == opened);
        window.Navigate(AppPage.Overview);
        Check("it stands in one place only", window.Front is null && window.Overview.IsVisible);
        window.Navigate(AppPage.Tools);
        Type(shell.View, "exit");
        Until(() => shell.IsClosed, 5);
        Pump(50);
        Check("the light goes out with it", window.Front is null && window.Tools.IsVisible && !session.PowerShellLight.IsVisible);
    }

    /// <summary>Windows shows Remote Assistance in its own window only; and the way from each window to Windows' own.</summary>
    private static void Assistance(MainWindow window, FakeComputer computer)
    {
        computer.Opened.Clear();
        Press(Named(window.Tools.Tiles, "Open_RemoteAssistance"));
        Pump(100);
        Check("Remote Assistance opens Windows' own window", computer.Opened.SequenceEqual([HandoffKind.RemoteAssistance]) && window.Tools.Note.Text.EndsWith(App.Text("ClientStarted")));
        foreach (var tool in Toolbox.TargetTools.Where(t => t.Views.Length > 0 && t.Console is not null))
        {
            var opened = Tool(window, tool.Id);
            computer.Opened.Clear();
            Press(opened.Native!);
            Pump(100);
            Check("Windows' own window is one press away: " + tool.Id, computer.Opened.SequenceEqual([tool.Console!.Value]) && opened.Bar.Note.Text.EndsWith(App.Text(tool.Id == "Registry" ? "RegistryReady" : "ClientStarted")));
            if (tool.Id == "Services")
            {
                computer.Later!("too late");
                Check("it is said why that window has closed", opened.Bar.Note.Text.EndsWith(": too late") && App.Log.Entries[^1].Outcome == "too late");
                computer.Fail = RemoteComputer.Failure(5, "", "");
                Press(opened.Native!);
                Pump(100);
                Check("a refusal is explained in the window", opened.Bar.Note.Text.Contains(App.Text("SignInDenied")));
                computer.Fail = null;
            }
            opened.Close();
        }
    }

    private static readonly Dictionary<TargetList, RowAction[]> offered = [];
    private static RowAction Act(TargetList list, string key) => (offered.TryGetValue(list, out var actions) ? actions : offered[list] = [.. RowActions.For(list)]).Single(a => a.Key == key);

    /// <summary>What can be done with services, tasks, users and the rest.</summary>
    private static void Actions(MainWindow window, FakeComputer computer)
    {
        var opened = Tool(window, "Services");
        Wait(Went(opened.Ready));
        var panel = (ListPanel)opened.Current!;
        Button Button(string key) => Named(panel.Actions, "Act_" + key);
        void Choose(string name) => panel.Grid.SelectedItem = panel.Grid.Items.Cast<ListRow>().First(r => r.Cells.Contains(name));
        Check("nothing can be done before a service is chosen", panel.Actions.IsVisible && panel.Actions.Children.OfType<Button>().All(b => !b.IsEnabled));
        Choose("Spooler");
        Check("a running service can be stopped but not started", Button("ServiceStop").IsEnabled && Button("ServiceRestart").IsEnabled && !Button("ServiceStart").IsEnabled && Button("ServiceStartMode").IsEnabled);
        Shot(opened, folder, "hizmetler");
        Choose("RemoteRegistry");
        Check("a disabled service can only get another start type", !Button("ServiceStop").IsEnabled && !Button("ServiceStart").IsEnabled && Button("ServiceStartMode").IsEnabled);
        Choose("W32Time");
        Check("a stopped service can be started", Button("ServiceStart").IsEnabled && !Button("ServiceStop").IsEnabled);

        var (asked, answer) = (new List<string>(), (string?)null);
        var ask = panel.AskAction;
        panel.AskAction = (action, _, name, on) => { asked.Add($"{action.Key} {name} {on}"); return answer; };
        void Did(string key, TargetList list, string entered, string name)
        {
            var before = computer.Bodies.Count;
            var row = panel.Grid.SelectedItem as ListRow ?? new([]);
            Wait(Went(panel.ActAsync(Act(list, key))));
            Check($"done on the computer, then read again: {key}", computer.Bodies[before..] is [var done, var again] && done == Act(list, key).Script(row, entered) && again == list.Body &&
                panel.State.Text.StartsWith(App.Text("Act_" + key) + ": " + App.Text("OutcomeDone")) && App.Log.Entries[^2].Title.StartsWith(App.Text("Act_" + key)) && App.Log.Entries[^2].Command.Contains(name) && !panel.Grid.Items.IsEmpty);
        }
        Did("ServiceStart", TargetLists.Services, "", "Windows Time");
        Check("starting is not asked about, and the service stays chosen", asked.Count == 0 && panel.Grid.SelectedItem is ListRow { Cells: [_, "W32Time", ..] });
        Choose("Spooler");
        var sent = computer.Bodies.Count;
        Press(Button("ServiceStop"));
        Pump(200);
        Check("stopping is asked about, and no means no", asked is ["ServiceStop Print Spooler PC-0427"] && computer.Bodies.Count == sent);
        answer = "";
        Did("ServiceStop", TargetLists.Services, "", "Print Spooler");
        Did("ServiceManual", TargetLists.Services, "", "Print Spooler");
        computer.Refused = ("Restart-Service", new("Service 'Print Spooler (Spooler)' cannot be stopped", 1));
        sent = computer.Bodies.Count;
        Wait(Went(panel.ActAsync(Act(TargetLists.Services, "ServiceRestart"))));
        Check("a refusal says what Windows said", computer.Bodies.Count == sent + 1 && panel.State.Text == string.Format(App.Text("ActionFailed"), 1, "Service 'Print Spooler (Spooler)' cannot be stopped") && Button("ServiceRestart").IsEnabled);
        computer.Refused = null;

        // The real question, answered by its buttons.
        panel.AskAction = ask;
        foreach (var (button, sends) in new[] { ("Cancel", 0), ("Accept", 2) })
        {
            Choose("LanmanServer");
            sent = computer.Bodies.Count;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            var pressed = false;
            timer.Tick += (_, _) =>
            {
                if (Application.Current.Windows.OfType<ActionWindow>().FirstOrDefault() is not { } question) return;
                if (pressed) { Check("the question goes after " + button, false); question.Close(); return; }
                pressed = true;
                if (button == "Cancel") Shot(question, folder, "hizmet-durdur");
                Check("the question names service and computer, and warns that the connection hangs on it", question.Question.Text.Contains("Server") && question.Question.Text.Contains(FakeComputer.Name) && question.Warning.IsVisible && !question.Accept.IsDefault);
                ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer((Button)question.FindName(button))).Invoke();
            };
            timer.Start();
            Wait(Went(panel.ActAsync(Act(TargetLists.Services, "ServiceStop"))));
            timer.Stop();
            Check("the question is answered with " + button, pressed && computer.Bodies.Count == sent + sends);
        }
        opened.Close();

        foreach (var (tool, view, list, name, keys) in new (string, string?, TargetList, string, string[])[]
        {
            ("TaskScheduler", null, TargetLists.Tasks, "Yedek al", ["TaskRun", "TaskDisable"]), ("TaskScheduler", null, TargetLists.Tasks, "Backup Scan", ["TaskEnd"]), ("TaskScheduler", null, TargetLists.Tasks, "ProgramDataUpdater", ["TaskEnable"]),
            ("DeviceManager", null, TargetLists.Devices, "Intel(R) Graphics", ["DeviceDisable", "DeviceScan"]), ("Firewall", null, TargetLists.Firewall, "Atölye Kamera", ["RuleDisable"]), ("Firewall", null, TargetLists.Firewall, "Remote Desktop - User Mode (TCP-In)", ["RuleEnable"]),
            ("ComputerManagement", "Shares", TargetLists.Shares, "Tarama", ["ShareRemove"]), ("ComputerManagement", "ShareSessions", TargetLists.ShareSessions, @"ATOLYE\mehmet.kaya", ["SessionClose"]), ("ComputerManagement", "OpenFiles", TargetLists.OpenFiles, @"D:\Tarama\2026-12\fatura-1187.pdf", ["OpenFileClose"]),
            ("LocalUsers", "Users", TargetLists.Users, "kiosk", ["UserDisable", "UserUnlock"]), ("LocalUsers", "Users", TargetLists.Users, "Guest", ["UserEnable"])
        })
        {
            opened = Tool(window, tool);
            Wait(Went(opened.Ready));
            if (view is not null) Wait(Went(opened.Choose(opened.Tool.Views.Single(v => v.List == view))));
            panel = (ListPanel)opened.Current!;
            panel.AskAction = (action, _, _, _) => { asked.Add(action.Key); return ""; };
            foreach (var key in keys)
            {
                Choose(name);
                Did(key, list, "", Act(list, key).ForAll ? FakeComputer.Name : name);
            }
        }
        panel = (ListPanel)Tool(window, "ComputerManagement").Current!;
        Wait(Went(Tool(window, "ComputerManagement").Choose(Tool(window, "ComputerManagement").Tool.Views.Single(v => v.List == "Shares"))));
        panel = (ListPanel)Tool(window, "ComputerManagement").Current!;
        Choose("ADMIN$");
        Check("the shares that Windows needs are not taken away", !Button("ShareRemove").IsEnabled);
        Accounts(window, computer);
        foreach (var one in window.Desk!.Tools.ToArray()) one.Close();
    }

    /// <summary>Passwords and members of groups, which need something typed.</summary>
    private static void Accounts(MainWindow window, FakeComputer computer)
    {
        var opened = Tool(window, "LocalUsers");
        Wait(Went(opened.Choose(opened.Tool.Views[0])));
        var panel = (ListPanel)opened.Current!;
        Shot(opened, folder, "kullanicilar");
        ListRow Row(string name) => panel.Grid.Items.Cast<ListRow>().First(r => r[0] is string own && own == name);
        var password = new ActionWindow(Act(TargetLists.Users, "UserPassword"), Row("kiosk"), "kiosk", FakeComputer.Name) { Owner = Window.GetWindow(opened) };
        password.Show();
        password.First.Password = "Örnek-Şifre 3";
        password.Second.Password = "Örnek-Sifre 3";
        Check("two different passwords are not taken", !password.Accept.IsEnabled && password.Problem.Text == App.Text("PasswordsDiffer"));
        password.Second.Password = "Örnek-Şifre 3";
        Check("the same password twice is", password.Accept.IsEnabled && password.Problem.Text == "" && password.Entered == "Örnek-Şifre 3");
        Shot(password, folder, "parola");
        password.Close();
        // The real way, on this machine, which has no user of this name.
        var (asked, natives) = (computer.Bodies.Count, computer.Natives);
        panel.AskAction = (_, _, _, _) => "Örnek-Şifre 3";
        panel.Grid.SelectedItem = Row("kiosk");
        Wait(Went(panel.ActAsync(Act(TargetLists.Users, "UserPassword"))));
        Console.WriteLine("  password: " + panel.State.Text);
        Check("a password goes to Windows itself, into no script and no record", computer.Natives == natives + 1 && computer.Bodies.Count == asked && panel.State.Text.StartsWith(App.Text("NativeMissing").Split('(')[0]) &&
            !App.Log.Entries.Any(e => (e.Title + e.Command + e.Outcome + e.Output).Contains("Örnek-Şifre")));

        Wait(Went(opened.Choose(opened.Tool.Views[1])));
        panel = (ListPanel)opened.Current!;
        var add = new ActionWindow(Act(TargetLists.Groups, "GroupAdd"), Row("Administrators"), "Administrators", FakeComputer.Name) { Owner = Window.GetWindow(opened) };
        add.Show();
        Check("a member is asked for", add.AccountInput.IsVisible && !add.Accept.IsEnabled);
        add.Account.Text = @" ATOLYE\zeynep.arslan ";
        Check("and taken without the spaces around it", add.Accept.IsEnabled && add.Entered == @"ATOLYE\zeynep.arslan");
        add.Close();
        var remove = new ActionWindow(Act(TargetLists.Groups, "GroupRemove"), Row("Administrators"), "Administrators", FakeComputer.Name) { Owner = Window.GetWindow(opened) };
        remove.Show();
        Check("the members to remove are offered", remove.Choice.Items.Count == 3 && !remove.Accept.IsEnabled);
        remove.Choice.SelectedIndex = 2;
        Check("one of them is chosen", remove.Accept.IsEnabled && remove.Entered == @"ATOLYE\Destek");
        remove.Close();
        foreach (var (key, member) in new[] { ("GroupAdd", @"ATOLYE\zeynep.arslan"), ("GroupRemove", @"ATOLYE\Destek") })
        {
            panel.AskAction = (_, _, _, _) => member;
            panel.Grid.SelectedItem = Row("Administrators");
            asked = computer.Bodies.Count;
            Wait(Went(panel.ActAsync(Act(TargetLists.Groups, key))));
            Check("a group changes: " + key, computer.Bodies[asked].Contains("-LocalGroupMember -SID 'S-1-5-32-544' -Member '" + member + "'") && App.Log.Entries[^2].Command == "Administrators: " + member);
        }
        panel.Grid.SelectedItem = Row("Remote Desktop Users");
        Check("an empty group has nobody to remove", !Named(panel.Actions, "Act_GroupRemove").IsEnabled && Named(panel.Actions, "Act_GroupAdd").IsEnabled);
    }

    /// <summary>The text that a closed combo box shows.</summary>
    private static bool Says(ComboBox box, string text) => Find<TextBlock>(box).Any(t => t.Text == text);

    /// <summary>How many points of a drawing have a color.</summary>
    private static int Colored(FrameworkElement drawn, Func<Color, bool> wanted)
    {
        var bitmap = new RenderTargetBitmap((int)drawn.ActualWidth, (int)drawn.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawn);
        var points = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(points, bitmap.PixelWidth * 4, 0);
        return points.Chunk(4).Count(p => wanted(Color.FromRgb(p[2], p[1], p[0])));
    }

    private static void Events(MainWindow window, FakeComputer computer)
    {
        var opened = Tool(window, "EventViewer");
        Wait(Went(opened.Ready));
        var events = (EventsPanel)opened.Current!;
        var logs = events.Log.Items.Cast<EventLogChoice>().Select(l => l.Name).ToArray();
        Check("the event viewer begins with the problems of the last days", events.List.Read is { Rows.Length: 4 } && computer.Bodies.Any(b => b.Contains("LogName = 'System'; Level = 1, 2, 3") && b.Contains("AddHours(-168)")));
        Check("every log that holds something can be chosen, Windows' own first", logs is ["System", "Application", "Security", "Setup", "Microsoft-Windows-PrintService/Admin", "Microsoft-Windows-TaskScheduler/Maintenance"]);
        Pump(200);
        Check("the filters say what is chosen", Says(events.Kind, App.Text("Events_Problems")) && Says(events.Period, App.Text("EventHours_168")) && Find<TextBlock>(events.Log).Any(t => t.Text.StartsWith(App.Text("EventLog_System"))));
        Shot(opened, folder, "olaylar");
        events.Log.SelectedIndex = 2;
        Wait(Went(events.Reading));
        Check("the security log begins with what was refused", computer.Bodies[^1].Contains("LogName = 'Security'; Keywords = 4503599627370496") && events.List.Read is { Rows: [var refused] } && refused[2] is 4625m);
        Wait(Went(events.Show("Microsoft-Windows-PrintService/Admin", EventKind.All, 0)));
        Check("another log, whole", computer.Bodies[^1] == TargetLists.Events("Microsoft-Windows-PrintService/Admin", EventKind.All, 0).Body && !computer.Bodies[^1].Contains("AddHours"));
        events.List.Grid.SelectedIndex = 0;
        var details = events.List.ShowDetails()!;
        Check("an entry opens with its whole text", details.Values.Any(v => v.Text.Contains("OUTLOOK.EXE, version")));
        details.Close();
        opened.Close();
    }

    /// <summary>The registry of this machine stands for the computer's; everything happens below a key that is made for it.</summary>
    private static void RegistryWindow(MainWindow window, FakeComputer computer)
    {
        const string sample = @"SOFTWARE\Atolye";
        using (var key = Registry.LocalMachine.CreateSubKey(sample + @"\Envanter"))
        {
            key.SetValue("", "Atölye envanteri");
            key.SetValue("Demirbas", "ATL-0427");
            key.SetValue("Kat", 2, RegistryValueKind.DWord);
            key.SetValue("Klasor", @"%ProgramData%\Atolye", RegistryValueKind.ExpandString);
            key.SetValue("Sorumlular", new[] { "ayse.yilmaz", "mehmet.kaya" }, RegistryValueKind.MultiString);
            key.SetValue("Mühür", new byte[] { 1, 10, 255 }, RegistryValueKind.Binary);
            key.SetValue("Toplam", 5_000_000_000L, RegistryValueKind.QWord);
        }
        using (var key = Registry.LocalMachine.CreateSubKey(sample + @"\Yazici")) key.SetValue("Port", "ATL-9100");
        var work = Directory.CreateTempSubdirectory("beradmin-registry").FullName;
        try
        {
            var opened = Tool(window, "Registry");
            Wait(Went(opened.Ready));
            var registry = (RegistryPanel)opened.Current!;
            Check("the registry opens in the app, after its service was started", registry.Path == RegistryPath.Machine && computer.Bodies.Contains(RemoteRegistry.Start) && registry.Address.Text == RegistryPath.Machine);
            Check("the roots are left alone", !registry.NewValue.IsEnabled && !registry.RemoveKey.IsEnabled && !registry.Up.IsEnabled);
            registry.Address.Text = @"HKLM\software\atolye\envanter";
            registry.Address.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(registry.Address)!, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
            Until(() => registry.Path.EndsWith("Envanter"), 10);
            Check("an address can be typed", registry.Path == @"HKEY_LOCAL_MACHINE\SOFTWARE\Atolye\Envanter" && registry.Values.Count == 7 && registry.Tree.SelectedItem is RegistryNode { Name: "Envanter" });
            var rows = registry.Grid.Items.Cast<RegistryRow>().ToDictionary(r => r.Name);
            Check("every type is shown the way administrators know it", rows["Kat"] is { Type: "REG_DWORD", Data: "0x00000002 (2)" } && rows["Toplam"].Data == "0x12a05f200 (5000000000)" && rows["Mühür"].Data == "01 0a ff" &&
                rows["Klasor"] is { Type: "REG_EXPAND_SZ", Data: @"%ProgramData%\Atolye" } && rows["Sorumlular"].Data == "ayse.yilmaz mehmet.kaya" && rows[App.Text("RegistryDefault")].Data == "Atölye envanteri");
            registry.Grid.SelectedItem = registry.Grid.Items.Cast<RegistryRow>().First(r => r.Name == "Demirbas");
            Shot(opened, folder, "kayit-defteri");

            object? Now(string name) { using var key = Registry.LocalMachine.OpenSubKey(sample + @"\Envanter"); return key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames); }
            RegistryValue Value(string name) => registry.Values.First(v => v.Name == name);
            var asked = new List<string>();
            var answer = false;
            registry.Confirm = (_, message) => { asked.Add(message); return answer; };
            Check("a value is changed", Wait(registry.SetAsync(new("Kat", RegistryType.Number, RegistryValue.Parse(RegistryType.Number, "0x10")))) && Now("Kat") is 16 && registry.State.Text.StartsWith(App.Text("RegistryEdit")));
            Check("a value is made", Wait(registry.SetAsync(new("Not", RegistryType.Text, RegistryValue.Parse(RegistryType.Text, "ğüşıöç İ")))) && Now("Not") is "ğüşıöç İ" && registry.Grid.SelectedItem is RegistryRow { Name: "Not" });
            Check("a value is renamed", Wait(registry.RenameAsync(Value("Not"), "Açıklama")) && Now("Not") is null && Now("Açıklama") is "ğüşıöç İ");
            Check("a name that is taken is refused", !Wait(registry.RenameAsync(Value("Açıklama"), "Kat")) && Now("Açıklama") is not null && Now("Kat") is 16);
            Check("deleting is asked about, and no means no", !Wait(registry.RemoveAsync(Value("Açıklama"))) && asked is [var question] && question.Contains("Açıklama") && question.Contains(FakeComputer.Name) && Now("Açıklama") is not null);
            answer = true;
            Check("a value is deleted", Wait(registry.RemoveAsync(Value("Açıklama"))) && Now("Açıklama") is null);
            Check("a key is made and opened", Wait(registry.CreateKeyAsync("Yeni anahtar")) && registry.Path.EndsWith(@"Envanter\Yeni anahtar") && registry.Values.Count == 0 && registry.NewValue.IsEnabled);
            Check("a name with a backslash is refused", !Wait(registry.CreateKeyAsync(@"a\b")) && registry.State.Text == App.Text("RegistryKeyNameInvalid"));
            Press(registry.Up);
            Until(() => registry.Path.EndsWith("Envanter"), 5);
            Check("the key above is one press away", registry.Path.EndsWith("Envanter"));

            var file = Path.Combine(work, "atolye.reg");
            Wait(Went(registry.GoAsync(@"HKEY_LOCAL_MACHINE\SOFTWARE\Atolye")));
            Check("a branch is saved to a file", Wait(registry.ExportAsync(file)) && File.ReadAllText(file).StartsWith("Windows Registry Editor Version 5.00") && registry.State.Text == string.Format(App.Text("RegistryExported"), 4, file));
            Wait(Went(registry.FindAsync("atl-")));
            Check("names and data are searched", registry.Found.Count == 2 && registry.Found.Any(h => h.Path.EndsWith("Yazici") && h.Name == "Port") && registry.HitsNote.Text == string.Format(App.Text("RegistryFound"), 2));
            Wait(Went(registry.FindAsync("yazici")));
            Check("keys are searched as well", registry.Found is [{ Value: null }]);
            Shot(opened, folder, "kayit-defteri-arama");

            Check("a branch is deleted after a question", Wait(registry.RemoveKeyAsync()) && registry.Path == @"HKEY_LOCAL_MACHINE\SOFTWARE" && Registry.LocalMachine.OpenSubKey(sample) is null);
            // Registry Editor itself reads the file back.
            Acceptance.Output("reg.exe", "import", file);
            Check("Registry Editor takes the file, and everything is back", Now("Mühür") is byte[] and [1, 10, 255] && Now("Toplam") is 5_000_000_000L && Now("Sorumlular") is string[] and ["ayse.yilmaz", "mehmet.kaya"] && Now("Klasor") is @"%ProgramData%\Atolye" && Now("") is "Atölye envanteri");
            asked.Clear();
            Wait(Went(registry.GoAsync(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows")));
            Check("what Windows needs is not deleted", !Wait(registry.RemoveKeyAsync()) && asked.Count == 0 && registry.State.Text == string.Format(App.Text("RegistryVital"), registry.Path) && !registry.RemoveKey.IsEnabled);
            Wait(Went(registry.GoAsync(@"HKEY_LOCAL_MACHINE\SOFTWARE\Atolye yok")));
            Check("a key that is not there is named and changes nothing", registry.Path.EndsWith(@"Microsoft\Windows") && registry.State.Text.StartsWith(@"HKEY_LOCAL_MACHINE\SOFTWARE\Atolye yok: "));
            registry.Address.Text = "SOFTWARE";
            registry.Address.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(registry.Address)!, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
            Pump(100);
            Check("an address without a root is refused", registry.State.Text == App.Text("RegistryAddressInvalid"));
            Check("the record names what was done with the registry", new[] { "RegistryEdit", "FilesRename", "RegistryRemoveValue", "RegistryNewKey", "RegistryExport", "RegistryRemoveKey" }
                .All(k => App.Log.Entries.Any(e => e.Title == Titles.On(App.Text("Tool_Registry") + ": " + App.Text(k), computer))));

            var number = new ValueWindow(@"HKEY_LOCAL_MACHINE\SOFTWARE\Atolye", new("Kat", RegistryType.Number, [16, 0, 0, 0])) { Owner = Window.GetWindow(opened) };
            number.Show();
            Check("a number is offered as people write it", number.Data.Text == "16" && number.Accept.IsEnabled);
            number.Data.Text = "on altı";
            Check("what is no number is refused", !number.Accept.IsEnabled && number.Entered is null);
            number.Data.Text = "0xff";
            Check("a hexadecimal number is taken", number.Entered is { Name: "Kat", Data: [255, 0, 0, 0] });
            Check("the kind of a value is named as Windows does", Says(number.Type, "REG_DWORD"));
            Shot(number, folder, "kayit-degeri");
            number.Close();
            opened.Close();
        }
        finally
        {
            Registry.LocalMachine.DeleteSubKeyTree(sample, false);
            Directory.Delete(work, true);
        }
    }

    // ----- Command windows and Remote Desktop.

    /// <summary>Types into a command window as a keyboard does.</summary>
    internal static void Type(TerminalView view, string line)
    {
        view.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, view, line)) { RoutedEvent = TextCompositionManager.TextInputEvent });
        Hit(view, Key.Enter);
    }

    private static void Hit(TerminalView view, Key key) =>
        view.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(view)!, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });

    /// <summary>Presses PowerShell or CMD and hands over what stands in front then.</summary>
    internal static TerminalPane Terminal(MainWindow window, Button button)
    {
        Press(button);
        return (TerminalPane)window.Front!;
    }

    private static void Terminals(MainWindow window, FakeComputer computer)
    {
        var (desk, session) = (window.Desk!, window.Session);
        var shell = Terminal(window, session.PowerShell);
        Until(() => shell.IsOpen, 5);
        var terminal = computer.Terminals[^1];
        Pump(300);
        Check("PowerShell opens in the main window", shell is { IsVisible: true, IsLive: true, Own: null, Where: PanePlace.Page } && shell.Bar.Heading.Text == "PowerShell" && shell.Bar.Back.IsVisible && shell.Bar.Light.IsVisible && !window.Overview.IsVisible &&
            computer.Opened.Count == 0 && shell.View.Screen.Text().EndsWith("[PC-0427]: PS C:\\>"));
        Check("the command line has the size of its place", (shell.View.Screen.Columns, shell.View.Screen.Rows) == terminal.Size && terminal.Size == shell.View.Fits(shell.View.RenderSize) && terminal.Size.Columns > 70 && terminal.Size.Rows > 20);
        Type(shell.View, "Get-Service Spooler");
        Type(shell.View, "bozuk");
        Pump(300);
        Check("what is typed goes there and the answer is shown", terminal.Typed == "Get-Service Spooler\rbozuk\r" && shell.View.Screen.Text().Contains("Running  Spooler            Print Spooler"));
        Check("an error is red and a heading is green", Colored(shell.View, c => c is { R: > 150, G: < 100, B: < 100 }) > 50 && Colored(shell.View, c => c is { R: < 100, G: > 120, B: < 100 }) > 50);
        Shot(shell, folder, "powershell");
        shell.View.Paste("hostname\n");
        Pump(200);
        Check("text can be pasted", terminal.Typed.EndsWith("hostname\r") && shell.View.Screen.Text().Split(Environment.NewLine).Contains(FakeComputer.Name));
        shell.View.Paste("a\x1b[Ab");
        Check("nothing pasted can pass for a key", terminal.Typed.EndsWith("a[Ab"));
        // As narrow as it gets, for on a small screen the window is not much wider than that to begin with.
        var (wide, width) = (terminal.Size.Columns, window.Width);
        window.Width = window.MinWidth;
        Pump(300);
        Check("a new size reaches the command line", (shell.View.Screen.Columns, shell.View.Screen.Rows) == terminal.Size && terminal.Size == shell.View.Fits(shell.View.RenderSize) && terminal.Size.Columns < wide - 4);
        window.Width = width;
        Pump(300);

        var prompt = Terminal(window, session.CommandPrompt);
        Until(() => prompt.IsOpen, 5);
        Check("CMD opens over it, and both go on", prompt is { IsVisible: true, IsLive: true } && prompt.Bar.Heading.Text == "CMD" && shell is { IsVisible: false, IsLive: true } && computer.Terminals.Count == 2 && session.PowerShellLight.IsVisible && session.CommandPromptLight.IsVisible);
        terminal = computer.Terminals[^1];
        terminal.End(64);
        Until(() => !prompt.IsLive, 5);
        Pump(200);
        Check("a session that breaks says why and can be opened again", prompt.IsVisible && prompt.Bar.Note.Text.Contains("64") && !prompt.View.Accepts && !session.CommandPromptLight.IsVisible && Find<Button>(prompt.Bar).Any(b => b.IsVisible && b.Content as string == App.Text("TerminalAgain")));
        Shot(prompt, folder, "cmd-kapandi");
        Press(Find<Button>(prompt.Bar).First(b => b.Content as string == App.Text("TerminalAgain")));
        Until(() => prompt.IsOpen, 5);
        Check("opened again", prompt.IsLive && computer.Terminals.Count == 3);
        computer.Terminals[^1].End(1072);
        Until(() => computer.Terminals.Count == 4, 10);
        Check("what PsExec does to itself is tried once more by itself", computer.Terminals.Count == 4);
        Until(() => prompt.IsOpen, 5);
        Type(prompt.View, "exit");
        Until(() => prompt.IsClosed, 5);
        Pump(50);
        Check("exit closes it and leads back", prompt.IsClosed && window.Front == shell && shell.IsVisible && App.Log.Entries[^1].Outcome == App.Text("TerminalEnded"));
        computer.Opened.Clear();
        Press(Find<Button>(shell.Bar).First(b => b.Content as string == App.Text("OpenNative")));
        Pump(200);
        Check("Windows' own console is one press away", computer.Opened.SequenceEqual([HandoffKind.PowerShell]));
        computer.Opened.Clear();

        // Taken out, the session is the same one, with all that it has shown.
        (terminal, var text) = (computer.Terminals[0], shell.View.Screen.Text());
        Press(shell.Bar.Move);
        Pump(300);
        Check("a command line can be taken out while it is open", shell is { IsVisible: true, IsLive: true, Where: PanePlace.Window, Own: { IsVisible: true, Owner: null, ShowInTaskbar: true } own } && own.Title == "PowerShell · " + FakeComputer.Name && shell.Bar.Details.Text.Contains("Atölye yönetici") &&
            !terminal.Closed && computer.Terminals.Count == 4 && shell.View.Screen.Text().Contains("Print Spooler") && text.Contains("Print Spooler") && window.Front is null && window.Overview.IsVisible && !session.PowerShellLight.IsVisible);
        Check("and takes the size of its window", (shell.View.Screen.Columns, shell.View.Screen.Rows) == terminal.Size);
        Shot(shell, folder, "powershell-ayri-pencere");
        shell.View.Paste("hostname\n");
        Pump(200);
        Check("typing goes on in it", terminal.Typed.EndsWith("hostname\r"));
        var second = Terminal(window, session.PowerShell);
        Until(() => second.IsOpen, 5);
        Check("the button opens another one in the main window then", second != shell && second is { IsVisible: true, Own: null } && computer.Terminals.Count == 5 && Desk.Live.Length == 2);
        Type(second.View, "exit");
        Until(() => second.IsClosed, 5);

        computer.Fail = RemoteComputer.Failure(5, "", "");
        var refused = Terminal(window, session.PowerShell);
        Pump(300);
        Check("a refusal is explained in place", refused is { IsVisible: true, IsLive: false } && refused.Bar.Note.Text.Contains(App.Text("SignInDenied")));
        computer.Fail = null;
        Press(refused.Bar.Back);
        Check("going back closes what does not run", refused.IsClosed && window.Front is null && window.Overview.IsVisible);

        Press(shell.Bar.Move);
        Pump(100);
        Check("the command line can be put back", shell is { IsVisible: true, IsLive: true, Own: null } && window.Front == shell && !terminal.Closed && session.PowerShellLight.IsVisible);
        var question = "";
        window.Confirm = message => { question = message; return false; };
        window.Close();
        Pump(200);
        Check("BerAdmin does not close over an open command line without asking", window.IsVisible && question.Contains(shell.Title) && shell.IsLive);
        question = "";
        Press(session.Close);
        Pump(200);
        Check("it does not disconnect without asking either", question.Contains(shell.Title) && shell.IsLive && window.Desk == desk && !computer.Disposed);
        window.Confirm = _ => true;
        shell.Close();
        Pump(200);
        Check("closing it ends the session", terminal.Closed && Desk.Live.Length == 0 && window.Front is null && window.Overview.IsVisible);
    }

    /// <summary>Windows' Remote Desktop control inside the app. Nobody lets it in here, so it has to say so.</summary>
    private static void Desktops(MainWindow window)
    {
        // A name that nobody has, so that no question comes up before the answer does.
        using (var nobody = new FakeComputer { Endpoint = new("yok.atolye.example", IPAddress.Loopback) })
        {
            window.Open(nobody);
            Press(window.Session.Rdp);
            var opened = (RemoteDesktopPane)window.Front!;
            Until(() => opened.Control is not null || opened.Said != App.Text("RdpOpening") && opened.Said.Length > 0, 10);
            Pump(300);
            Console.WriteLine($"  Remote Desktop: {opened.Said}; control {(opened.Control is { } control ? RemoteDesktopControl.Version() + ", speaks: " + control.Listens : "none")}");
            Check("Remote Desktop opens in the main window", opened is { IsVisible: true, Own: null } && opened.Bar.Heading.Text == App.Text("RdpClient") && nobody.SignIns == 1 && !opened.Said.StartsWith(App.Text("RdpNoControl").Split('(')[0]));
            Until(() => !opened.IsLive, 60);
            Console.WriteLine("  Remote Desktop ends: " + opened.Said);
            Check("a connection that fails says why", !opened.IsLive && opened.IsVisible && opened.Said.StartsWith(App.Text("RdpClosed").Split('(')[0]) && opened.Said.Length > App.Text("RdpClosed").Length);
            Shot(opened, folder, "uzak-masaustu-kapandi");
            Press(opened.Bar.Back);
            Check("going back closes it", opened.IsClosed && window.Overview.IsVisible);
            window.Leave();
        }

        // An address where nobody answers keeps it waiting, long enough to look at what a move does to it.
        using var asked = new Acceptance.Questions();
        using (var silent = new FakeComputer { Endpoint = new("10.255.255.1", IPAddress.Parse("10.255.255.1")) })
        {
            window.Open(silent);
            Press(window.Session.Rdp);
            var opened = (RemoteDesktopPane)window.Front!;
            Until(() => opened.IsLive, 10);
            Pump(500);
            var (control, handle) = (opened.Control, opened.Control?.Handle ?? 0);
            bool Same() => opened.IsLive && opened.Control == control && control is { IsDisposed: false } && control.Handle == handle && silent.SignIns == 1;
            nint Around() => GetAncestor(handle, 2 /* GA_ROOT */);
            Check("it is on its way in the main window", Same() && Around() == new System.Windows.Interop.WindowInteropHelper(window).Handle && window.Session.RdpLight.IsVisible);
            Press(opened.Bar.Back);
            Pump(300);
            Check("going back lets it go on out of sight", Same() && !opened.IsVisible && window.Overview.IsVisible && window.Session.RdpLight.IsVisible);
            Press(window.Session.Rdp);
            Pump(300);
            Check("the button brings it back", Same() && window.Front == opened && opened.IsVisible);
            Press(opened.Bar.Move);
            Pump(500);
            Check("taken out, it is the same connection in another window", Same() && opened.Own is { IsVisible: true } own && Around() == new System.Windows.Interop.WindowInteropHelper(own).Handle && window.Front is null);
            Press(opened.Bar.Move);
            Pump(500);
            Check("and so it is back in the main window", Same() && opened.Own is null && window.Front == opened && Around() == new System.Windows.Interop.WindowInteropHelper(window).Handle);
            opened.Close();
            window.Leave();
        }

        // This computer, with an account that it does not know. What Windows asks on the way is answered with no.
        using var here = new FakeComputer { Endpoint = new("127.0.0.1", IPAddress.Loopback) };
        using var other = new Desk(here);
        var refused = other.OpenDesktop()!;
        Until(() => refused.IsLive, 10);
        Until(() => !refused.IsLive, 90);
        Console.WriteLine($"  Remote Desktop with a wrong account: {refused.Said}; asked: {asked.Said}");
        Check("BerAdmin goes on after a question of Windows is answered with no", !refused.IsLive);
        refused.Close();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetAncestor(nint window, uint which);
}
