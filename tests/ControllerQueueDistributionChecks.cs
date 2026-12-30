using System.Collections.Concurrent;
using Sufficit.Telephony.Panel.Operations;

/// <summary>How much is asked of the voice servers, and how fresh the answer is.</summary>
static class ControllerQueueDistributionChecks
{
    private sealed class Pages : IQueueDiagnosticPages
    {
        public readonly ConcurrentDictionary<Guid, List<QueueDiagnosticCall>> Calls = new();
        public readonly ConcurrentQueue<(Guid Context, string Endpoint)> Requests = new();
        public int Running, Peak;
        public async Task<T> Read<T>(Guid context, Guid node, string endpoint, CancellationToken ct) where T : class
        {
            Requests.Enqueue((context, endpoint));
            lock (Calls) Peak = Math.Max(Peak, ++Running);
            await Task.Delay(5, ct);
            lock (Calls) Running--;
            if (endpoint.StartsWith("calls?")) return (T)(object)new QueueDiagnosticCalls(context, node, [.. Calls.GetValueOrDefault(context, [])], null);
            var visit = Guid.ParseExact(endpoint.Split('/')[1], "N");
            var call = Calls[context].Single(c => c.VisitId == visit);
            return (T)(object)new QueueDiagnosticEvents(context, node, visit, [new(1, call.EnteredAt, "offered", "6001", null), new(2, call.EnteredAt, "connected", "6001", null)], null, new(1, 1, 0, 0, true));
        }
        public int Take(string prefix) { var count = Requests.Count(r => r.Endpoint.StartsWith(prefix)); Requests.Clear(); return count; }
    }

    public static async Task Run(Action<bool, string> check)
    {
        var clock = new FakeClock { Now = new(2026, 12, 29, 15, 10, 0, TimeSpan.Zero) };
        var pages = new Pages(); var node = Guid.NewGuid();
        QueueBoardSample Company(int waiting = 0)
        {
            var (context, queue) = (Guid.NewGuid(), Guid.NewGuid());
            pages.Calls[context] = [new(Guid.NewGuid(), queue, "c", "completed", clock.Now.AddMinutes(-5), clock.Now.AddMinutes(-4), clock.Now.AddMinutes(-3))];
            return new("alpha", context, new(context.ToString("N"), node.ToString("N"), clock.Now, true, false, [new(queue.ToString("N"), "Sales", waiting, 0, null)]), true, node);
        }
        var companies = Enumerable.Range(0, 20).Select(_ => Company()).ToArray();
        var first = companies[0]; var queueId = first.Snapshot!.Queues[0].QueueId;
        var distribution = new ControllerQueueDistribution(pages, clock);

        var summary = await distribution.Read(companies, "", false, default);
        check(summary.Length == 20 && summary.All(r => r.Queues.Single() is { Title: "Sales" } q && q.Answered.Sum() == 1), "The ranking has the totals of every company");
        check(summary.Select(r => r.Queues[0].Account).SequenceEqual(companies.Select(c => c.ContextId.ToString("N"))), "Replies keep the order of the sources");
        check(pages.Requests.Count == 20 && pages.Peak is > 1 and <= ControllerQueueDistribution.Parallelism, "Totals need one request per company, few at a time");
        pages.Requests.Clear();

        var detail = await distribution.Read(companies, queueId, true, default);
        check(detail is [var only] && only.Members.Single().Interface == "6001" && only.Calls.Count == 1, "The chosen queue brings members and calls");
        check(pages.Requests.All(r => r.Context == first.ContextId) && pages.Requests.Count == 2, "Only the company of the chosen queue is asked");
        pages.Requests.Clear();

        clock.Now += TimeSpan.FromSeconds(5);
        await distribution.Read(companies, "", false, default);
        check(pages.Requests.IsEmpty, "Companies without calls in progress are not asked again at once");
        await distribution.Read(companies, queueId, true, default);
        check(pages.Take("calls?") == 1, "The chosen queue stays live");
        var ringing = first with { Snapshot = first.Snapshot with { Queues = [first.Snapshot.Queues[0] with { Waiting = 1 }] } };
        clock.Now += TimeSpan.FromSeconds(5);
        await distribution.Read([ringing, .. companies[1..]], "", false, default);
        check(pages.Take("calls?") == 1, "A company with a waiting call is read again");

        pages.Calls[first.ContextId].Add(new(Guid.NewGuid(), Guid.ParseExact(queueId, "N"), "d", "waiting", clock.Now, null, null));
        clock.Now += TimeSpan.FromSeconds(5);
        await distribution.Read([ringing], "", false, default);
        clock.Now += TimeSpan.FromSeconds(5);
        pages.Requests.Clear(); await distribution.Read([first], "", false, default);
        check(pages.Take("calls?") == 1, "A call that was in progress is followed to its end");

        clock.Now += TimeSpan.FromSeconds(31);
        await distribution.Read(companies, "", false, default);
        check(pages.Take("calls?") == 20, "Quiet companies are read again after the interval");
        clock.Now = new(2026, 12, 29, 15, 59, 55, TimeSpan.Zero); await distribution.Read(companies[1..], "", false, default); pages.Requests.Clear();
        clock.Now += TimeSpan.FromSeconds(6); await distribution.Read(companies[1..], "", false, default);
        check(pages.Take("calls?") == 19, "Nothing is reused across the turn of the hour");

        await distribution.Read(companies, Guid.NewGuid().ToString("N"), true, default);
        check(pages.Requests.Select(r => r.Context).Distinct().Count() == 20, "A queue no longer configured is looked for in every company");
    }
}
