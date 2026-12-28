using System.Net;
using BerAdmin.Core;

internal static class ResolverChecks
{
    private const string Fqdn = "qa.example.test";
    private static readonly IPAddress Ip = IPAddress.Parse("10.23.40.5");

    public static async Task RunAsync(Action<string, bool> check)
    {
        foreach (var input in new[] { "QA.Example.Test.", Ip.ToString(), "[fd00::5]" })
        {
            var address = input.StartsWith('[') ? IPAddress.Parse("fd00::5") : Ip;
            var dns = new FakeDns { Answers = [address], Names = ["QA.Example.Test."] };
            check("target gets one name and address: " + input, await TargetResolver.ResolveAsync(input, default, dns) == new InventoryEndpoint(Fqdn, address));
            check("dotted names are asked for as they are: " + input, dns.Queries.Count > 0 && dns.Queries.All(q => q == Fqdn + "."));
        }

        // What an administrator types on site: a short name, or an address without a reverse record.
        foreach (var (input, ptr, name) in new[] {
            ("PC-07", null, "pc-07"), (" pc-07 ", null, "pc-07"), ("10.23.40.5", null, "10.23.40.5"),
            ("10.23.40.5", "other.example.test", "10.23.40.5"), ("10.23.40.5", Fqdn, Fqdn) })
        {
            var dns = new FakeDns { Names = ptr is null ? [] : [ptr], Other = IPAddress.Parse("10.23.40.6") };
            check($"{input.Trim()} is opened as {name} (reverse record: {ptr ?? "none"})", await TargetResolver.ResolveAsync(input, default, dns) == new InventoryEndpoint(name, Ip));
        }
        var local = new FakeDns { Answers = [IPAddress.Parse("fe80::1"), Ip] };
        check("link-local answer beside one private address is ignored", (await TargetResolver.ResolveAsync("pc-07", default, local)).Address.Equals(Ip));

        foreach (var input in new[] { "", "192.0.2.1", "2001:db8::1", "10.0.0.1/24", "8.8.8.8", "host.example /admin", @"host.example\C$",
            "host.example;calc", "rdp://host.example", "-v:host.example", "pc'; calc; '", "$(calc)", "pc\u2019;calc" })
        {
            var dns = new FakeDns();
            await Expect<ArgumentException>($"no target in [{input}]", check, () => TargetResolver.ResolveAsync(input, default, dns));
            check($"nothing is asked for [{input}]", dns.Queries.Count + dns.Ptrs.Count == 0);
        }
        foreach (var (input, dns, reason, key) in new[] {
            (Fqdn, new FakeDns { Answers = [] }, "no address", "InventoryDns"),
            ("pc-07", new FakeDns { Answers = [Ip, IPAddress.Parse("10.23.40.6")] }, "two addresses", "InventoryDns"),
            (Fqdn, new FakeDns { Answers = [IPAddress.Parse("192.0.2.1")] }, "public address", "InvOutside"),
            ("fd12::8", new FakeDns { Names = [] }, "IPv6 without a name", "PtrInvalid") })
            check("refused: " + reason, (await Expect<InventoryNameException>("exception for " + reason, check, () => TargetResolver.ResolveAsync(input, default, dns)))?.Key == key);

        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Expect<OperationCanceledException>("canceled before the name is looked up", check, () => TargetResolver.ResolveAsync(Fqdn, canceled.Token, new FakeDns()));
        await Expect<TimeoutException>("a name server that never answers", check,
            () => TargetResolver.ResolveAsync(Fqdn, default, new FakeDns { Never = true }, TimeSpan.FromMilliseconds(40)));

        var selected = new InventoryEndpoint(Fqdn, Ip);
        await TargetResolver.VerifyAsync(selected, default, new FakeDns());
        check("same address is still the target", true);
        check("moved name stops the work", (await Expect<InventoryNameException>("exception for a moved name", check,
            () => TargetResolver.VerifyAsync(selected, default, new FakeDns { Answers = [IPAddress.Parse("10.23.40.6")] })))?.Key == "TargetChanged");
        var none = new FakeDns();
        await TargetResolver.VerifyAsync(new(Ip.ToString(), Ip), default, none);
        check("an address needs no name server", none.Queries.Count + none.Ptrs.Count == 0);
    }

    internal static async Task<T?> Expect<T>(string name, Action<string, bool> check, Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T e) { check(name, true); return e; }
        check(name, false);
        return null;
    }

    private sealed class FakeDns : IInventoryDns
    {
        public IPAddress[] Answers { get; init; } = [Ip];
        public string[] Names { get; init; } = [Fqdn];
        public IPAddress? Other { get; init; }
        public bool Never { get; init; }
        public List<string> Queries { get; } = [];
        public List<IPAddress> Ptrs { get; } = [];
        public Task<IPAddress[]> ForwardAsync(string name, CancellationToken token)
        {
            Queries.Add(name);
            return Never ? new TaskCompletionSource<IPAddress[]>().Task : Task.FromResult(Other is not null && name.StartsWith("other.") ? [Other] : Answers);
        }
        public Task<string[]> ReverseAsync(IPAddress address, CancellationToken token)
        {
            Ptrs.Add(address);
            return Task.FromResult(Names);
        }
    }
}
