using System.Text.Json;

namespace Sufficit.Telephony.Panel.Operations;

public sealed partial class OperationsApi
{
    private static string ContactsPath(EndpointContactTarget target, string suffix = "")
    {
        if (target.ContextId == Guid.Empty || target.EndpointId == Guid.Empty)
            throw new ArgumentException("A concrete customer and extension are required.");
        return $"Telephony/EndPoint/Contact{suffix}?contextId={target.ContextId:D}&id={target.EndpointId:D}";
    }

    public async Task<EndpointContactSnapshot> Contacts(string token, EndpointContactTarget target, CancellationToken ct)
    {
        var json = await Send(token, ContactsPath(target), ct);
        var data = json.Deserialize<EndpointContactSnapshot>(Json);
        if (data is null || data.ContextId != target.ContextId || data.EndpointId != target.EndpointId
            || data.CheckedAt == default || data.Contacts is null
            || data.Contacts.Any(c => c is null || c.Revision is not { Length: 64 } || !c.Revision.All(Uri.IsHexDigit)
                || c.ExpiresAt <= data.CheckedAt)
            || data.Contacts.DistinctBy(c => c.Revision).Count() != data.Contacts.Length)
            throw new InvalidDataException("Invalid PJSIP contact snapshot or ownership.");
        return data;
    }

    public async Task DiscardContacts(string token, EndpointContactTarget target, string[] revisions, CancellationToken ct)
    {
        var json = await Send(token, ContactsPath(target, "/Discard"), ct, revisions);
        if (json.GetProperty("contextId").GetGuid() != target.ContextId
            || json.GetProperty("endpointId").GetGuid() != target.EndpointId
            || json.GetProperty("discarded").GetInt32() != revisions.Length)
            throw new InvalidDataException("PJSIP contact discard could not be confirmed.");
    }
}
