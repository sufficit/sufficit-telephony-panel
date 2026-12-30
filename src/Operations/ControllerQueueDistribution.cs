using System.Collections.Concurrent;
using Sufficit.Telephony.Streaming;

namespace Sufficit.Telephony.Panel.Operations;

/// <summary>
/// Queue distribution for queues run by the Queue controller (sufficit-ari). Those queues do not use
/// app_queue, so the collector never sees AgentCalled/AgentConnect for them; instead the controller
/// already persists per-offer events (offered, ringing, connected, offer_finished). This class reads the
/// last 24 hours through the existing diagnostics API and shapes them like the collector's reply.
/// There is one source per company and node, more than a thousand in the view of every company, so a source
/// without calls in progress is read less often and the events of each call only when members are needed.
/// Callers must authorize the companies before calling <see cref="Read"/>.
/// </summary>
public sealed class ControllerQueueDistribution(IQueueDiagnosticPages reader, TimeProvider clock)
{
    /// <summary>Requests at the same time, for every user together: the controllers run on the voice servers.</summary>
    public const int Parallelism = 4;
    private const int PageLimit = 100, MaxPages = 20, MaxEventPages = 5, VisitCacheLimit = 5000;
    private static readonly TimeSpan Busy = TimeSpan.FromSeconds(4), Quiet = TimeSpan.FromSeconds(30);

    private sealed class Source
    {
        public readonly SemaphoreSlim Gate = new(1, 1);
        public DateTimeOffset At;
        public DistributionReply? Reply;
        public bool Members, InProgress;
    }
    private readonly ConcurrentDictionary<(Guid Context, Guid Node), Source> sources = new();
    /// <summary>Events of finished visits, which never change.</summary>
    private readonly ConcurrentDictionary<Guid, QueueDiagnosticEvent[]> finished = new();

    /// <summary>One reply per source, in the order given.</summary>
    /// <param name="queue">Queue id ("N") when only one matters: just the company that has it is read.</param>
    /// <param name="members">Members and calls too, which needs the events of each call; otherwise the queue totals are enough.</param>
    public async Task<DistributionReply[]> Read(IEnumerable<QueueBoardSample> samples, string queue, bool members, CancellationToken ct)
    {
        var selected = samples.Where(s => s.NodeId != Guid.Empty).DistinctBy(s => (s.ContextId, s.NodeId)).ToArray();
        // A queue removed today is in no snapshot, but still has calls: then every source is asked.
        if (queue.Length > 0 && selected.Where(s => s.Snapshot?.Queues.Any(q => q.QueueId == queue) == true).ToArray() is { Length: > 0 } owners) selected = owners;
        var replies = new DistributionReply[selected.Length];
        await Parallel.ForEachAsync(Enumerable.Range(0, selected.Length), new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = ct },
            async (i, token) => replies[i] = await Read(selected[i], members, token));
        return replies;
    }

    private async Task<DistributionReply> Read(QueueBoardSample sample, bool members, CancellationToken ct)
    {
        var source = sources.GetOrAdd((sample.ContextId, sample.NodeId), _ => new());
        await source.Gate.WaitAsync(ct);
        try
        {
            var now = clock.GetUtcNow();
            var active = source.InProgress || sample.Snapshot is { } live && (live.Visits is { Length: > 0 } || live.Queues.Any(q => q.Waiting + q.Connected > 0));
            // Buckets follow the clock, so nothing is reused across the turn of the hour.
            if (source.Reply is { } known && (source.Members || !members) && now - source.At < (active || members ? Busy : Quiet)
                && now.ToUnixTimeSeconds() / 3600 == source.At.ToUnixTimeSeconds() / 3600) return known;
            var calls = await Calls(sample, now, ct);
            var events = new Dictionary<Guid, QueueDiagnosticEvent[]>();
            if (members) foreach (var call in calls) events[call.VisitId] = await Events(sample, call, ct);
            var titles = (sample.Snapshot?.Queues ?? []).Where(q => Guid.TryParse(q.QueueId, out _))
                .GroupBy(q => Guid.Parse(q.QueueId)).ToDictionary(g => g.Key, g => g.First().Title);
            source.Reply = Build(sample.ContextId, sample.Node, calls, events, titles, now);
            source.At = now; source.Members = members; source.InProgress = calls.Any(c => c.EndedAt is null);
            return source.Reply;
        }
        finally { source.Gate.Release(); }
    }

    private async Task<List<QueueDiagnosticCall>> Calls(QueueBoardSample sample, DateTimeOffset now, CancellationToken ct)
    {
        var from = now.AddHours(-QueueDistribution.Hours).AddMinutes(1);
        var calls = new List<QueueDiagnosticCall>();
        string? cursor = null;
        for (var page = 0; page < MaxPages; page++)
        {
            var path = $"calls?from={Uri.EscapeDataString(from.ToString("O"))}&until={Uri.EscapeDataString(now.ToString("O"))}&limit={PageLimit}";
            if (cursor is not null) path += "&cursor=" + Uri.EscapeDataString(cursor);
            var result = await reader.Read<QueueDiagnosticCalls>(sample.ContextId, sample.NodeId, path, ct);
            calls.AddRange(result.Items);
            if ((cursor = result.NextCursor) is null) break;
        }
        return calls;
    }

    private async Task<QueueDiagnosticEvent[]> Events(QueueBoardSample sample, QueueDiagnosticCall call, CancellationToken ct)
    {
        if (finished.TryGetValue(call.VisitId, out var known)) return known;
        var items = new List<QueueDiagnosticEvent>();
        long after = 0;
        for (var page = 0; page < MaxEventPages; page++)
        {
            var result = await reader.Read<QueueDiagnosticEvents>(sample.ContextId, sample.NodeId, $"calls/{call.VisitId:N}/events?after={after}&limit=100", ct);
            items.AddRange(result.Items);
            if (result.NextCursor is not { } next) break;
            after = next;
        }
        if (call.EndedAt is not null)
        {
            if (finished.Count >= VisitCacheLimit) finished.Clear();
            finished[call.VisitId] = [.. items];
        }
        return [.. items];
    }

    private sealed class Attempt
    {
        public required string Extension;
        public DateTimeOffset OfferedAt;
        public DateTimeOffset? RangAt;
        public string Outcome = "ringing";
        public long RingSeconds, TalkSeconds;
    }

    /// <summary>Pure shaping of controller calls and per-offer events into hourly buckets (oldest first, last = current hour).</summary>
    public static DistributionReply Build(Guid context, string node, IEnumerable<QueueDiagnosticCall> calls,
        IReadOnlyDictionary<Guid, QueueDiagnosticEvent[]> events, IReadOnlyDictionary<Guid, string> titles, DateTimeOffset now)
    {
        var account = context.ToString("N");
        var currentHour = now.ToUnixTimeSeconds() / 3600;
        int? Slot(DateTimeOffset at) { var offset = currentHour - at.ToUnixTimeSeconds() / 3600; return offset is >= 0 and < QueueDistribution.Hours ? (int)(QueueDistribution.Hours - 1 - offset) : null; }
        static long Seconds(DateTimeOffset? end, DateTimeOffset? start) => end is { } e && start is { } s && e > s ? (long)(e - s).TotalSeconds : 0;
        var queueStats = new Dictionary<Guid, QueueStat>();
        var memberStats = new Dictionary<(Guid, string), MemberStat>();
        QueueStat QueueFor(Guid id)
        {
            if (queueStats.TryGetValue(id, out var stat)) return stat;
            stat = new QueueStat { Node = node, Queue = id.ToString("N"), Account = account, Title = titles.GetValueOrDefault(id, "") };
            foreach (var list in new[] { stat.Entered, stat.Answered, stat.Abandoned, stat.WaitSeconds }) list.AddRange(new long[QueueDistribution.Hours]);
            return queueStats[id] = stat;
        }
        MemberStat MemberFor(Guid queue, string extension)
        {
            if (memberStats.TryGetValue((queue, extension), out var stat)) return stat;
            stat = new MemberStat { Node = node, Queue = queue.ToString("N"), Account = account, Interface = extension };
            foreach (var list in new[] { stat.Offered, stat.Answered, stat.Missed, stat.Unavailable, stat.Busy, stat.RingSeconds, stat.TalkSeconds }) list.AddRange(new long[QueueDistribution.Hours]);
            return memberStats[(queue, extension)] = stat;
        }
        var reply = new DistributionReply { NowMs = now.ToUnixTimeMilliseconds(), StartedAtMs = now.AddHours(-QueueDistribution.Hours).ToUnixTimeMilliseconds() };
        foreach (var call in calls.OrderByDescending(c => c.EnteredAt))
        {
            var queue = QueueFor(call.QueueId);
            var outcome = call.AnsweredAt is not null ? "answered" : call.Status == "abandoned" ? "abandoned" : call.EndedAt is not null ? "left" : "waiting";
            var wait = Seconds(call.AnsweredAt ?? call.EndedAt, call.EnteredAt);
            if (Slot(call.EnteredAt) is { } entered)
            {
                queue.Entered[entered]++;
                if (outcome == "answered") { queue.Answered[entered]++; queue.WaitSeconds[entered] += wait; }
                if (outcome == "abandoned") { queue.Abandoned[entered]++; queue.WaitSeconds[entered] += wait; }
            }
            var attempts = new List<Attempt>();
            foreach (var item in events.GetValueOrDefault(call.VisitId, []).OrderBy(e => e.Id))
            {
                if (string.IsNullOrWhiteSpace(item.Extension)) continue;
                var attempt = attempts.LastOrDefault(a => a.Extension == item.Extension);
                switch (item.Kind)
                {
                    case "offered":
                        attempts.Add(new Attempt { Extension = item.Extension, OfferedAt = item.OccurredAt });
                        break;
                    case "ringing" when attempt is not null:
                        attempt.RangAt ??= item.OccurredAt;
                        break;
                    case "connected" when attempt is not null:
                        attempt.Outcome = "answered";
                        attempt.RingSeconds = Seconds(item.OccurredAt, attempt.RangAt);
                        attempt.TalkSeconds = Seconds(call.EndedAt, call.AnsweredAt ?? item.OccurredAt);
                        break;
                    case "offer_finished" when attempt is { Outcome: "ringing" }:
                        // channel_ended: the member's leg hung up before answering. Within 2 s of dialing it failed
                        // (unregistered/offline, like the collector's zero ring time); later it rang and was declined.
                        if (item.Reason == "channel_ended" && attempt.RangAt is { } rang)
                        {
                            var ring = Seconds(item.OccurredAt, rang);
                            attempt.Outcome = ring < 2 ? "unavailable" : "no-answer";
                            if (ring >= 2) attempt.RingSeconds = ring;
                            break;
                        }
                        // The controller reports the dial result: BUSY (device busy / rejected), NOANSWER and ring
                        // timeouts (rang), subscriber_absent / congestion / transport (offline or unreachable).
                        attempt.Outcome = item.Reason switch
                        {
                            "BUSY" => "busy",
                            "NOANSWER" or "no_answer_or_busy" or "ring_timeout" => "no-answer",
                            "subscriber_absent" or "CHANUNAVAIL" or "CONGESTION" or "transport_failure" or "agent_media_failed" or "offer_expired_before_dial" => "unavailable",
                            _ when attempt.RangAt is null => "unavailable",
                            _ => outcome == "answered" ? "other-answered" : "caller-hangup",
                        };
                        if (attempt.Outcome == "no-answer") attempt.RingSeconds = Seconds(item.OccurredAt, attempt.RangAt);
                        break;
                }
            }
            var trace = new CallTrace { Node = node, Queue = queue.Queue, Account = account, Uniqueid = call.VisitId.ToString("N"),
                EnteredMs = call.EnteredAt.ToUnixTimeMilliseconds(), Outcome = outcome, WaitSeconds = wait };
            foreach (var attempt in attempts.Where(a => a.Outcome == "ringing" && outcome != "waiting"))
                attempt.Outcome = outcome == "answered" ? "other-answered" : "caller-hangup";
            // Ringall retries offer every member again each cycle: fold them into one result per member per call
            // (answered > rang and not answered > only fast failures > someone else answered / caller left).
            static int Rank(string o) => o switch { "answered" => 5, "no-answer" => 4, "busy" => 3, "unavailable" => 2, _ => 1 };
            var folded = attempts.GroupBy(a => a.Extension).Select(g =>
            {
                var best = g.OrderByDescending(a => Rank(a.Outcome)).ThenByDescending(a => a.RingSeconds).First();
                return (Attempt: new Attempt { Extension = g.Key, OfferedAt = g.Min(a => a.OfferedAt), Outcome = best.Outcome,
                    RingSeconds = g.Max(a => a.RingSeconds), TalkSeconds = g.Max(a => a.TalkSeconds) }, Cycles: g.Count());
            }).ToList();
            foreach (var (attempt, cycles) in folded)
            {
                trace.Attempts.Add(new CallAttempt { Interface = attempt.Extension, CalledMs = attempt.OfferedAt.ToUnixTimeMilliseconds(),
                    Outcome = attempt.Outcome, RingSeconds = attempt.RingSeconds, TalkSeconds = attempt.TalkSeconds, Cycles = cycles });
                if (Slot(attempt.OfferedAt) is not { } slot) continue;
                var member = MemberFor(call.QueueId, attempt.Extension);
                member.Offered[slot]++;
                switch (attempt.Outcome)
                {
                    case "answered":
                        member.Answered[slot]++; member.RingSeconds[slot] += attempt.RingSeconds; member.TalkSeconds[slot] += attempt.TalkSeconds;
                        member.LastAnsweredMs = Math.Max(member.LastAnsweredMs, (call.AnsweredAt ?? attempt.OfferedAt).ToUnixTimeMilliseconds());
                        break;
                    case "no-answer": member.Missed[slot]++; member.RingSeconds[slot] += attempt.RingSeconds; break;
                    case "unavailable": member.Unavailable[slot]++; break;
                    case "busy": member.Busy[slot]++; break;
                }
            }
            if (reply.Calls.Count < 500) reply.Calls.Add(trace);
        }
        reply.Queues.AddRange(queueStats.Values);
        reply.Members.AddRange(memberStats.Values);
        return reply;
    }
}
