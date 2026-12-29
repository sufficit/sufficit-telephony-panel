namespace Sufficit.Telephony.Panel.Monitoring;

/// <summary>Readings shown in "Infrastructure and history".</summary>
public interface IPbxMetricsSource
{
    Task<PbxNodesSnapshot> ReadAsync(CancellationToken ct);
    Task<HistorySeries> HistoryAsync(string node, string metric, int hours, CancellationToken ct);
}
