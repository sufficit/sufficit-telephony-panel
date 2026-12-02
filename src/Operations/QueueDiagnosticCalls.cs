namespace Sufficit.Telephony.Panel.Operations;

public sealed record QueueDiagnosticCalls(Guid ContextId, Guid NodeId, QueueDiagnosticCall[] Items, string? NextCursor, QueueDiagnosticHealth? Health = null);
