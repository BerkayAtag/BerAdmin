// The one question a machine that is its own target cannot answer: is it really the chosen account that arrives there?
// Runs as an ordinary user in a Windows container and connects to the machine that hosts it, which is a different computer
// on the network. See tests/Test-SeparateAccount.ps1.
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using BerAdmin.Core;
using BerAdmin.Desktop;

internal static class Separate
{
    /// <summary>The accounts file is checked elsewhere; a container user has no key of its own to encrypt it with.</summary>
    private static AdminAccount Account(string user, string password, string domain = "") => new(user, domain, user, Encoding.UTF8.GetBytes(password));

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

        if (Environment.GetEnvironmentVariable("BERADMIN_PROBE") is { Length: > 0 } victims) { Try(target, Account("remoteadmin", password), computer => Probe(computer, target, password, address, tool, victims)); return; }
        check("the current user is not let in", Try(target, null).StartsWith("SignIn"));
        check("a wrong password is named", Try(target, Account("remoteadmin", "wrong")) == "SignInWrong");
        check("an unknown user is named", Try(target, Account("nobody-here", password)) == "SignInWrong");
        check("an account without administrator rights is named", Try(target, Account("remoteuser", password)) == "SignInDenied");
        check("a disabled account is named", Try(target, Account("remotedisabled", password)) == "SignInDisabled");
        check("the account works with the computer's name as its domain", Try(target, Account("remoteadmin", password, target)) == "connected");
        check("the account works by address", Try(address, Account("remoteadmin", password), computer => Identity(check, computer, target)) == "connected");
        check("the account works", Try(target, Account("remoteadmin", password), computer => Work(check, computer, target)) == "connected");
        Consoles(check, target, password);
        Windows(check, target, address, password, tool);
        check("the current user is still not let in", Try(target, null).StartsWith("SignIn"));
    }

    private static void Probe(RemoteComputer computer, string target, string password, string address, string tool, string victims)
    {
        void Say(string what, Func<string> work) { try { Console.WriteLine($"  PROBE {what}: {work()}"); } catch (Exception e) { Console.WriteLine($"  PROBE {what}: {e.GetType().Name} {e.HResult:X8} {ConnectedComputerExtensions.Explain(e)}"); } }
        Say("privileges", () => Ask(computer, "whoami /priv").Text);
        foreach (var victim in victims.Split(',').Select(int.Parse))
        {
            Say("owner", () => Ask(computer, $"(Get-Process -Id {victim} -IncludeUserName | ForEach-Object {{ $_.UserName + ' ' + $_.ProcessName + ' ' + $_.SessionId }})").Text);
            Say("end " + victim, () => Ask(computer, TargetLists.EndProcess(victim, "PING")).ToString());
            Say("left " + victim, () => Ask(computer, $"@(Get-Process | Where-Object Id -eq {victim}).Count").Text);
        }
        var file = Path.Combine(Path.GetTempPath(), "belge ğüş.docx");
        File.WriteAllBytes(file, new byte[300_000]);
        foreach (var folder in new[] { @"C:\", @"C:\Users\runneradmin\Desktop", @"C:\Program Files", @"C:\Windows\Temp" })
            Say("send to " + folder, () => Task.Run(() => computer.FilesAsync(there => FileWork.Copy([file], computer.Share(folder), null, CancellationToken.None, there: there), CancellationToken.None)).GetAwaiter().GetResult() + " file");
        foreach (var kind in new[] { HandoffKind.PowerShell, HandoffKind.CommandPrompt })
            Say(kind.ToString(), () => { using var launcher = new WindowsClientLauncher(new(target, "remoteadmin", () => password), tool); Task.Run(() => launcher.StartAsync(kind, new(target, IPAddress.Parse(address)), CancellationToken.None)).GetAwaiter().GetResult(); return "started"; });
    }

    private static RemoteAnswer Ask(RemoteComputer computer, string body, IProgress<string>? live = null, CancellationToken cancellation = default) =>
        Task.Run(() => computer.RunAsync(body, TimeSpan.FromMinutes(4), cancellation, live: live)).GetAwaiter().GetResult();

    private static void Identity(Action<string, bool> check, RemoteComputer computer, string target)
    {
        var answer = Ask(computer, "[Environment]::MachineName + ' ' + [Environment]::UserName + ' ' + ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators')");
        Console.WriteLine("  there: " + answer.Text);
        check("commands run on the target as the chosen account, as administrator", answer.Text.Equals($"{target} remoteadmin True", StringComparison.OrdinalIgnoreCase));
    }

    private static void Work(Action<string, bool> check, RemoteComputer computer, string target)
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
            check("list " + list.Id, read is not null && read.Machine.Equals(target, StringComparison.OrdinalIgnoreCase) && (read.Rows.Length > 0 || list.Id.EndsWith("Events")));
        }
        foreach (var command in Toolbox.Commands.Where(c => !c.NeedsTarget && !c.ChangesSystem && c.Id is not ("BitLockerStatus" or "ChkdskScan")))
        {
            var answer = Ask(computer, command.TargetBody);
            Console.WriteLine($"  {command.Id}: {answer.Exit}: {answer.Text.Split('\n').FirstOrDefault(l => l.Trim().Length > 0)?.Trim()}");
            check("ready command " + command.Id, answer.Exit == 0);
        }

        Files(check, computer);
        check("the resource monitor follows the target", Acceptance.Follows(computer));
        // For the registry in Consoles().
        var service = Ask(computer, RemoteRegistry.Start);
        Console.WriteLine($"  Remote Registry: {service.Exit}: {service.Text}");
        check("the Remote Registry service is started", service is { Exit: 0, Text: "Running" });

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
            var before = Acceptance.Ids("powershell");
            using var launcher = new WindowsClientLauncher(new(target, "remoteadmin", () => password), tool);
            Task.Run(() => launcher.StartAsync(kind, new(target, IPAddress.Parse(address)), CancellationToken.None)).GetAwaiter().GetResult();
            var window = 0;
            Acceptance.Until(20, () => (window = Acceptance.Newest(before)) != 0);
            bool Shows(string text) => Acceptance.Screen(window).Contains(text, StringComparison.OrdinalIgnoreCase);
            Acceptance.Until(60, () => Shows("[" + target + "]"));
            Acceptance.Type(window, command);
            check($"{kind} window works on the target as the chosen account", Acceptance.Until(20, () => Shows(expected)));
            Acceptance.Type(window, "exit");
            check($"{kind} window says when the session is over", Acceptance.Until(30, () => Acceptance.Closed(Acceptance.Screen(window))));
            Console.WriteLine(Acceptance.Screen(window));
            try { using var process = Process.GetProcessById(window); process.Kill(entireProcessTree: true); } catch (ArgumentException) { }
        }
    }

    /// <summary>The Files page works through the share of the drive, which is open to the account alone.</summary>
    private static void Files(Action<string, bool> check, RemoteComputer computer)
    {
        var (drive, mine) = (computer.Share(@"C:\"), Directory.CreateTempSubdirectory("beradmin").FullName);
        T There<T>(Func<Action<Action>, T> work) => Task.Run(() => computer.FilesAsync(work, CancellationToken.None)).GetAwaiter().GetResult();
        check("C$ is closed to the current user", !Directory.Exists(drive + "Windows"));
        var seen = There(there => { FileEntry[] list = []; there(() => list = FileWork.List(drive)); return list; });
        Console.WriteLine($"  {drive}: {string.Join(", ", seen.Take(12).Select(e => e.Name))}");
        check("the chosen account opens C$ without a password window", seen.Any(e => e is { Name: "Windows", IsFolder: true }));

        // Between the two sides each file belongs to somebody else: here to the current user, there to the account.
        var file = Path.Combine(mine, "gönderilen.bin");
        File.WriteAllBytes(file, Enumerable.Range(0, 2_500_000).Select(i => (byte)(i * 11 >> 2)).ToArray());
        var folder = Path.Combine(drive, "BerAdmin-" + Guid.NewGuid().ToString("N"));
        var back = Directory.CreateDirectory(Path.Combine(mine, "back")).FullName;
        There(there => { there(() => FileWork.Create(folder)); return FileWork.Copy([file], folder, null, CancellationToken.None, there: there); });
        There(there => FileWork.Copy([Path.Combine(folder, "gönderilen.bin")], back, null, CancellationToken.None, here: there));
        check("a file goes there and comes back unchanged", File.ReadAllBytes(Path.Combine(back, "gönderilen.bin")).SequenceEqual(File.ReadAllBytes(file)));
        check("what was written there is still closed to the current user", !Directory.Exists(folder));
        There(there => { there(() => FileWork.Delete(folder, CancellationToken.None)); return 0; });
        check("it can be deleted there", There(there => { var gone = false; there(() => gone = !Directory.Exists(folder)); return gone; }));
        var failure = "";
        try { There(there => { there(() => FileWork.List(drive + "no such folder")); return 0; }); } catch (RemoteFailure e) { failure = e.Key; }
        check("a folder that is not there is named", failure == "FileMissing");
        Directory.Delete(mine, true);
    }
}
