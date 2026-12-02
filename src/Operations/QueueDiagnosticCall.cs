namespace Sufficit.Telephony.Panel.Operations;

public sealed record QueueDiagnosticCall(Guid VisitId, Guid QueueId, string ChannelId, string Status, DateTimeOffset EnteredAt, DateTimeOffset? AnsweredAt, DateTimeOffset? EndedAt, QueueCallProgress? Progress = null);
