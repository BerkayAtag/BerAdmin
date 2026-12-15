using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using BerAdmin.Core;

internal static class InventoryChecks
{
    private static readonly MachineInventory Sample = new("Windows QA", "10.0.12345", "2026-01-02T03:04:05Z",
        ["QA CPU"], 34359738368UL, [new DiskVolume("C:", 1099511627776UL, 549755813888UL)]);

    public static async Task RunAsync(Action<string, bool> check)
    {
        const string fqdn = "qa.example.test";
        var ip = IPAddress.Parse("10.23.40.5");
        var provider = new FakeProvider();
        var dns = new FakeDns();

        foreach (var input in new[] { "QA.Example.Test.", ip.ToString(), "[fd00::5]" })
        {
            var address = input.StartsWith('[') ? IPAddress.Parse("fd00::5") : ip;
            var resolver = new FakeDns { Answers = [address], Names = ["QA.Example.Test."] };
            var result = await InventoryReader.ReadAsync(input, true, provider, default, dns: resolver);
            var endpoint = provider.Endpoints.Last();
            check("inventory canonical " + input, result == Sample && endpoint.Fqdn == fqdn && endpoint.Address.Equals(address));
            check("inventory absolute DNS " + input, resolver.Queries.Count > 0 && resolver.Queries.All(q => q == fqdn + "."));
            if (input != "QA.Example.Test.")
                check("inventory reverse IP " + input, resolver.Ptrs.SequenceEqual([address]));
        }

        foreach (var (input, authorized) in new[] { ("10.23.40.5", false), ("lab", true),
            ("192.0.2.1", true), ("2001:db8::1", true), ("10.0.0.1/24", true) })
        {
            int before = provider.Endpoints.Count;
            await ExpectAsync<ArgumentException>("inventory rejects " + input, check,
                () => InventoryReader.ReadAsync(input, authorized, provider, default, dns: dns));
            check("rejection skips DNS and provider " + input, provider.Endpoints.Count == before && dns.Queries.Count + dns.Ptrs.Count == 0);
        }
        foreach (var (input, resolver, reason, expectedKey) in new[] {
            (fqdn, new FakeDns { Answers = [] }, "no address", "InventoryDns"),
            (fqdn, new FakeDns { Answers = [ip, IPAddress.Parse("10.23.40.6")] }, "ambiguous forward", "InventoryDns"),
            (fqdn, new FakeDns { Answers = [IPAddress.Parse("192.0.2.1")] }, "public answer", "InvOutside"),
            (ip.ToString(), new FakeDns { Names = [] }, "no PTR", "PtrInvalid"),
            (ip.ToString(), new FakeDns { Names = ["qa.example.test", "other.example.test"] }, "multiple PTR", "PtrInvalid"),
            (ip.ToString(), new FakeDns { Answers = [IPAddress.Parse("10.23.40.6")] }, "PTR forward mismatch", "PtrMismatch"),
            (ip.ToString(), new FakeDns { Names = ["short"] }, "short PTR", "PtrInvalid")
        })
        {
            int before = provider.Endpoints.Count;
            try
            {
                await InventoryReader.ReadAsync(input, true, provider, default, dns: resolver);
                check("reject " + reason, false);
            }
            catch (InventoryNameException e)
            {
                check("reject " + reason, e.Key == expectedKey && before == provider.Endpoints.Count);
            }
        }

        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        int calls = provider.Endpoints.Count;
        await ExpectAsync<OperationCanceledException>("inventory pre-canceled", check,
            () => InventoryReader.ReadAsync(fqdn, true, provider, canceled.Token, dns: dns));
        check("canceled inventory skips DNS and provider", calls == provider.Endpoints.Count && dns.Queries.Count + dns.Ptrs.Count == 0);
        var failure = new InvalidOperationException("test provider");
        await ExpectAsync<InvalidOperationException>("inventory provider failure", check,
            () => InventoryReader.ReadAsync(fqdn, true, new FakeProvider { Error = failure }, default, dns: dns));

        var pending = new FakeProvider { Wait = true };
        using var caller = new CancellationTokenSource();
        var reading = InventoryReader.ReadAsync(fqdn, true, pending, caller.Token, dns: dns);
        await pending.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        caller.Cancel();
        try
        {
            await ExpectAsync<OperationCanceledException>("inventory cancellation in flight", check,
                () => reading.WaitAsync(TimeSpan.FromSeconds(3)));
        }
        finally { pending.Release.TrySetResult(); }
        check("late inventory result discarded", reading.IsCanceled);
        var deadline = new FakeProvider { Wait = true };
        try
        {
            await ExpectAsync<TimeoutException>("inventory deadline", check,
                () => InventoryReader.ReadAsync(fqdn, true, deadline, default, TimeSpan.FromMilliseconds(40), dns));
        }
        finally { deadline.Release.TrySetResult(); }

        var json = JsonSerializer.Serialize(Sample);
        var parsed = MachineInventory.Parse(json);
        check("inventory JSON identity", parsed.Windows == Sample.Windows && parsed.Version == Sample.Version);
        check("inventory JSON boot UTC", DateTimeOffset.Parse(parsed.LastBootUtc) == DateTimeOffset.Parse(Sample.LastBootUtc));
        check("inventory JSON CPU", parsed.Cpu.SequenceEqual(Sample.Cpu));
        check("inventory JSON 64-bit counts", parsed.RamBytes == Sample.RamBytes && parsed.Disks.SequenceEqual(Sample.Disks));

        foreach (var invalid in new[] { "{malformed", "{}", "[]", "null", Without(json, "Cpu"),
            Replace(json, "RamBytes", -1), Replace(json, "Disks", "bad") })
            await ExpectAsync<FormatException>("inventory rejects malformed payload", check,
                () => Task.FromResult(MachineInventory.Parse(invalid)));
    }

    private static string Without(string json, string property)
    {
        var obj = JsonNode.Parse(json)!.AsObject();
        obj.Remove(property);
        return obj.ToJsonString();
    }
    private static string Replace(string json, string property, JsonNode? value)
    {
        var obj = JsonNode.Parse(json)!.AsObject();
        obj[property] = value;
        return obj.ToJsonString();
    }

    private static async Task ExpectAsync<T>(string name, Action<string, bool> check, Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T) { check(name, true); return; }
        check(name, false);
    }

    private sealed class FakeDns : IInventoryDns
    {
        public IPAddress[] Answers { get; init; } = [IPAddress.Parse("10.23.40.5")];
        public string[] Names { get; init; } = ["qa.example.test"];
        public List<string> Queries { get; } = [];
        public List<IPAddress> Ptrs { get; } = [];
        public Task<IPAddress[]> ForwardAsync(string name, CancellationToken token)
        {
            Queries.Add(name);
            return Task.FromResult(Answers);
        }
        public Task<string[]> ReverseAsync(IPAddress address, CancellationToken token)
        {
            Ptrs.Add(address);
            return Task.FromResult(Names);
        }
    }
    private sealed class FakeProvider : IInventoryProvider
    {
        public List<InventoryEndpoint> Endpoints { get; } = [];
        public bool Wait { get; init; }
        public Exception? Error { get; init; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<MachineInventory> ReadAsync(InventoryEndpoint endpoint, CancellationToken cancellation)
        {
            Endpoints.Add(endpoint);
            Started.TrySetResult();
            if (Error is not null) throw Error;
            // Simulate a provider that ignores cancellation and completes after the caller exits.
            if (Wait) await Release.Task;
            return Sample;
        }
    }
}
