// This computer as a chosen account, for somebody who is no administrator here and may not start PowerShell. Runs as that
// user on a real desktop; tests/Test-ThisComputer.ps1 makes the users and the rules.
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using BerAdmin.Core;
using BerAdmin.Desktop;
using BerAdmin.Desktop.Views;
using Microsoft.Win32.SafeHandles;

internal static class OwnComputer
{
    private const string Closed = @"C:\beradmin-closed";
    private static string Machine => Environment.MachineName;

    /// <param name="what">"all"; "start" for nothing but the way to the account; "prompt" for a Windows that really asks.</param>
    internal static void Run(Action<string, bool> check, string what, string passwordFile)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") throw new InvalidOperationException("Disposable CI machines only.");
        Environment.SetEnvironmentVariable("PSModulePath", null);
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var app = new App();
        app.InitializeComponent();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        app.DispatcherUnhandledException += (_, e) => { check("no unhandled error: " + e.Exception, false); e.Handled = true; };
        App.SetLanguage(true);
        var password = File.ReadAllText(passwordFile).Trim();
        using (var me = WindowsIdentity.GetCurrent())
        {
            var rights = new WindowsPrincipal(me);
            Console.WriteLine($"  {me.Name} in {AppContext.BaseDirectory}, temporary files in {Path.GetTempPath()}");
            check("whoever sits here is no administrator", !rights.IsInRole(WindowsBuiltInRole.Administrator) && !rights.IsInRole(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null)));
        }

        string Try(string user, string secret, Action<AccountComputer>? use = null)
        {
            var clock = Stopwatch.StartNew();
            var steps = new List<string>();
            var outcome = "connected";
            try
            {
                using var computer = Task.Run(() => AccountComputer.ConnectAsync(Separate.Account(user, secret), a => System.Text.Encoding.UTF8.GetString(a.Secret), IntPtr.Zero, s => steps.Add($"{s} {clock.Elapsed.TotalSeconds:N1}"), CancellationToken.None)).GetAwaiter().GetResult();
                Console.WriteLine($"  open after {clock.Elapsed.TotalSeconds:N1} s: {computer.Snapshot.ComputerName}: {computer.Snapshot.Windows}, administrator: {computer.IsAdministrator}");
                use?.Invoke(computer);
            }
            catch (Exception e) when (e is RemoteFailure or InventoryNameException or TimeoutException)
            {
                outcome = e is RemoteFailure failure ? failure.Key : e.GetType().Name;
                Console.WriteLine("  " + ConnectedComputerExtensions.Explain(e));
            }
            Console.WriteLine($"  as {user}: {outcome}, {clock.Elapsed.TotalSeconds:N1} s; {string.Join(", ", steps)}");
            return outcome;
        }
        bool Gone() => Acceptance.Until(20, () => Acceptance.Ids("BerAdmin.Desktop").Count == 0);

        if (what == "prompt")
        {
            Prompt(check, password);
            return;
        }
        check("the account works on this computer", Try("remoteadmin", password, computer =>
        {
            check("with all its rights", computer.IsAdministrator && computer.OffersSystem);
            Separate.Identity(check, computer, Machine);
        }) == "connected");
        check("nothing of it stays behind", Gone());
        if (what == "start") return;

        var refused = 0;
        try { Process.Start(new ProcessStartInfo(CommandRunner.ProgramPath("powershell.exe"), "-NoProfile -Command exit") { UseShellExecute = false })!.Dispose(); }
        catch (System.ComponentModel.Win32Exception e) { refused = LocalPolicy.Refuses(e) ? e.NativeErrorCode : -1; }
        check("PowerShell is forbidden to whoever sits here", refused > 0);
        check("a wrong password is named", Try("remoteadmin", "wrong") == "HereWrong");
        check("an unknown user is named", Try("nobody-here", password) == "HereWrong");
        check("a disabled account is named", Try("remotedisabled", password) == "SignInDisabled");
        check("an account without administrator rights works with those it has", Try("remoteuser", password, computer =>
        {
            check("and says so", !computer.IsAdministrator && !computer.OffersSystem && Titles.Details(computer) == string.Format(App.Text("SessionHereLimited"), "remoteuser"));
            Acceptance.Line(check, computer, HandoffKind.CommandPrompt, "echo %COMPUTERNAME%/%USERNAME%", Machine + "/remoteuser", "CMD as an ordinary account");
            // The rules forbid PowerShell to everybody who is no administrator, and that goes for this account too.
            var (exit, _, failure) = Scripts.Run(computer, "'x'");
            check($"a script says that this account may not start PowerShell: {failure}", exit is null && failure.Contains("powershell.exe") && failure.Contains(refused.ToString()));
        }) == "connected");
        check("nothing of these stays behind", Gone());

        check("the account reads everything", Try("remoteadmin", password, computer => Separate.Reading(check, computer, Machine)) == "connected");
        check("the account ends programs of others", Try("remoteadmin", password, computer => Separate.Ending(check, computer)) == "connected");
        check("the account works with files, the registry and passwords", Try("remoteadmin", password, computer => { Files(check, computer); Native(check, computer); }) == "connected");
        check("the account has its command lines", Try("remoteadmin", password, computer =>
        {
            Acceptance.Line(check, computer, HandoffKind.PowerShell, "[Environment]::MachineName + '/' + [Environment]::UserName", Machine + "/remoteadmin", "PowerShell as the chosen account");
            Acceptance.Line(check, computer, HandoffKind.PowerShell, "$env:USERNAME + '/' + (Split-Path $env:USERPROFILE -Leaf) + '/' + (Test-Path $env:TEMP)", "remoteadmin/remoteadmin/True", "its own folders");
            Acceptance.Line(check, computer, HandoffKind.CommandPrompt, "echo %COMPUTERNAME%/%USERNAME%", Machine + "/remoteadmin", "CMD as the chosen account");
            Acceptance.Line(check, computer, HandoffKind.CommandPrompt, "net session >nul 2>&1 && echo full-%ERRORLEVEL%", "full-0", "CMD with all rights");
            Windows(check, computer);
        }) == "connected");
        check("scripts run as the account", Try("remoteadmin", password, computer => Scripts.Work(check, computer, Machine + "/remoteadmin")) == "connected");
        check("the account changes settings", Try("remoteadmin", password, computer => Separate.Changing(check, computer)) == "connected");
        check("nothing stays behind at the end", Gone() && Directory.GetFiles(Environment.ExpandEnvironmentVariables(@"%SystemRoot%\Temp"), "BerAdmin-*").Length == 0);
        ThroughTheWindow(check, password);
        app.Shutdown();
    }

    /// <summary>Windows asks, and nobody says yes. The prompt has a desktop of its own, which no program reaches.</summary>
    private static void Prompt(Action<string, bool> check, string password)
    {
        async Task<string> Ask(CancellationToken cancellation, Action asked)
        {
            try
            {
                using var _ = await AccountComputer.ConnectAsync(Separate.Account("remoteadmin", password), a => System.Text.Encoding.UTF8.GetString(a.Secret), IntPtr.Zero, s => { if (s == "StepConsent") asked(); }, cancellation);
                return "connected";
            }
            catch (RemoteFailure e) { return e.Key; }
            catch (OperationCanceledException) { return "cancelled"; }
        }
        foreach (var wait in new[] { true, false })
        {
            using var stop = new CancellationTokenSource();
            var asked = new TaskCompletionSource();
            var clock = Stopwatch.StartNew();
            var answer = Task.Run(() => Ask(stop.Token, () => asked.TrySetResult()));
            Task.WaitAny(asked.Task, answer);
            var shown = Acceptance.Until(20, () => Acceptance.Ids("consent").Count > 0 || answer.IsCompleted) && Acceptance.Ids("consent").Count > 0;
            check("Windows asks", shown && !answer.IsCompleted);
            if (wait)
            {
                Task.WaitAny(answer, Task.Delay(TimeSpan.FromMinutes(4)));
                Console.WriteLine($"  without an answer: {(answer.IsCompleted ? answer.Result : "still waiting")} after {clock.Elapsed.TotalSeconds:N0} s");
                check("no answer is a no", answer.IsCompleted && answer.Result == "HereDeclined");
            }
            stop.Cancel();
            var ended = answer.Wait(TimeSpan.FromSeconds(10));
            if (!wait) check("giving up while Windows asks works", ended && answer.Result == "cancelled");
            // Windows leaves its own prompt open when nobody waits for the answer any more. It closes by itself.
            check("nothing of BerAdmin stays behind", Acceptance.Until(20, () => Acceptance.Ids("BerAdmin.Desktop").Count == 0));
        }
    }

    /// <summary>A folder that is open to administrators alone.</summary>
    private static void Files(Action<string, bool> check, AccountComputer computer)
    {
        T There<T>(Func<IFiles, T> work) => Task.Run(() => computer.FilesAsync(work, CancellationToken.None)).GetAwaiter().GetResult();
        var open = true;
        try { FileWork.List(Closed); } catch (UnauthorizedAccessException) { open = false; }
        var seen = There(there => there.List(Closed));
        Console.WriteLine($"  closed here: {!open}; there: {string.Join(", ", seen.Select(s => s.Name))}");
        check("the account opens a folder that is closed here", !open && seen is [{ Name: "kapalı.txt" }]);
        var mine = Directory.CreateTempSubdirectory("beradmin").FullName;
        var file = Path.Combine(mine, "gönderilen.bin");
        File.WriteAllBytes(file, Enumerable.Range(0, 2_500_000).Select(i => (byte)(i * 11 >> 2)).ToArray());
        var back = Directory.CreateDirectory(Path.Combine(mine, "back")).FullName;
        There(there => { there.Create(Path.Combine(Closed, "yeni")); return FileWork.Copy([file], Path.Combine(Closed, "yeni"), null, CancellationToken.None, there: there); });
        There(there => FileWork.Copy([Path.Combine(Closed, "yeni", "gönderilen.bin")], back, null, CancellationToken.None, here: there));
        check("a file goes there and comes back unchanged", File.ReadAllBytes(Path.Combine(back, "gönderilen.bin")).SequenceEqual(File.ReadAllBytes(file)));
        There(there => { there.Delete(Path.Combine(Closed, "yeni"), CancellationToken.None); return 0; });
        check("it can be deleted there", There(there => there.List(Closed)).Length == 1);
        var failure = "";
        try { There(there => there.List(@"C:\no such folder")); } catch (RemoteFailure e) { failure = e.Key; }
        check("a folder that is not there is named", failure == "FileMissing");
        Directory.Delete(mine, true);
    }

    private static void Native(Action<string, bool> check, AccountComputer computer)
    {
        T There<T>(Func<INative, T> work) => Task.Run(() => computer.NativeAsync(work, CancellationToken.None)).GetAwaiter().GetResult();
        const string place = @"HKEY_LOCAL_MACHINE\SOFTWARE\BerAdmin check";
        var refused = 0;
        try { RegistryWork.CreateKey(null, place); } catch (System.ComponentModel.Win32Exception e) { refused = e.NativeErrorCode; }
        There(there => { there.CreateKey(place); there.Set(place, new("Ad", RegistryType.Text, RegistryValue.Parse(RegistryType.Text, "ğüşıöç İ"))); return true; });
        check("the account writes where nobody else here may", refused == 5 && RegistryWork.Level(null, place, CancellationToken.None).Values is [{ Name: "Ad", Display: "ğüşıöç İ" }]);
        var clock = Stopwatch.StartNew();
        var keys = new List<RegistryKeyContent>();
        var closed = There(there => there.Branch(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services", keys.Add, CancellationToken.None));
        Console.WriteLine($"  a branch of {keys.Count} keys, {closed} closed, {clock.Elapsed.TotalSeconds:N1} s");
        check("a whole branch comes over", keys.Count > 1000 && keys[0].Path.EndsWith("Services"));
        There(there => { there.RemoveKey(place); return true; });
        check("and takes it away again", !There(there => there.Exists(place)));
        There(there => { there.SetPassword("remoteuser", Separate.NewPassword); return true; });
        var signsIn = LogonUser("remoteuser", ".", Separate.NewPassword, 3, 0, out var token);
        token.Dispose();
        check("the account sets a password", signsIn);
        var failure = "";
        try { There(there => { there.SetPassword("nobody-here", Separate.NewPassword); return true; }); } catch (RemoteFailure e) { failure = e.Key; }
        check("a user that is not there is named", failure == "NativeMissing");
    }

    /// <summary>Windows' own windows, opened as the account on the desktop of whoever sits here.</summary>
    private static void Windows(Action<string, bool> check, AccountComputer computer)
    {
        foreach (var (name, program, open) in new (string, string, Func<Task>)[]
        {
            ("services", "mmc", () => computer.OpenAsync(Toolbox.Tools.First(t => t.Id == "Services"), CancellationToken.None)),
            ("the registry editor", "regedit", () => computer.OpenAsync(Toolbox.Tools.First(t => t.Id == "Registry"), CancellationToken.None)),
            ("CMD", "cmd", () => computer.OpenAsync(HandoffKind.CommandPrompt, _ => { }, CancellationToken.None)),
            ("PowerShell", "powershell", () => computer.OpenAsync(HandoffKind.PowerShell, _ => { }, CancellationToken.None))
        })
        {
            var (before, shown) = (Acceptance.Ids(program), Visible());
            Task.Run(open).GetAwaiter().GetResult();
            var fresh = "";
            var appeared = Acceptance.Until(60, () => Acceptance.Newest(program, before) != 0 && (fresh = string.Join(" | ", Visible().Except(shown).Select(Title))).Length > 0);
            var id = Acceptance.Newest(program, before);
            var owner = Separate.Ask(computer, $"$p = Get-CimInstance Win32_Process | Where-Object ProcessId -eq {id}; (Invoke-CimMethod -InputObject $p -MethodName GetOwner).User").Text;
            Console.WriteLine($"  {name}: {program} {id} of {owner}, windows: {fresh}");
            check($"{name} opens in a window of Windows as the account", appeared && owner == "remoteadmin");
            Separate.Ask(computer, $"Stop-Process -Id {id} -Force");
        }
    }

    /// <summary>The way people go: choose the account, press the button.</summary>
    private static void ThroughTheWindow(Action<string, bool> check, string password)
    {
        const string name = "Test yönetici";
        App.Accounts = new(Path.Combine(Directory.CreateTempSubdirectory("beradmin").FullName, "accounts.dat"), new WindowsProtector());
        var window = new MainWindow { Width = 1280, Height = 900, Left = 0, Top = 0 };
        window.Show();
        var (page, accounts, session) = (window.TargetPage, window.AccountsPage, window.Session);
        Program.Press(page.AddAccount);
        Program.Pump(300);
        (accounts.AccountName.Text, accounts.User.Text, accounts.Password.Password) = (name, Machine + @"\remoteadmin", password);
        Program.Press(accounts.Save);
        Program.Pump(300);
        check("the account is offered", page.Account.SelectedItem is AccountChoice { Name: name });
        var said = new List<string>();
        var clock = Stopwatch.StartNew();
        Program.Press(page.Local);
        Program.Until(() => { if (said.LastOrDefault() != page.Result.Text) said.Add(page.Result.Text); return page.Local.IsEnabled; }, 120);
        Console.WriteLine($"  {clock.Elapsed.TotalSeconds:N1} s: {string.Join(" / ", said)}");
        check("the button opens this computer with the account", window.Workspace.IsVisible && window.Desk?.Computer is AccountComputer { IsAdministrator: true } && session.Computer.Text == Machine && session.Details.Text == string.Format(App.Text("SessionHere"), name));
        check("PowerShell, CMD and files are offered", session.PowerShell.IsVisible && session.CommandPrompt.IsVisible && session.Files.IsVisible && !session.Rdp.IsVisible);
        if (!window.Workspace.IsVisible) return;
        Shot(window, "bu-bilgisayar");
        foreach (var (button, line) in new[] { (session.PowerShell, "[Environment]::MachineName + '/' + [Environment]::UserName"), (session.CommandPrompt, "echo %COMPUTERNAME%/%USERNAME%") })
        {
            var shell = Program.Terminal(window, button);
            Program.Until(() => shell.IsOpen && shell.View.Screen.Text().TrimEnd().EndsWith('>') || shell.Session is { IsCompleted: true }, 60);
            Program.Type(shell.View, line);
            Program.Until(() => shell.View.Screen.Text().Contains(Machine + "/remoteadmin", StringComparison.OrdinalIgnoreCase), 30);
            Console.WriteLine(string.Join(Environment.NewLine, shell.View.Screen.Text().Split(Environment.NewLine).Select(l => "    | " + l)));
            check(button.Name + " works in the main window as the account", shell.IsLive && shell.View.Screen.Text().Contains(Machine + "/remoteadmin", StringComparison.OrdinalIgnoreCase));
            Shot(window, "bu-bilgisayar-" + button.Name.ToLowerInvariant());
            shell.Close();
        }
        window.Navigate(AppPage.Tools);
        Program.Pump(300);
        foreach (var tool in new[] { "Services", "ProgramsAndFeatures", "TaskManager", "EventViewer", "LocalUsers", "Registry", "Files" })
        {
            var opened = Program.Tool(window, tool);
            Program.Until(() => opened.Ready.IsCompleted, 120);
            Program.Pump(500);
            var text = opened.Current switch
            {
                ListPanel list => list.Read is { Rows.Length: > 0 } ? "" : list.State.Text,
                EventsPanel events => events.List.Read is { Rows.Length: > 0 } ? "" : events.List.State.Text,
                RegistryPanel registry => registry.Path == RegistryPath.Machine ? "" : registry.State.Text,
                FilesPanel files => files.Grid.Items.Count > 0 ? "" : files.State.Text,
                _ => "nothing"
            };
            check($"{tool} works in the main window as the account {text}", opened.Ready.IsCompletedSuccessfully && text == "");
            if (opened.Current is RegistryPanel hive)
            {
                var own = RegistryPath.Join(RegistryPath.Users, ((AccountComputer)window.Desk!.Computer).AccountId);
                hive.Address.Text = @"HKCU\Environment";
                hive.Address.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(hive.Address)!, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
                Program.Until(() => hive.Path.EndsWith("Environment"), 20);
                Console.WriteLine($"  HKCU: {hive.Path}, {hive.Values.Count} values {hive.State.Text}");
                using var me = WindowsIdentity.GetCurrent();
                check("the branch of the current user is the account's", hive.Path == own + @"\Environment" && !own.EndsWith(me.User!.Value) && hive.Values.Count > 0);
            }
            opened.Close();
        }
        var command = Program.Command(window, "DismCheck");
        Program.Until(() => command.Running.IsCompleted, 120);
        check("a ready command for administrators runs without asking again", command.Output.State.Text == App.Text("OutcomeDone") && command.Output.Body.Text.Contains("Deployment Image"));
        // A command line in a window of its own outlives the connection, as it does with another computer.
        var kept = Program.Terminal(window, session.CommandPrompt);
        Program.Until(() => kept.IsOpen && kept.View.Screen.Text().TrimEnd().EndsWith('>'), 60);
        Program.Press(kept.Bar.Move);
        Program.Pump(500);
        Program.Press(session.Close);
        Program.Pump(3000);
        Program.Type(kept.View, "echo still-%USERNAME%");
        Program.Until(() => kept.View.Screen.Text().Contains("still-remoteadmin"), 20);
        check("a command line that was taken out goes on", !window.Workspace.IsVisible && kept is { IsLive: true, Own: not null } && kept.View.Screen.Text().Contains("still-remoteadmin"));
        Program.Type(kept.View, "exit");
        Program.Until(() => kept.IsClosed && Acceptance.Ids("BerAdmin.Desktop").Count == 0, 20);
        check("its end ends the part that works as the account", kept.IsClosed && Acceptance.Ids("BerAdmin.Desktop").Count == 0);
        window.Close();
    }

    private static void Shot(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("BERADMIN_SHOTS") is { Length: > 0 } shots) Program.Shot(window, shots, name);
    }

    private static HashSet<IntPtr> Visible()
    {
        var windows = new HashSet<IntPtr>();
        EnumWindows((window, _) => { if (IsWindowVisible(window) && Title(window).Length > 0) windows.Add(window); return true; }, IntPtr.Zero);
        return windows;
    }

    private static string Title(IntPtr window)
    {
        var text = new System.Text.StringBuilder(256);
        _ = GetWindowText(window, text, text.Capacity);
        return text.ToString();
    }

    private delegate bool WindowVisitor(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowVisitor visitor, IntPtr data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, System.Text.StringBuilder text, int size);
    [DllImport("advapi32.dll", EntryPoint = "LogonUserW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool LogonUser(string user, string domain, string password, int kind, int provider, out SafeAccessTokenHandle token);
}
