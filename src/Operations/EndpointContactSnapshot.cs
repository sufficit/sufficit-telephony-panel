namespace Sufficit.Telephony.Panel.Operations;

public sealed record EndpointContactSnapshot(Guid ContextId, Guid EndpointId, DateTimeOffset CheckedAt,
    EndpointContact[] Contacts, bool CanDiscard);
