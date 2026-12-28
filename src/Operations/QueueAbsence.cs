namespace Sufficit.Telephony.Panel.Operations;

/// <summary>One stretch without a registered device, as noticed by the queues of a voice node.</summary>
public sealed record QueueAbsencePeriod(string Node, DateTimeOffset From, DateTimeOffset? Until)
{
    /// <summary>
    /// Changes reported by the queue controller (agent_absent / agent_reachable) as periods. A repeated absence keeps
    /// the first time; a return without a known absence says nothing about when it started and is ignored.
    /// </summary>
    public static IEnumerable<QueueAbsencePeriod> Build(string node, IEnumerable<QueueDiagnosticEvent> events)
    {
        DateTimeOffset? from = null;
        foreach (var item in events.OrderBy(e => e.Id))
        {
            if (item.Kind == "agent_absent") from ??= item.OccurredAt;
            else if (item.Kind == "agent_reachable" && from is { } start)
            {
                yield return new(node, start, item.OccurredAt);
                from = null;
            }
        }
        if (from is { } open) yield return new(node, open, null);
    }
}

/// <summary>Newest first. <see cref="Unavailable"/> names the nodes that could not be read completely.</summary>
public sealed record QueueAbsenceHistory(QueueAbsencePeriod[] Periods, string[] Unavailable);
