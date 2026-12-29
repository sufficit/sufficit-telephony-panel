using Sufficit.Telephony.Panel.Operations;
using Sufficit.Telephony.Streaming;

static class QueueDistributionSessionChecks
{
    private const string Native = "google-voip|0007366500";

    private sealed class Source(DistributionReply data) : IQueueDistributionSource
    {
        public readonly List<string> Reads = [];
        public QueueConfigurationItem? Config;
        public Guid? ConfigOwner;
        public Task<DistributionReply> Read(Guid? context, string node, string queue, bool summary, CancellationToken ct, string search = "")
        {
            Reads.Add(summary ? "summary" : node + "|" + queue);
            var reply = QueueDistributionView.Filter(data, node, search, queue);
            if (summary) { reply.Members.Clear(); reply.Calls.Clear(); }
            return Task.FromResult(reply);
        }
        public Task<QueueConfigurationItem?> Configuration(Guid context, string node, string queueId, CancellationToken ct) { ConfigOwner = context; return Task.FromResult(Config); }
        public Task<QueueShiftView[]> Shifts(Guid context, string node, string queueId, IReadOnlyList<QueueConfigShift> shifts, CancellationToken ct) =>
            Task.FromResult(shifts.Select(s => new QueueShiftView(s, false, null, [], [])).ToArray());
    }

    public static async Task Run(Action<bool, string> check)
    {
        var data = QueueDistributionFixture.Create(DateTimeOffset.UtcNow);
        var (owner, queueId) = (Guid.NewGuid(), Guid.NewGuid().ToString("N"));
        var controlled = data.Queues[0].Clone(); controlled.Queue = queueId; controlled.Node = "eveo-voip"; controlled.Account = owner.ToString("N"); controlled.Title = "Controlled";
        data.Queues.Add(controlled);
        var source = new Source(data) { Config = new(queueId, "Controlled", true, 0, 0, "ring_all", 0, 20, 0, null, null, [new("Day", "08:00", "18:00", [1])]) };
        var session = new QueueDistributionSession(source, CancellationToken.None);
        var all = new QueueDistributionFilter(null, "", "", "");
        async Task Load(QueueDistributionFilter filter) { source.Reads.Clear(); await session.Load(filter); session.Rebuild(filter); }

        await Load(all);
        check(source.Reads.SequenceEqual(["summary"]) && session is { ActiveKey: "", Detail: null, Ranking.Length: > 1, Extensions.Length: 0 }, "The ranking needs only the summary");

        session.SelectedKey = Native; await Load(all);
        check(source.Reads.SequenceEqual(["summary", Native]) && session.ActiveKey == Native && session.Detail?.Members.Length > 0, "A chosen queue reads its detail");
        check(session.Queues.Length == 3 && session.Config is null && source.ConfigOwner is null, "The other queues stay selectable; a native queue has no configuration");
        check(session.Extensions.Contains("0007366001") && session.Short("Local/0007366001@from-queue/n") == "6001", "Chips keep at least four digits");
        var entered = session.Detail!.Queue.Entered;
        source.Reads.Clear(); session.Window = 1; session.Rebuild(all);
        check(source.Reads.Count == 0 && session.Detail!.Queue.EnteredByHour.Length == 1 && session.Detail.Queue.Entered <= entered, "Another period needs no read");
        session.Window = 24;

        session.SelectedKey = "eveo-voip|" + queueId; await Load(all);
        check(source.ConfigOwner == owner && session.Config?.Title == "Controlled" && session.Shifts.Length == 1, "A controlled queue brings configuration and shifts of its company");
        session.SelectedKey = "eveo-voip|gone"; await Load(all);
        check(session is { ActiveKey: "", SelectedKey: "eveo-voip|gone", Config: null, Shifts.Length: 0 }, "A queue without data falls back to the ranking and keeps the choice");

        session.SelectedKey = ""; var byId = all with { QueueId = queueId }; await Load(byId);
        check(session.ActiveKey == "eveo-voip|" + queueId && session.Queues.Length == 1, "The queue of the address is focused");
        await Load(all with { Search = "Controlled" });
        check(session.ActiveKey == "eveo-voip|" + queueId, "A single search result is focused");
        await Load(all with { Search = "nothing like this" });
        check(session is { ActiveKey: "", Queues.Length: 0, Detail: null }, "No result");

        session.Clear();
        check(session.Reply is null && session.Detail is null, "Nothing of the previous filters stays");
        session.SelectedKey = Native; session.LoadPreview(all, DateTimeOffset.UtcNow); session.Rebuild(all);
        check(session.ActiveKey == Native && session.Detail is not null && session.Shifts.Length > 0, "The preview follows the same choice");
    }
}
