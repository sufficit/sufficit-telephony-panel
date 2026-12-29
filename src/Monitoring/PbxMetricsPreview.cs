namespace Sufficit.Telephony.Panel.Monitoring;

/// <summary>Development fixture: synthetic readings, no server is queried.</summary>
public sealed class PbxMetricsPreview : IPbxMetricsSource
{
    public Task<PbxNodesSnapshot> ReadAsync(CancellationToken ct) => Task.FromResult(new PbxNodesSnapshot(DateTimeOffset.UtcNow,
        PbxNodes.Ids.Select((id, i) => new NodeSnapshot(id, PbxNodes.DisplayName(id), true, true, 12, 18 + i * 31, 36 + i * 62, (410 + i * 330) * 1048576, 84 + i * 20, 0, 0, 0, null, DateTimeOffset.UtcNow.AddSeconds(-12))).ToArray(), [], null));

    public Task<HistorySeries> HistoryAsync(string node, string metric, int hours, CancellationToken ct)
    {
        var end = DateTimeOffset.UtcNow;
        return Task.FromResult(new HistorySeries(end.AddHours(-hours), end,
            Enumerable.Range(0, 61).Select(i => new HistoryPoint(end.AddMinutes(i - 60), 14 + Math.Sin(i / 7.0) * 7)).ToArray()));
    }
}
