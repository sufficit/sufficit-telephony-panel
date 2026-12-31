namespace Sufficit.Telephony.Panel.Operations;

/// <summary>Tells a quiet queue page from one that stopped receiving readings.</summary>
/// <param name="OldestReading">Of the servers that answer, the one that is furthest behind; without any, the last reading known.</param>
/// <param name="Missing">Servers without a current reading.</param>
public sealed record QueueFreshness(string State, DateTimeOffset? OldestReading, string[] Missing)
{
    public const string Live = "live", Partial = "partial", Stopped = "stopped";

    /// <summary>Null before the first reading or without any configured server.</summary>
    public static QueueFreshness? Build(IEnumerable<QueueBoardSample> samples, DateTimeOffset now)
    {
        var nodes = samples.GroupBy(s => s.Node).Select(g => (Node: g.Key,
            Current: g.All(s => s.Available && s.Snapshot?.Fresh(now) == true),
            At: g.Max(s => s.Snapshot?.ObservedAt))).ToArray();
        if (nodes.Length == 0) return null;
        var current = nodes.Where(n => n.Current).ToArray();
        return new(current.Length == nodes.Length ? Live : current.Length > 0 ? Partial : Stopped,
            current.Length > 0 ? current.Min(n => n.At) : nodes.Max(n => n.At),
            nodes.Where(n => !n.Current).Select(n => n.Node).Order().ToArray());
    }

    public int Age(DateTimeOffset now) => OldestReading is { } at ? Math.Max(0, (int)(now - at).TotalSeconds) : 0;
}
