// The one question a machine that is its own target cannot answer: is it really the chosen account that arrives there?
// Runs as an ordinary user in a Windows container and connects to the machine that hosts it, which is a different computer
// on the network. See tests/Test-SeparateAccount.ps1, which also sets up what companies do: here the user may not start
// PowerShell, and there administrators may not reach into other people's processes.
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using BerAdmin.Core;
using BerAdmin.Desktop;

internal static class Separate
{
    /// <summary>The accounts file is checked elsewhere; a container user has no key of its own to encrypt it with.</summary>
    internal static AdminAccount Account(string user, string password, string domain = "") => new(user, domain, user, Encoding.UTF8.GetBytes(password));

    internal static void Run(Action<string, bool> check, string target, string passwordFile)
    {
        Environment.SetEnvironmentVariable("PSModulePath", null);
        var app = new App();
        app.InitializeComponent();
        App.SetLanguage(true);
        var password = File.ReadAllText(passwordFile).Trim();
        var tool = Path.Combine(Path.GetDirectoryName(passwordFile)!, "PsExec64.exe");
        var address = Dns.GetHostAddresses(target).Single().ToString();
        Console.WriteLine($"  {Environment.UserDomainName}\\{Environment.UserName} on {Environment.MachineName}, towards {target} = {address}");
        check("the target is another computer", !target.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase));
        var refused = 0;
        try { Process.Start(new ProcessStartInfo(CommandRunner.ProgramPath("powershell.exe"), "-NoProfile -Command exit") { UseShellExecute = false })!.Dispose(); }
        catch (System.ComponentModel.Win32Exception e) { refused = LocalPolicy.Refuses(e) ? e.NativeErrorCode : -1; Console.WriteLine($"  PowerShell here: {e.NativeErrorCode} {e.Message}"); }
        check("this computer's PowerShell is forbidden to the user", refused > 0);

        string Try(string name, AdminAccount? account, Action<RemoteComputer>? use = null)
        {
            var clock = Stopwatch.StartNew();
            var outcome = "connected";
            try
            {
                using var computer = Task.Run(() => RemoteComputer.ConnectAsync(name, account, a => Encoding.UTF8.GetString(a.Secret),
                    () => Task.FromResult<string?>(tool), _ => { }, CancellationToken.None)).GetAwaiter().GetResult();
                Console.WriteLine($"  {computer.Snapshot.ComputerName}: {computer.Snapshot.Windows}, {computer.Snapshot.Model}, through {computer.Route}");
                use?.Invoke(computer);
            }
            catch (Exception e) when (e is RemoteFailure or InventoryNameException or TimeoutException)
            {
                outcome = e is RemoteFailure failure ? failure.Key : e.GetType().Name;
                Console.WriteLine("  " + ConnectedComputerExtensions.Explain(e));
            }
            Console.WriteLine($"  {name} as {account?.Display ?? "the current user"}: {outcome}, {clock.Elapsed.TotalSeconds:N1} s");
            return outcome;
        }

        check("the current user is not let in", Try(target, null).StartsWith("SignIn"));
        check("a wrong password is named", Try(target, Account("remoteadmin", "wrong")) == "SignInWrong");
        check("an unknown user is named", Try(target, Account("nobody-here", password)) == "SignInWrong");
        check("an account without administrator rights is named", Try(target, Account("remoteuser", password)) == "SignInDenied");
        check("a disabled account is named", Try(target, Account("remotedisabled", password)) == "SignInDisabled");
        check("the account works with the computer's name as its domain", Try(target, Account("remoteadmin", password, target)) == "connected");
        check("the account works by address", Try(address, Account("remoteadmin", password), computer => Identity(check, computer, target)) == "connected");
        check("the account works", Try(target, Account("remoteadmin", password), computer => Work(check, computer, target)) == "connected");
        check("the account ends programs of others", Try(target, Account("remoteadmin", password), computer => Ending(check, computer)) == "connected");
        Consoles(check, target, password);
        Windows(check, target, address, password, tool);
        check("the command windows of the app work", Try(target, Account("remoteadmin", password), computer =>
        {
            Acceptance.Line(check, computer, HandoffKind.PowerShell, "[Environment]::MachineName + '/' + [Environment]::UserName", target + "/remoteadmin", "PowerShell as the chosen account");
            Acceptance.Line(check, computer, HandoffKind.CommandPrompt, "echo %COMPUTERNAME%/%USERNAME%", target + "/remoteadmin", "CMD as the chosen account");
        }) == "connected");
        check("scripts run as the chosen account", Try(target, Account("remoteadmin", password), computer => Scripts.Work(check, computer, target + "/remoteadmin")) == "connected");
        check("the new password of the other user counts", Try(target, Account("remoteuser", password)) == "SignInWrong" && Try(target, Account("remoteuser", NewPassword)) == "SignInDenied");
        check("the account changes settings", Try(target, Account("remoteadmin", password), computer => Changing(check, computer)) == "connected");
        check("the current user is still not let in", Try(target, null).StartsWith("SignIn"));
    }

    internal static RemoteAnswer Ask(IConnectedComputer computer, string body, IProgress<string>? live = null, CancellationToken cancellation = default) =>
        Task.Run(() => computer.RunAsync(body, TimeSpan.FromMinutes(4), cancellation, live: live)).GetAwaiter().GetResult();

    internal static void Command(Action<string, bool> check, IConnectedComputer computer, ReadyCommand command)
    {
        var answer = Task.Run(() => computer.RunAsync(command, TimeSpan.FromMinutes(4), null, CancellationToken.None)).GetAwaiter().GetResult();
        Console.WriteLine($"  {command.Id}: {answer.Exit}: {answer.Text.Split('\n').FirstOrDefault(l => l.Trim().Length > 0)?.Trim()}");
        check("ready command " + command.Id, answer.Exit == 0 || command.Id is "Wifi" or "TimeResync" && Acceptance.Excused(command.Id, answer.Text));
    }

    /// <summary>Without the repairs, which take long and work the same way, and without what this machine lacks a program for.</summary>
    internal static void Changing(Action<string, bool> check, IConnectedComputer computer)
    {
        foreach (var command in Toolbox.Commands.Where(c => c.ChangesSystem && c.Id is not ("SfcScan" or "DismRestore" or "DismCleanup" or "DefenderScan" or "WinsockReset" or "SccmMachinePolicy" or "RestartIntune")))
            Command(check, computer, command);
    }

    internal static void Identity(Action<string, bool> check, IConnectedComputer computer, string target)
    {
        var answer = Ask(computer, "[Environment]::MachineName + ' ' + [Environment]::UserName + ' ' + ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators')");
        Console.WriteLine("  there: " + answer.Text);
        check("commands run on the target as the chosen account, as administrator", answer.Text.Equals($"{target} remoteadmin True", StringComparison.OrdinalIgnoreCase));
    }

    private static void Work(Action<string, bool> check, RemoteComputer computer, string target)
    {
        Reading(check, computer, target);
        Files(check, computer);
        Native(check, computer, target);
    }

    /// <summary>Everything that only looks.</summary>
    internal static void Reading(Action<string, bool> check, IConnectedComputer computer, string target)
    {
        Identity(check, computer, target);
        check("the overview is the target's", computer.Snapshot.ComputerName.Equals(target, StringComparison.OrdinalIgnoreCase) && computer.Snapshot.Disks.Length > 0);
        foreach (var list in TargetLists.All)
        {
            var clock = Stopwatch.StartNew();
            Listing? read = null;
            try { read = Task.Run(() => computer.ReadAsync(list, CancellationToken.None)).GetAwaiter().GetResult(); }
            catch (Exception e) when (e is RemoteFailure or FormatException) { Console.WriteLine("  " + ConnectedComputerExtensions.Explain(e)); }
            Console.WriteLine($"  list {list.Id}: {read?.Rows.Length} rows, {clock.Elapsed.TotalSeconds:N1} s");
            check("list " + list.Id, read is not null && read.Machine.Equals(target, StringComparison.OrdinalIgnoreCase) && (read.Rows.Length > 0 || Program.MayBeEmpty(list)));
        }
        foreach (var command in Toolbox.Commands.Where(c => !c.NeedsTarget && !c.ChangesSystem && c.Id is not ("BitLockerStatus" or "ChkdskScan" or "ChkdskAll" or "DismScan" or "DismAnalyze")))
            Command(check, computer, command);

        var problems = Task.Run(() => computer.ReadAsync(TargetLists.Events("System", EventKind.All, 0), CancellationToken.None)).GetAwaiter().GetResult();
        check("the event log is the target's", problems.Rows.Length > 20 && problems.Machine.Equals(target, StringComparison.OrdinalIgnoreCase));

        check("the resource monitor follows the target", Acceptance.Follows(computer));
        using var stop = new CancellationTokenSource();
        var seen = "";
        var run = Task.Run(() => computer.RunAsync("Write-Output 'started'; & ([Environment]::SystemDirectory + '\\ping.exe') -n 600 127.0.0.9", TimeSpan.FromMinutes(4), stop.Token,
            live: new Now(text => seen = text)));
        const string left = "@(Get-CimInstance Win32_Process | Where-Object { $_.CommandLine -like '*127.0.0.9*' -and $_.Name -eq 'PING.EXE' }).Count";
        check("output arrives while the command runs", Acceptance.Until(40, () => seen.Contains("127.0.0.9")) && Ask(computer, left).Text == "1");
        stop.Cancel();
        try { run.GetAwaiter().GetResult(); } catch (OperationCanceledException) { }
        check("a command that is given up ends on the target", Acceptance.Until(60, () => Ask(computer, left).Text == "0"));
    }

    /// <summary>
    /// Without the right to "debug programs" an administrator can neither see whose processes run nor end those of an
    /// ordinary user. The machine runs a program of the ordinary user remoteuser, in many processes.
    /// </summary>
    internal static void Ending(Action<string, bool> check, IConnectedComputer computer)
    {
        var listed = Ask(computer, TargetLists.Processes.Body);
        var seen = TargetLists.Processes.Parse(listed.Text);
        static bool Theirs(ListRow row) => row[0] is string name && name.Equals("ping", StringComparison.OrdinalIgnoreCase) && ((string)row[4]!).EndsWith(@"\remoteuser", StringComparison.OrdinalIgnoreCase);
        var people = seen.Rows.Where(r => r[9] is string session && session is not ("" or "0")).ToArray();
        Console.WriteLine($"  the account sees {seen.Rows.Length} processes, {people.Length} of people, {people.Count(r => r[4] is "")} of these without a name");
        check("the account does not see whose the processes are", TargetLists.OwnersMissing(seen) && !seen.Rows.Any(Theirs));

        var read = Task.Run(() => computer.ReadAsync(TargetLists.Processes, CancellationToken.None)).GetAwaiter().GetResult();
        var theirs = read.Rows.Where(Theirs).ToArray();
        Console.WriteLine($"  the list shows {read.Rows.Length} processes, {theirs.Length} of the ordinary user: {string.Join(" | ", theirs.FirstOrDefault()?.Cells ?? [])}");
        // Windows keeps the accounts of its protected processes to itself, also from SYSTEM.
        var unnamed = read.Rows.Where(r => r[4] is "").Select(r => $"{r[0]} ({r[9]})").ToArray();
        Console.WriteLine($"  without an account: {string.Join(", ", unnamed)}");
        check("the list shows the accounts and processor time", computer.NeedsSystem && !TargetLists.OwnersMissing(read) && theirs.Length == 40 && unnamed.Length < 40 && read.Rows.Count(r => r[3] is not decimal) < 5);
        if (theirs.Length < 2) return;

        // As in 1.4.0: only the account, which Windows refuses.
        int Id(ListRow row) => (int)(decimal)row[1]!;
        // On this very computer, programs of the same desktop may end each other; the one in session 0 is apart from it.
        var apart = theirs.FirstOrDefault(r => r[9] is "0") ?? theirs[0];
        var alone = Ask(computer, TargetLists.EndProcess([Id(apart)], "PING"));
        Console.WriteLine($"  as the account: {alone.Exit}: {alone.Text}");
        check("Windows does not let the account end it", alone.Exit == TargetLists.EndRefused && alone.Text.Length > 10);
        computer.NeedsSystem = false;
        string? End(int[] ids) => Task.Run(() => computer.EndAsync(ids, "PING", CancellationToken.None)).GetAwaiter().GetResult();
        check("BerAdmin ends it all the same", End([Id(apart)]) is null && computer.NeedsSystem);
        var other = theirs.First(r => r != apart);
        var same = TargetLists.SameProgram(read.Rows, other);
        check("a program is closed with all its processes", same.Length == theirs.Count(r => Equals(r[9], other[9])) && End(same) is null);
        read = Task.Run(() => computer.ReadAsync(TargetLists.Processes, CancellationToken.None)).GetAwaiter().GetResult();
        check("they are gone", !read.Rows.Any(Theirs) && read.Rows.Length > 20);
    }

    private sealed class Now(Action<string> report) : IProgress<string> { public void Report(string value) => report(value); }

    /// <summary>
    /// A container shows no consoles. These programs ask the target for the same things in the same way as Services, Event
    /// Viewer and Registry Editor do, started the way BerAdmin starts those.
    /// </summary>
    private static void Consoles(Action<string, bool> check, string target, string password)
    {
        foreach (var (what, program, arguments, expected) in new[] { ("services", "sc.exe", new[] { @"\\" + target, "qc", "LanmanServer" }, "LanmanWorkstation|SERVICE_START_NAME"),
            ("event logs", "wevtutil.exe", ["qe", "System", "/c:1", "/f:text", "/r:" + target], "Event[0]|Log Name"),
            ("registry", "reg.exe", ["query", $@"\\{target}\HKLM\SYSTEM\CurrentControlSet\Services\LanmanServer", "/v", "Start"], "REG_DWORD") })
            foreach (var signIn in new[] { null, new NetworkSignIn(target, "remoteadmin", () => password) })
            {
                var start = new ProcessStartInfo(CommandRunner.ProgramPath(program)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, WorkingDirectory = Environment.SystemDirectory };
                foreach (var argument in arguments) start.ArgumentList.Add(argument);
                _ = start.Environment;
                signIn?.Apply(start);
                using var process = Process.Start(start)!;
                var printed = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                Console.WriteLine($"  {program} as {signIn?.User ?? "the current user"}: {process.ExitCode}: {string.Join(" | ", printed.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(3))}");
                var works = process.ExitCode == 0 && expected.Split('|').Any(printed.Contains);
                check(signIn is null ? $"the {what} are closed to the current user" : $"the {what} are open to the chosen account", works == signIn is not null);
            }
    }

    /// <summary>The command windows, by typing into them. A container has consoles, though nobody sees them.</summary>
    private static void Windows(Action<string, bool> check, string target, string address, string password, string tool)
    {
        foreach (var (kind, command) in new[] { (HandoffKind.PowerShell, "[Environment]::MachineName + '/' + [Environment]::UserName"),
            (HandoffKind.CommandPrompt, "echo %COMPUTERNAME%/%USERNAME%") })
        {
            var expected = target + "/remoteadmin";
            var before = Acceptance.Ids("PsExec64");
            var heard = "";
            using var launcher = new WindowsClientLauncher(new(target, "remoteadmin", () => password), tool);
            Task.Run(() => launcher.StartAsync(kind, new(target, IPAddress.Parse(address)), text => { heard = text; Console.WriteLine("  later: " + text); }, CancellationToken.None)).GetAwaiter().GetResult();
            var window = 0;
            Acceptance.Until(20, () => (window = Acceptance.Newest("PsExec64", before)) != 0);
            bool Shows(string text) => Acceptance.Screen(window).Contains(text, StringComparison.OrdinalIgnoreCase);
            Acceptance.Until(60, () => Shows("[" + target + "]"));
            Acceptance.Type(window, command);
            check($"{kind} window works on the target as the chosen account", Acceptance.Until(20, () => Shows(expected)));
            Console.WriteLine(Acceptance.Screen(window));
            Acceptance.Type(window, "exit");
            check($"{kind} window closes with the session", Acceptance.Until(30, () => !Acceptance.Ids("PsExec64").Contains(window)) && heard == "");
            try { using var process = Process.GetProcessById(window); process.Kill(entireProcessTree: true); } catch (ArgumentException) { }
        }
    }

    internal static readonly string NewPassword = "Yeni-Şifre 1!" + Guid.NewGuid().ToString("N");

    /// <summary>The registry window and the passwords go to Windows' own interfaces, which take the account from the connection.</summary>
    private static void Native(Action<string, bool> check, RemoteComputer computer, string target)
    {
        var service = Ask(computer, RemoteRegistry.Start);
        Console.WriteLine($"  Remote Registry: {service.Exit}: {service.Text}");
        check("the Remote Registry service is started", service is { Exit: 0, Text: "Running" });
        T There<T>(Func<INative, T> work) => Task.Run(() => computer.NativeAsync(work, CancellationToken.None)).GetAwaiter().GetResult();
        const string names = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\ComputerName\ComputerName", place = @"HKEY_LOCAL_MACHINE\SOFTWARE\BerAdmin check";
        var level = There(there => there.Level(names, CancellationToken.None));
        check("the registry is the target's", level.Values.Any(v => v.Name == "ComputerName" && v.Display.Equals(target, StringComparison.OrdinalIgnoreCase)));
        var refused = 0;
        try { RegistryWork.Level(target, names, CancellationToken.None); } catch (System.ComponentModel.Win32Exception e) { refused = e.NativeErrorCode; Console.WriteLine($"  as the current user: {e.NativeErrorCode} {e.Message}"); }
        check("it is closed to the current user", refused != 0);
        There(there =>
        {
            there.CreateKey(place);
            there.Set(place, new("Ad", RegistryType.Text, RegistryValue.Parse(RegistryType.Text, "ğüşıöç İ")));
            return true;
        });
        check("the account writes there", Ask(computer, "(Get-Item 'HKLM:\\SOFTWARE\\BerAdmin check').GetValue('Ad')").Text == "ğüşıöç İ");
        There(there => { there.RemoveKey(place); return true; });
        check("and takes it away again", !There(there => there.Exists(place)));
        There(there => { there.SetPassword("remoteuser", NewPassword); return true; });
        var failure = "";
        try { There(there => { there.SetPassword("nobody-here", NewPassword); return true; }); } catch (RemoteFailure e) { failure = e.Key; Console.WriteLine("  " + e.Text); }
        check("a user that is not there is named", failure == "NativeMissing");
    }

    /// <summary>The Files page works through the share of the drive, which is open to the account alone.</summary>
    private static void Files(Action<string, bool> check, RemoteComputer computer)
    {
        var (drive, mine) = (computer.Share(@"C:\"), Directory.CreateTempSubdirectory("beradmin").FullName);
        T There<T>(Func<IFiles, T> work) => Task.Run(() => computer.FilesAsync(work, CancellationToken.None)).GetAwaiter().GetResult();
        check("C$ is closed to the current user", !Directory.Exists(drive + "Windows"));
        var seen = There(there => there.List(drive));
        Console.WriteLine($"  {drive}: {string.Join(", ", seen.Take(12).Select(e => e.Name))}");
        check("the chosen account opens C$ without a password window", seen.Any(e => e is { Name: "Windows", IsFolder: true }));

        // Between the two sides each file belongs to somebody else: here to the current user, there to the account.
        var file = Path.Combine(mine, "gönderilen.bin");
        File.WriteAllBytes(file, Enumerable.Range(0, 2_500_000).Select(i => (byte)(i * 11 >> 2)).ToArray());
        var folder = Path.Combine(drive, "BerAdmin-" + Guid.NewGuid().ToString("N"));
        var back = Directory.CreateDirectory(Path.Combine(mine, "back")).FullName;
        There(there => { there.Create(folder); return FileWork.Copy([file], folder, null, CancellationToken.None, there: there); });
        There(there => FileWork.Copy([Path.Combine(folder, "gönderilen.bin")], back, null, CancellationToken.None, here: there));
        check("a file goes there and comes back unchanged", File.ReadAllBytes(Path.Combine(back, "gönderilen.bin")).SequenceEqual(File.ReadAllBytes(file)));
        check("what was written there is still closed to the current user", !Directory.Exists(folder));
        There(there => { there.Delete(folder, CancellationToken.None); return 0; });
        check("it can be deleted there", !There(there => there.List(drive)).Any(e => folder.EndsWith(e.Name)));
        var failure = "";
        try { There(there => there.List(drive + "no such folder")); } catch (RemoteFailure e) { failure = e.Key; }
        check("a folder that is not there is named", failure == "FileMissing");
        Directory.Delete(mine, true);
    }
}
