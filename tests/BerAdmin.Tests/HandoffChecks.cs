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
            await Handoff.RunAsync(Selected, kind, launcher, default, new FakeDns());
            check("opens the verified computer: " + kind, launcher.Calls.SequenceEqual([(kind, Selected)]));
            if (!Handoff.IsShell(kind)) continue;

            var winRm = RemoteShell.Script(kind, "pc-07", "Enter'a basın");
            check("remote window names its target and quotes its text " + kind, winRm.StartsWith("$name = 'pc-07'; ") && winRm.Contains("· pc-07'") && winRm.Contains("'Enter''a basın'"));
            var through = RemoteShell.Script(kind, "pc-07", "closed", @"C:\Users\O'Neil\PsExec64.exe", "retry");
            check("remote window through PsExec " + kind, through.Contains(@"& 'C:\Users\O''Neil\PsExec64.exe' -accepteula -nobanner ('\\' + $name) ") &&
                !through.Contains("5986") && !through.Contains(" -s ") && !through.Contains(" -u ") && !through.Contains(" -p "));
            foreach (var (script, client) in new[] { (winRm, "Net.Sockets.TcpClient"), (through, "PsExec64") })
                check($"remote window never leaves a local prompt {kind} {client}", !script.Contains('"') &&
                    script.IndexOf("function prompt { [Console]", StringComparison.Ordinal) is > 0 and var guard && guard < script.IndexOf(client, StringComparison.Ordinal) &&
                    script.Contains("[Environment]::Exit(0) }"));
        }
        check("CMD asks for the target's own prompt", RemoteShell.Script(HandoffKind.CommandPrompt, "pc-07", "", "p.exe").Contains("cmd.exe /k 'prompt [%COMPUTERNAME%] $P$G'"));
        check("Registry Editor tries the short name, the full name and the address", await RemoteRegistry.NamesAsync(Selected, default, new FakeDns()) is ["qa", "qa.example.test", "10.5.2.8"] &&
            await RemoteRegistry.NamesAsync(new("pc-07", IPAddress.Parse("10.5.2.8")), default, new FakeDns()) is ["pc-07", "10.5.2.8"] && await RemoteRegistry.NamesAsync(new("10.5.2.8", IPAddress.Parse("10.5.2.8")), default, new FakeDns()) is ["10.5.2.8"]);
        var twins = new FakeDns { Short = "10.9.9.9" };
        check("the short name of another computer is not tried", await RemoteRegistry.NamesAsync(Selected, default, twins) is ["qa.example.test", "10.5.2.8"]);
        check("another computer's registry is recognized", !await RemoteRegistry.IsTargetAsync(Selected, "QA", default, twins) && !await RemoteRegistry.IsTargetAsync(Selected, "10.9.9.9", default, twins) &&
            !await RemoteRegistry.IsTargetAsync(Selected, "", default, twins) && await RemoteRegistry.IsTargetAsync(Selected, "qa.example.test", default, twins) && await RemoteRegistry.IsTargetAsync(Selected, "10.5.2.8", default, twins) &&
            await RemoteRegistry.IsTargetAsync(Selected, "QA", default, new FakeDns()));
        check("a service that was switched off is switched off again", Regex.IsMatch(RemoteRegistry.Start, "StartupType Manual .*finally .*StartupType Disabled"));
        await ResolverChecks.Expect<ArgumentOutOfRangeException>("only shells have a script", check, () => Task.FromResult(RemoteShell.Script(HandoffKind.Rdp, "pc-07", "")));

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
        public Task StartAsync(HandoffKind kind, InventoryEndpoint target, CancellationToken cancellation) { Calls.Add((kind, target)); return Task.CompletedTask; }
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
