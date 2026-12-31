using System.Net;
using System.Text.RegularExpressions;
using BerAdmin.Core;

internal static class HandoffChecks
{
    private static readonly InventoryEndpoint Selected = new("qa.example.test", IPAddress.Parse("10.5.2.8"));

    internal static async Task RunAsync(Action<string, bool> check)
    {
        foreach (var (kind, arguments) in new (HandoffKind, string)[] {
            (HandoffKind.Rdp, "/v:pc-07"), (HandoffKind.Registry, "/m"),
            (HandoffKind.ComputerManagement, "/computer=pc-07"), (HandoffKind.ServiceConsole, "/computer=pc-07"), (HandoffKind.LocalUsers, "/computer=pc-07"),
            (HandoffKind.EventViewer, "/computer:pc-07"), (HandoffKind.GroupPolicy, "/gpcomputer:|pc-07"),
            (HandoffKind.SystemInformation, "/computer|pc-07"), (HandoffKind.RemoteAssistance, "/offerra|pc-07") })
            check("fixed argument for " + kind, string.Join("|", Handoff.Arguments(kind, "pc-07")) == arguments);

        foreach (var kind in Enum.GetValues<HandoffKind>())
        {
            var launcher = new FakeLauncher();
            var heard = "";
            await Handoff.RunAsync(Selected, kind, launcher, default, new FakeDns(), text => heard = text);
            launcher.Later!("closed");
            check("opens the verified computer: " + kind, launcher.Calls.SequenceEqual([(kind, Selected)]) && heard == "closed");
            if (!Handoff.IsShell(kind)) continue;

            // Windows takes 1024 characters together with an account; the path of the program comes on top.
            var through = RemoteShell.ThroughPsExec(kind, "pc-07");
            check("remote window through PsExec " + kind, through.StartsWith(@"-accepteula -nobanner \\pc-07 ") && through.Length < 600 &&
                !through.Contains(" -s ") && !through.Contains(" -u ") && !through.Contains(" -p "));
            check("remote window through WinRM " + kind, RemoteShell.ThroughWinRm(kind, "pc-07", true).StartsWith("-r:https://pc-07:5986 ") && RemoteShell.ThroughWinRm(kind, "pc-07", false).StartsWith("-r:http://pc-07:5985 "));
            check("both ways run the same there " + kind, through.EndsWith(RemoteShell.ThroughWinRm(kind, "pc-07", true)["-r:https://pc-07:5986".Length..]) && through.Contains("COMPUTERNAME"));
        }
        check("CMD asks for the target's own prompt", RemoteShell.ThroughPsExec(HandoffKind.CommandPrompt, "pc-07").EndsWith(" cmd.exe /k \"prompt [%COMPUTERNAME%] $P$G\""));
        var session = RemoteShell.Session("pc-07", true, "Enter'a \"bas\" !");
        check("PowerShell's own session names its target and quotes its text", session.Contains("'PowerShell · pc-07'") && session.Contains("'Enter''a ''bas'' !'") && session.Contains("New-PSSession -ComputerName 'pc-07' -UseSSL:$true;") &&
            RemoteShell.Session("pc-07", false, "").Contains("-UseSSL:$false;") && !session.Contains('"'));
        check("it never leaves a local prompt", session.IndexOf("function prompt { if", StringComparison.Ordinal) is > 0 and var guard && guard < session.IndexOf("New-PSSession", StringComparison.Ordinal) && session.Contains("[Environment]::Exit(0) }"));
        check("only what passes by itself is tried again", RemoteShell.Pause(13, 1) == 15 && RemoteShell.Pause(6, 1) == 3 && RemoteShell.Pause(1072, 1) == 3 && new[] { 0, 1, 5, 53, 1326 }.All(code => RemoteShell.Pause(code, 1) == 0));
        check("and not for ever", RemoteShell.Pause(13, 2) == 15 && RemoteShell.Pause(13, 3) == 0 && RemoteShell.Pause(1072, 4) == 3 && RemoteShell.Pause(1072, 5) == 0);
        check("Registry Editor tries the short name, the full name and the address", await RemoteRegistry.NamesAsync(Selected, default, new FakeDns()) is ["qa", "qa.example.test", "10.5.2.8"] &&
            await RemoteRegistry.NamesAsync(new("pc-07", IPAddress.Parse("10.5.2.8")), default, new FakeDns()) is ["pc-07", "10.5.2.8"] && await RemoteRegistry.NamesAsync(new("10.5.2.8", IPAddress.Parse("10.5.2.8")), default, new FakeDns()) is ["10.5.2.8"]);
        var twins = new FakeDns { Short = "10.9.9.9" };
        check("the short name of another computer is not tried", await RemoteRegistry.NamesAsync(Selected, default, twins) is ["qa.example.test", "10.5.2.8"]);
        check("another computer's registry is recognized", !await RemoteRegistry.IsTargetAsync(Selected, "QA", default, twins) && !await RemoteRegistry.IsTargetAsync(Selected, "10.9.9.9", default, twins) &&
            !await RemoteRegistry.IsTargetAsync(Selected, "", default, twins) && await RemoteRegistry.IsTargetAsync(Selected, "qa.example.test", default, twins) && await RemoteRegistry.IsTargetAsync(Selected, "10.5.2.8", default, twins) &&
            await RemoteRegistry.IsTargetAsync(Selected, "QA", default, new FakeDns()));
        check("a service that was switched off is switched off again", Regex.IsMatch(RemoteRegistry.Start, "StartupType Manual .*finally .*StartupType Disabled"));
        await ResolverChecks.Expect<ArgumentOutOfRangeException>("only shells have a script", check, () => Task.FromResult(RemoteShell.ThroughPsExec(HandoffKind.Rdp, "pc-07")));

        var blocked = new FakeLauncher();
        await ResolverChecks.Expect<InventoryNameException>("a name that moved opens nothing", check,
            () => Handoff.RunAsync(Selected, HandoffKind.Rdp, blocked, default, new FakeDns { Answer = "10.5.2.9" }));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await ResolverChecks.Expect<OperationCanceledException>("a canceled step opens nothing", check,
            () => Handoff.RunAsync(Selected, HandoffKind.Rdp, blocked, canceled.Token, new FakeDns()));
        check("nothing was started", blocked.Calls.Count == 0);
    }

    private sealed class FakeLauncher : IClientLauncher
    {
        internal List<(HandoffKind, InventoryEndpoint)> Calls { get; } = [];
        internal Action<string>? Later { get; private set; }
        public Task StartAsync(HandoffKind kind, InventoryEndpoint target, Action<string> later, CancellationToken cancellation) { Calls.Add((kind, target)); Later = later; return Task.CompletedTask; }
    }
    private sealed class FakeDns : IInventoryDns
    {
        internal string Answer { get; init; } = "10.5.2.8";
        /// <summary>What a name without a domain leads to, when that is something else.</summary>
        internal string? Short { get; init; }
        public Task<IPAddress[]> ForwardAsync(string name, CancellationToken cancellation) => Task.FromResult<IPAddress[]>([IPAddress.Parse(name.Contains('.') ? Answer : Short ?? Answer)]);
        public Task<string[]> ReverseAsync(IPAddress address, CancellationToken cancellation) => throw new InvalidOperationException("Unexpected reverse DNS query");
    }
}
