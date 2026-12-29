using Sufficit.Telephony.Panel;
using Sufficit.Identity.Authorization;

namespace Sufficit.Telephony.Panel.Operations;

/// <summary>Tenant-filtered view with a bounded comparison budget; never expose the raw manager stream.</summary>
public sealed partial class AuthorizedObservation
{
    // Keyed by card instance, see QueueBoardProjection.ByCard.
    public Dictionary<EventsPanelCardInfo, Guid> CardContexts { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>Each catalogue is matched inside its own tenant before combining the view.</summary>
    public static AuthorizedObservation ForPortfolio(IReadOnlyDictionary<Guid, EventsPanelCardInfo[]> catalogues,
        IEnumerable<ObservedResource> source, CurrentAuthorization permissions)
    {
        if (!permissions.PanelAllowed) throw new UnauthorizedAccessException();
        var result = new AuthorizedObservation();
        var candidates = source.ToLookup(row => Guid.TryParse(row.Account, out var id) ? id : Guid.Empty);
        var cards = new List<EventsPanelCardInfo>();
        var rows = new List<ObservedResource>();
        var allowed = catalogues.Where(pair => permissions.CanRead(pair.Key)).ToArray();
        var owners = allowed.SelectMany(pair => OwnedEndpoints(pair.Value).Select(key => (key, pair.Key)))
            .GroupBy(x => x.key).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single().Key);
        var attributed = candidates[Guid.Empty].Select(row => (row, ids: OwnershipKeys(row)
            .Select(key => owners.GetValueOrDefault(key)).Where(id => id != Guid.Empty).Distinct().ToArray()))
            .Where(item => item.ids.Length == 1).ToLookup(item => item.ids[0], item => item.row);
        foreach (var (context, catalogue) in allowed)
        {
            // Ambiguous unowned peer status cannot be assigned to either company.
            var owned = candidates[context];
            // Both sets are already scoped to this authorized company above.
            var scoped = Create(catalogue, owned.Concat(attributed[context]), context);
            // Only an explicit tenant identity can introduce an uncatalogued device or queue.
            // A call leg, display number or unowned event is insufficient.
            var discovered = ForManager(owned.Where(row => row.Kind is "peer" or "queue" or "agent" or "waiting"
                && !scoped.Labels.ContainsKey(row.Id)));
            foreach (var (card, evidence) in discovered.ByCard)
            {
                result.CardContexts[card] = context;
                result.ByCard[card] = evidence;
                cards.Add(card);
                rows.AddRange(evidence);
                foreach (var row in evidence) result.Labels.TryAdd(row.Id, card.Label);
            }
            cards.AddRange(scoped.Cards);
            rows.AddRange(scoped.Rows.Select(row => EndpointEvidence(row) && Unowned(row)
                ? row with { Account = context.ToString("N") } : row));
            foreach (var card in scoped.Cards) result.CardContexts[card] = context;
            foreach (var pair in scoped.ByCard) result.ByCard[pair.Key] = pair.Value.Select(row => EndpointEvidence(row) && Unowned(row)
                ? row with { Account = context.ToString("N") } : row).ToList();
            foreach (var pair in scoped.Labels) result.Labels.TryAdd(pair.Key, pair.Value);
            result.Limited |= scoped.Limited;
        }
        result.Cards = cards.ToArray();
        result.Rows = rows.DistinctBy(row => row.Id).ToArray();
        return result;
    }

    public static AuthorizedObservation ForCustomer(EventsPanelCardInfo[] cards,
        IEnumerable<ObservedResource> source, CurrentAuthorization permissions, Guid? context)
    {
        context = permissions.SelectContext(context);
        // Unknown ownership and foreign accounts are never exposed. In particular,
        // matching a display regex is not proof that a shared trunk belongs here.
        // Endpoint status events (registration, qualify) carry no AccountCode. They are attributed to
        // the selected context only when the key is exactly one of its own catalogued extensions
        // (anchored literal "^SIP/0000286651" from the portal registry, whose titles are globally unique).
        // Raw calls require the tenant AccountCode. Verified API snapshots can separately prove a
        // receiving endpoint owner; regexes/numbers never re-attribute a foreign AMI channel.
        var owned = context.HasValue ? OwnedEndpoints(cards) : [];
        var rows = source.Where(row => Guid.TryParse(row.Account, out var account) && account != Guid.Empty
            ? permissions.CanRead(account) && (!context.HasValue || account == context)
            : OwnershipKeys(row).Any(owned.Contains)).ToArray();
        if (context is { } selected) return Create(cards, rows, selected);
        var result = new AuthorizedObservation { Rows = rows };
        foreach (var group in rows.GroupBy(row => Guid.Parse(row.Account!)))
        {
            var scoped = ForManager(group);
            foreach (var pair in scoped.ByCard) result.ByCard.Add(pair.Key, pair.Value);
            foreach (var pair in scoped.Labels) result.Labels[pair.Key] = pair.Value;
            result.Cards = result.Cards.Concat(scoped.Cards).ToArray();
        }
        return result;
    }
    /// <summary>
    /// Catalogue identities that prove ownership of an unowned row (no AccountCode): the peer key itself, the
    /// extension device presence (PJSIP/&lt;guid&gt;, PJSIP/wss-&lt;guid&gt; aliases added by EndPoints, SIP/&lt;title&gt;),
    /// or the PBX Do not disturb by title.
    /// </summary>
    public static IEnumerable<string> OwnershipKeys(ObservedResource row) => row.Kind switch
    {
        "peer" => [row.Key],
        ExtensionPresenceState.Kind => ExtensionPresenceState.Channel(row.Key) is { } channel ? [channel] : [],
        ConfirmedDoNotDisturb.Kind => ["SIP/" + row.Key, "PJSIP/" + row.Key],
        _ => []
    };
    private static bool Unowned(ObservedResource row) => !Guid.TryParse(row.Account, out var account) || account == Guid.Empty;
    private static bool EndpointEvidence(ObservedResource row) => row.Kind is "peer" or ExtensionPresenceState.Kind or ConfirmedDoNotDisturb.Kind;
    /// <summary>Only anchored literal endpoint keys can establish ownership, never a display expression.</summary>
    public static HashSet<string> OwnedEndpoints(IEnumerable<EventsPanelCardInfo> cards)
    {
        var owned = new HashSet<string>(StringComparer.Ordinal);
        foreach (var card in cards)
        {
            if (card.Kind != EventsPanelCardKind.PEER) continue;
            foreach (var channel in card.Channels)
            {
                if (!channel.StartsWith('^')) continue;
                var key = channel.AsSpan(1);
                if (key.EndsWith("$", StringComparison.Ordinal)) key = key[..^1];
                var prefix = key.StartsWith("SIP/", StringComparison.Ordinal) ? 4
                    : key.StartsWith("PJSIP/", StringComparison.Ordinal) ? 6
                    : key.StartsWith("IAX2/", StringComparison.Ordinal) ? 5 : 0;
                if (prefix == 0 || key.Length == prefix) continue;
                var literal = true;
                foreach (var c in key[prefix..])
                    if (!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '.' or '-')) { literal = false; break; }
                if (literal) owned.Add(key.ToString());
            }
        }
        return owned;
    }
    /// <summary>
    /// Managers only: a call leg without AccountCode (typically the trunk leg) takes the company of the
    /// other legs of the same call (same node and Linkedid) when they agree on exactly one company. Lets a
    /// manager supervise trunk and queue legs; never used for customer projections (trunks may be shared).
    /// </summary>
    public static ObservedResource[] InheritCallAccounts(IEnumerable<ObservedResource> source)
    {
        var rows = source as ObservedResource[] ?? source.ToArray();
        static string? Linked(ObservedResource row) => row.Details.GetValueOrDefault("linkedid") is { Length: > 0 } id && LiveProjection.Meaningful(id) ? id : null;
        static bool Owned(ObservedResource row) => Guid.TryParse(row.Account, out var id) && id != Guid.Empty;
        var companies = rows.Where(row => Owned(row) && Linked(row) is not null)
            .GroupBy(row => (row.Node, Linked: Linked(row)!))
            .ToDictionary(group => group.Key, group => group.Select(row => Guid.Parse(row.Account!)).Distinct().ToArray());
        return rows.Select(row => row.Kind == "call" && !Owned(row) && Linked(row) is { } linked
                && companies.TryGetValue((row.Node, linked), out var found) && found is [var company]
            ? row with { Account = company.ToString("N") } : row).ToArray();
    }
    /// <summary>Only for the upstream manager ALL stream, after server-side role validation.</summary>
    public static AuthorizedObservation ForManager(IEnumerable<ObservedResource> source)
    {
        var result = new AuthorizedObservation { Rows = source.OrderByDescending(r => r.Updated).Take(LiveProjection.Capacity).ToArray() };
        var cards = new Dictionary<string, EventsPanelCardInfo>(StringComparer.Ordinal);
        foreach (var row in result.Rows)
        {
            var queue = row.Kind is "queue" or "waiting" or "agent";
            var key = queue ? row.Details.GetValueOrDefault("queue", row.Key) : row.Key;
            // Internal channel legs are diagnostic rows, not endpoint identities.
            // Keep them in Rows for call correlation and the Channels tab, without
            // generating standalone extension cards (e.g. Local/...;1 and ;2).
            if (!queue && !BoardRuleEngine.IsEndpointKey(key)) continue;
            key = BoardRuleEngine.EndpointKey(key, row.Kind == "call");
            var id = (queue ? "queue|" : "peer|") + key;
            if (!cards.TryGetValue(id, out var card))
            {
                card = new() { Label = key, Kind = queue ? EventsPanelCardKind.QUEUE : EventsPanelCardKind.PEER, Channels = [key] };
                cards[id] = card; result.ByCard[card] = [];
            }
            result.ByCard[card].Add(row);
            result.Labels[row.Id] = card.Label;
        }
        // Endpoint evidence without a channel key: device presence and PBX Do not disturb (by title). Attach to the
        // card already built for that device. Without one, only WebRTC presence creates its card (PJSIP/wss-<guid>):
        // unified extensions hold the same state on every device key, and a phone or chan_sip key with no evidence
        // of that device would otherwise invent cards for devices the extension does not use.
        foreach (var row in result.Rows.Where(r => r.Kind is ExtensionPresenceState.Kind or ConfirmedDoNotDisturb.Kind))
        {
            var keys = OwnershipKeys(row).ToArray();
            var targets = keys.Select(k => cards.GetValueOrDefault("peer|" + k)).OfType<EventsPanelCardInfo>().ToList();
            if (targets.Count == 0 && row.Kind == ExtensionPresenceState.Kind && ExtensionPresenceState.Device(row.Key) == ExtensionPresenceState.WebRtc)
            {
                var key = "PJSIP/" + row.Key;
                var created = new EventsPanelCardInfo { Label = key, Kind = EventsPanelCardKind.PEER, Channels = [key] };
                cards["peer|" + key] = created; result.ByCard[created] = [];
                targets.Add(created);
            }
            foreach (var target in targets)
            {
                result.ByCard[target].Add(row);
                result.Labels.TryAdd(row.Id, target.Label);
            }
        }
        result.Cards = cards.Values.ToArray();
        return result;
    }
    public EventsPanelCardInfo[] Cards { get; private set; } = [];
    public const int ComparisonLimit = 100_000;
    public Dictionary<EventsPanelCardInfo, List<ObservedResource>> ByCard { get; } = new(ReferenceEqualityComparer.Instance);
    public Dictionary<string, string> Labels { get; } = new();
    public ObservedResource[] Rows { get; private set; } = [];
    public bool Limited { get; private set; }
    // Only the manager-authorized private reader may supply this projection.
    public void AddQueue(QueueBoardProjection projection)
    {
        foreach (var entry in projection.ByCard)
        {
            ByCard.Add(entry.Key, entry.Value);
            if (Guid.TryParse(entry.Value.FirstOrDefault()?.Account, out var owner) && owner != Guid.Empty)
                CardContexts[entry.Key] = owner;
            foreach (var row in entry.Value) Labels[row.Id] = entry.Key.Label;
        }
        Cards = Cards.Concat(projection.ByCard.Keys).ToArray();
        Rows = Rows.Concat(projection.Rows).ToArray();
    }
    public static AuthorizedObservation Create(EventsPanelCardInfo[] cards, IEnumerable<ObservedResource> source, Guid context)
    {
        var result = new AuthorizedObservation { Cards = cards };
        var rows = new List<ObservedResource>();
        var comparisons = 0;
        var candidates = source.OrderByDescending(r => r.Updated).Take(LiveProjection.Capacity).ToArray();
        foreach (var row in candidates)
        {
            if (row.Kind is "call" or "waiting" or "call-result" or RecentCallRefusal.Kind && (!Guid.TryParse(row.Account, out var account) || account != context)) continue;
            var matched = false;
            foreach (var card in cards)
            {
                if (++comparisons > ComparisonLimit) { result.Limited = true; break; }
                if (!LiveProjection.Matches(card, row) && !InboundCatalogueEntry.Matches(card, row) && !InboundCallSnapshot.MatchesEndpoint(card, row)) continue;
                matched = true;
                if (!result.ByCard.TryGetValue(card, out var list)) result.ByCard[card] = list = [];
                list.Add(row); result.Labels.TryAdd(row.Id, card.Label);
            }
            if (matched) rows.Add(row);
            if (result.Limited) break;
        }
        // Preserve internal legs for diagnostics only after an authorized resource anchors
        // the call. Each added leg still needs its own matching tenant AccountCode.
        var calls = rows.Where(r => r.Kind is "call" or "waiting")
            .Where(r => LiveProjection.Meaningful(r.Details.GetValueOrDefault("linkedid")))
            .Select(r => (r.Node, Linked: r.Details["linkedid"])).ToHashSet();
        var included = rows.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var row in candidates.Where(r => r.Kind == "call"))
            if (!included.Contains(row.Id) && Guid.TryParse(row.Account, out var account) && account == context
                && calls.Contains((row.Node, row.Details.GetValueOrDefault("linkedid", "")))) rows.Add(row);
        result.Rows = rows.ToArray();
        return result;
    }
}
