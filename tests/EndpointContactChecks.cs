using System.Net;
using System.Text.Json;
using Sufficit.Telephony.Panel.Operations;

static class EndpointContactChecks
{
    public static async Task Run(Action<bool, string> check)
    {
        var contextId = Guid.NewGuid();
        var endpointId = Guid.NewGuid();
        var target = new EndpointContactTarget(contextId, endpointId);
        var now = DateTimeOffset.UtcNow;
        var contact = new EndpointContact(new string('A', 64), "fixture", "eveo-alpha", "203.0.113.8:5060",
            "192.0.2.8", 5060, "a1", null, now, now.AddMinutes(5));
        var snapshot = new EndpointContactSnapshot(contextId, endpointId, now,
            [contact, contact with { Revision = new string('B', 64), Line = "b2" }], CanDiscard: true);
        using var http = new FakeHttp { Body = JsonSerializer.Serialize(snapshot, JsonSerializerOptions.Web) };
        var api = new OperationsApi(http);
        var data = await api.Contacts("fixture", target, default);
        var path = "/Telephony/EndPoint/Contact";
        var query = $"?contextId={contextId:D}&id={endpointId:D}";
        check(http.LastMethod == HttpMethod.Get && http.LastUri?.PathAndQuery == path + query,
            "The panel reads contacts through the extension API");
        check(data.CanDiscard, "The extension API can authorize a non-manager editor");
        http.Body = JsonSerializer.Serialize(snapshot with { CanDiscard = false }, JsonSerializerOptions.Web);
        check(!(await api.Contacts("fixture", target, default)).CanDiscard, "Read-only permission is respected");
        http.Body = JsonSerializer.Serialize(new { contextId, endpointId, checkedAt = now, contacts = snapshot.Contacts });
        check(!(await api.Contacts("fixture", target, default)).CanDiscard, "Missing permission hides destructive controls");
        check(data.Contacts.Length == 2 && data.Contacts[1].Line == "b2" && data.Contacts[0].Via == "192.0.2.8:5060",
            "Contacts at the same address retain separate SIP line identifiers");
        foreach (var invalid in new[] { snapshot with { ContextId = Guid.NewGuid() }, snapshot with { EndpointId = Guid.NewGuid() },
            snapshot with { Contacts = [contact, contact] }, snapshot with { Contacts = [contact with { ExpiresAt = now }] } })
        {
            http.Body = JsonSerializer.Serialize(invalid, JsonSerializerOptions.Web);
            try { await api.Contacts("fixture", target, default); check(false, "Invalid or expired contact snapshot accepted"); }
            catch (InvalidDataException) { check(true, "Reject contact scope or version mismatch"); }
        }
        http.Body = JsonSerializer.Serialize(new { contextId, endpointId, discarded = 1 });
        await api.DiscardContacts("fixture", target, [contact.Revision], default);
        check(http.LastMethod == HttpMethod.Post && http.LastUri?.PathAndQuery == path + "/Discard" + query,
            "Discard uses the same customer and extension under the extension API");
        http.Status = HttpStatusCode.Forbidden;
        try { await api.DiscardContacts("fixture", target, [contact.Revision], default); check(false, "Forbidden discard accepted"); }
        catch (UnauthorizedAccessException) { check(true, "Discard permission is checked at the time of the operation"); }
        http.Status = HttpStatusCode.Conflict;
        var requests = http.Requests;
        try { await api.DiscardContacts("fixture", target, [contact.Revision], default); check(false, "Stale discard accepted"); }
        catch (HttpRequestException e) { check(e.StatusCode == HttpStatusCode.Conflict && http.Requests == requests + 1, "No retry of stale discard"); }
    }
}
