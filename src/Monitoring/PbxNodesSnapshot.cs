namespace Sufficit.Telephony.Panel.Monitoring;
public sealed record PbxNodesSnapshot(DateTimeOffset FetchedAt, IReadOnlyList<NodeSnapshot> Nodes, IReadOnlyList<PanelAlert> Alerts, string? Error);
