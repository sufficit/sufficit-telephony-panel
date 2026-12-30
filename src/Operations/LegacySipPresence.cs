using System.Text.Json;
using Sufficit.Telephony.Panel.Migration;

namespace Sufficit.Telephony.Panel.Operations;

/// <summary>Only current dynamic peer evidence. No migration report or extension address is exposed.</summary>
public sealed record LegacySipPresence(long Ts, LegacySipPresence.Contact[] Rows)
{
    public sealed record Contact(Guid ContextId, Guid EndpointId, string Code, string Status);
    // Five-minute collection interval plus one minute for collection and delivery.
    public bool Current(DateTimeOffset now) => Ts >= now.ToUnixTimeSeconds() - 360 && Ts <= now.ToUnixTimeSeconds() + 2;

    /// <summary>The same evidence as registered devices. The collection has no address, device name or SIP expiry.</summary>
    public EndpointRegistration[] Registrations(Guid context)
    {
        var at = DateTimeOffset.FromUnixTimeSeconds(Ts);
        return Rows.Where(r => r.ContextId == context)
            .Select(r => new EndpointRegistration(r.ContextId, r.EndpointId, r.Code, r.Code, "google-voip", at, at.AddMinutes(6), null, null)).ToArray();
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<LegacySipPresence?> Read(string path, CancellationToken ct)
    {
        try
        {
            await using var file = File.OpenRead(path);
            if (file.Length is < 1 or > 500000) return null;
            var data = await JsonSerializer.DeserializeAsync<LegacySipPresence>(file, Json, ct);
            if (data?.Rows is not { Length: <= 1500 } contacts ||
                contacts.Any(c => c is null || c.ContextId == Guid.Empty || c.EndpointId == Guid.Empty
                    || c.Code is not { Length: 10 } || !c.Code.All(char.IsAsciiDigit)
                    || c.Status is not ("OK" or "Unmonitored" or "UNREACHABLE" or "LAGGED" or "UNKNOWN" or "?"))
                || contacts.DistinctBy(c => c.Code).Count() != contacts.Length) return null;
            return data;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
}

public sealed partial class OperationsAccess
{
    private async Task AddLegacySip(AuthorizedObservation view, Guid? context, ObservedResource[] live, CancellationToken ct)
    {
        if (await LegacySip(ct) is { } sip) view.AddLegacySip(sip, context, live, DateTimeOffset.UtcNow);
    }

    private async Task<LegacySipPresence?> LegacySip(CancellationToken ct) => configuration is null ? null
        : await LegacySipPresence.Read(Path.Combine(Path.GetDirectoryName(RegistrationMigration.SnapshotPath(configuration))!, "legacy-sip.json"), ct);
}

public sealed partial class AuthorizedObservation
{
    public void AddLegacySip(LegacySipPresence snapshot, Guid? context, IEnumerable<ObservedResource> live, DateTimeOffset now)
    {
        if (!snapshot.Current(now)) return;
        var at = DateTimeOffset.FromUnixTimeSeconds(snapshot.Ts);
        var index = Cards.Where(c => c.Kind == EventsPanelCardKind.PEER)
            .Select(c => (Card: c, Ids: c.Channels.Select(EndpointContactTarget.CanonicalId)
                .Where(id => id != Guid.Empty).Distinct().ToArray()))
            .Where(x => x.Ids.Length == 1)
            .ToLookup(x => (Owner: context ?? CardContexts.GetValueOrDefault(x.Card), Endpoint: x.Ids[0]), x => x.Card);
        var latest = live.Where(r => r.Node == "google-voip" && r.Kind == "peer").ToLookup(r => r.Key);
        var additions = new List<ObservedResource>();
        foreach (var contact in snapshot.Rows)
        {
            // An alias cannot create a card, authorize a channel or match another company's short number.
            if (index[(contact.ContextId, contact.EndpointId)].ToArray() is not [var card]) continue;
            var key = "SIP/" + contact.Code;
            var events = latest[key].ToArray();
            if (events.Any(r => Guid.TryParse(r.Account, out var owner) && owner != Guid.Empty && owner != contact.ContextId)) continue;
            if (!ByCard.TryGetValue(card, out var items)) ByCard[card] = items = [];
            if (items.Any(r => r.Kind == "peer" && r.Node == "google-voip" && r.Key == key)) continue;
            var peer = new PeerEvidence
            {
                Registration = "registered", RegistrationObservedAt = at, LastRegisteredObservedAt = at,
                Reachability = contact.Status switch
                {
                    "OK" => "online", "UNREACHABLE" or "LAGGED" => "offline",
                    "Unmonitored" => "unqualified", _ => "unknown"
                },
                ReachabilityObservedAt = at, LastEventType = "SipRegistrationSnapshot"
            };
            var current = events.OrderByDescending(r => r.Updated).FirstOrDefault()?.Peer;
            if (current?.RegistrationObservedAt > at)
                peer = peer with { Registration = current.Registration, RegistrationObservedAt = current.RegistrationObservedAt };
            if (current?.ReachabilityObservedAt > at)
                peer = peer with { Reachability = current.Reachability, ReachabilityObservedAt = current.ReachabilityObservedAt };
            var row = new ObservedResource($"sip-registration|{contact.EndpointId:N}|{contact.Code}", "google-voip",
                "peer", key, peer.Registration, null, null, contact.ContextId.ToString("N"), at, at,
                new Dictionary<string,string> { ["source"] = "sip-registration" }) { Peer = peer };
            items.Add(row);
            additions.Add(row);
            Labels[row.Id] = card.Label;
        }
        Rows = [.. Rows, .. additions];
    }
}
