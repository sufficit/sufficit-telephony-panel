using Sufficit.Telephony.Panel;

namespace Sufficit.Telephony.Panel.Operations;

public sealed record EndpointContactCapacity(int Active, uint Limit, DateTimeOffset ValidUntil, bool ReplacesExisting = false);

/// <summary>Safe, tenant-owned registration snapshot from the API; never reachability or device use.</summary>
public sealed record EndpointRegistration(Guid ContextId, Guid EndpointId, string Title, string Label,
    string Node, DateTimeOffset ObservedAt, DateTimeOffset ExpiresAt, string? Address, string? UserAgent)
{
    public bool WebRtc { get; init; }
    public EndpointContactCapacity? Capacity { get; init; }
    public bool Current(DateTimeOffset now) => ContextId != Guid.Empty && EndpointId != Guid.Empty
        && ObservedAt >= now.AddSeconds(-15) && ObservedAt <= now.AddSeconds(2) && ExpiresAt > now;
    private string DeviceId => WebRtc ? $"wss-{EndpointId:N}" : EndpointId.ToString("N");
    public string PeerKey => $"PJSIP/{DeviceId}";
    public ObservedResource Row(DateTimeOffset now)
    {
        var node = PbxNodes.NormalizeId(Node);
        var details = new Dictionary<string, string> { ["source"] = "pjsip-registration", ["address"] = Address ?? "",
            ["useragent"] = UserAgent ?? "", ["expires"] = ExpiresAt.ToString("O") };
        // A cached registration can outlive another contact on the same AOR.
        if (Capacity is { Limit: > 0, ReplacesExisting: false } capacity && capacity.Active >= capacity.Limit
            && Current(now) && capacity.ValidUntil > now)
            details["contact-limit"] = FormattableString.Invariant($"{capacity.Active}/{capacity.Limit}");
        return new($"registration|{node}|{DeviceId}", node, "peer", PeerKey, "Registered", null, null,
            ContextId.ToString("N"), ObservedAt, ObservedAt, details)
        { Peer = new PeerEvidence { Registration = "registered", RegistrationObservedAt = ObservedAt,
            LastRegisteredObservedAt = ObservedAt, LastEventType = "PjsipRegistrationSnapshot" } };
    }
    public static ObservedResource[] Merge(IEnumerable<ObservedResource> source, IEnumerable<EndpointRegistration> registrations, DateTimeOffset now)
    {
        var rows = source.ToArray();
        var additions = registrations.Select(registration => {
            var row = registration.Row(now);
            var prior = rows.Where(r => r.Node == row.Node && r.Key == row.Key && r.Kind == "peer" && r.Peer is not null)
                .OrderByDescending(r => r.Updated).FirstOrDefault();
            return prior is null ? row : row with { Updated = prior.Updated > row.Updated ? prior.Updated : row.Updated, Peer = prior.Peer! with { Registration = "registered",
                RegistrationObservedAt = registration.ObservedAt, LastRegisteredObservedAt = registration.ObservedAt } };
        }).ToArray();
        var replaced = additions.Select(r => (r.Node, r.Key)).ToHashSet();
        return rows.Where(r => r.Kind != "peer" || !replaced.Contains((r.Node, r.Key))).Concat(additions).ToArray();
    }
    public static EventsPanelCardInfo[] Attach(EventsPanelCardInfo[] cards, IEnumerable<EndpointRegistration> registrations)
    {
        var result = cards.ToList();
        // Prefer the configured GUID. Only older catalogues without a GUID can need a legacy title.
        var byId = new Dictionary<Guid, int>();
        var legacy = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < cards.Length; i++)
        {
            var card = cards[i];
            if (card.Kind != EventsPanelCardKind.PEER) continue;
            var ids = card.Channels.Select(EndpointContactTarget.CanonicalId).Where(id => id != Guid.Empty).Distinct().ToArray();
            foreach (var id in ids)
                if (ids.Length != 1 || !byId.TryAdd(id, i)) byId[id] = -1;
            if (ids.Length != 0) continue;
            foreach (var key in card.Channels)
            {
                var title = key.StartsWith("^SIP/", StringComparison.Ordinal) ? key[5..]
                    : key.StartsWith("^PJSIP/", StringComparison.Ordinal) ? key[7..] : null;
                if (title is not null && InternalNumber.IsLegacyTitle(title)
                    && !legacy.TryAdd(title, i) && legacy[title] != i) legacy[title] = -1;
            }
        }
        foreach (var registration in registrations.DistinctBy(r => r.EndpointId))
        {
            var canonical = $"^PJSIP/{registration.EndpointId:N}";
            var webRtc = $"^PJSIP/wss-{registration.EndpointId:N}";
            if (!byId.TryGetValue(registration.EndpointId, out var index) && !legacy.Remove(registration.Title, out index))
            {
                result.Add(new() { Kind = EventsPanelCardKind.PEER, Label = registration.Label, Channels = [canonical, webRtc] });
                continue;
            }
            if (index < 0) continue;
            var source = result[index];
            if (!source.Channels.Contains(canonical) || !source.Channels.Contains(webRtc))
            {
                result[index] = new() { Kind = source.Kind, Label = source.Label, Order = source.Order, Exclusive = source.Exclusive,
                    Channels = [.. source.Channels.Union([canonical, webRtc])] };
            }
        }
        return result.ToArray();
    }
}
