using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using BerAdmin.Core;

internal static class ListChecks
{
    private const string Host = "qa.example.test";
    private static readonly IPAddress Address = IPAddress.Parse("10.42.0.1");

    public static async Task RunAsync(Action<string, bool> check)
    {
        foreach (var kind in Enum.GetValues<ListKind>())
        {
            var provider = new FakeProvider();
            var dns = new FakeDns();
            var page = await InventoryReader.ReadListAsync(Host, true, kind, provider, default, dns: dns);
            check(kind + " reader dispatch", page.Kind == kind && provider.Calls.Single() == (new InventoryEndpoint(Host, Address), kind));
            check(kind + " DNS validation", dns.Names.SequenceEqual([Host + "."]));

            var deniedDns = new FakeDns();
            var denied = new FakeProvider();
            await ExpectAsync<ArgumentException>(kind + " requires consent", check,
                () => InventoryReader.ReadListAsync(Host, false, kind, denied, default, dns: deniedDns));
            check(kind + " no I/O when denied", denied.Calls.Count == 0 && deniedDns.Names.Count == 0);

            var error = new FakeProvider { Error = new InvalidOperationException("Test provider failed") };
            await ExpectAsync<InvalidOperationException>(kind + " provider failure", check,
                () => InventoryReader.ReadListAsync(Host, true, kind, error, default, dns: dns));

            using var cancel = new CancellationTokenSource();
            var slow = new FakeProvider { Hold = true };
            var pending = InventoryReader.ReadListAsync(Host, true, kind, slow, cancel.Token, dns: dns);
            await slow.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
            cancel.Cancel();
            try
            {
                await ExpectAsync<OperationCanceledException>(kind + " cancellation", check,
                    () => pending.WaitAsync(TimeSpan.FromSeconds(3)));
            }
            finally { slow.Release.TrySetResult(); }
            check(kind + " late result discarded", pending.IsCanceled);

            var empty = ListPage.Parse(kind, Payload(kind, 0));
            check(kind + " empty page", empty.Rows.Length == 0 && !empty.Truncated);
            var boundary = ListPage.Parse(kind, Payload(kind, 100, true));
            check(kind + " row cap", boundary.Kind == kind && boundary.Rows.Length == 100 && boundary.Truncated);
            var mismatched = kind == ListKind.Processes ? ListKind.Services : ListKind.Processes;
            await RejectJson(kind, Payload(mismatched, 1), "wrong module", check);
            await RejectJson(kind, Payload(kind, 101, true), "over cap", check);
        }

        var template = Payload(ListKind.Services, 1);
        foreach (var key in new[] { "Kind", "Truncated", "Rows" })
        {
            var obj = JsonNode.Parse(template)!.AsObject();
            obj.Remove(key);
            await RejectJson(ListKind.Services, obj.ToJsonString(), "missing " + key, check);
        }
        foreach (var key in new[] { "Name", "Detail", "Extra" })
        {
            var obj = JsonNode.Parse(template)!.AsObject();
            obj["Rows"]![0]!.AsObject().Remove(key);
            await RejectJson(ListKind.Services, obj.ToJsonString(), "missing row " + key, check);
        }
        foreach (var invalid in new[] { "{", "null", "[]", """{"Kind":"Services","Truncated":"false","Rows":[]}""",
            """{"Kind":"Services","Truncated":false,"Rows":[null]}""",
            """{"Kind":"Services","Truncated":false,"Rows":[{"Name":"S","Detail":null,"Extra":""}]}""" })
            await RejectJson(ListKind.Services, invalid, "malformed JSON or shape", check);

        var invalidDns = new FakeDns { Answers = [] };
        var skipped = new FakeProvider();
        await ExpectAsync<InventoryNameException>("list unresolved target", check,
            () => InventoryReader.ReadListAsync(Host, true, ListKind.Applications, skipped, default, dns: invalidDns));
        check("unresolved list skips provider", skipped.Calls.Count == 0);

        using var prior = new CancellationTokenSource();
        prior.Cancel();
        var priorDns = new FakeDns();
        await ExpectAsync<OperationCanceledException>("list pre-canceled", check,
            () => InventoryReader.ReadListAsync(Host, true, ListKind.Applications, skipped, prior.Token, dns: priorDns));
        check("list pre-cancellation skips all I/O", skipped.Calls.Count == 0 && priorDns.Names.Count == 0);

        var deadline = new FakeProvider { Hold = true };
        try
        {
            await ExpectAsync<TimeoutException>("list deadline", check, () => InventoryReader.ReadListAsync(
                Host, true, ListKind.Services, deadline, default, TimeSpan.FromMilliseconds(50), new FakeDns()));
        }
        finally { deadline.Release.TrySetResult(); }
    }

    private static string Payload(ListKind kind, int count, bool truncated = false) =>
        JsonSerializer.Serialize(new { Kind = kind.ToString(), Truncated = truncated,
            Rows = Enumerable.Range(1, count).Select(i => new { Name = "Item " + i, Detail = "", Extra = "" }) });

    private static Task RejectJson(ListKind kind, string json, string reason, Action<string, bool> check) =>
        ExpectAsync<FormatException>(kind + " rejects " + reason, check, () => Task.FromResult(ListPage.Parse(kind, json)));

    private static async Task ExpectAsync<T>(string name, Action<string, bool> check, Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T) { check(name, true); return; }
        check(name, false);
    }

    private sealed class FakeDns : IInventoryDns
    {
        public IPAddress[] Answers { get; init; } = [Address];
        public List<string> Names { get; } = [];
        public Task<IPAddress[]> ForwardAsync(string name, CancellationToken token)
        {
            Names.Add(name);
            return Task.FromResult(Answers);
        }
        public Task<string[]> ReverseAsync(IPAddress address, CancellationToken token) =>
            throw new InvalidOperationException("Unexpected PTR operation for FQDN");
    }

    private sealed class FakeProvider : IListProvider
    {
        public List<(InventoryEndpoint, ListKind)> Calls { get; } = [];
        public Exception? Error { get; init; }
        public bool Hold { get; init; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<ListPage> ReadListAsync(InventoryEndpoint endpoint, ListKind kind, CancellationToken cancellation)
        {
            Calls.Add((endpoint, kind));
            Started.TrySetResult();
            if (Error is not null) throw Error;
            if (Hold) await Release.Task;
            return new ListPage(kind, false, []);
        }
    }
}
