using System.Text.Json;
using Sufficit.Identity.Authorization;
using Sufficit.Telephony.Panel;
using Sufficit.Telephony.Panel.Operations;

static class EndpointRegistrationChecks
{
    public static void Run(Action<bool, string> check)
    {
        var now = DateTimeOffset.UtcNow;
        var context = Guid.NewGuid(); var id = Guid.NewGuid();
        var registration = new EndpointRegistration(context, id, "0004756200", "6200", "google", now, now.AddMinutes(10), "192.0.2.1", "SIP PBX");
        var card = new EventsPanelCardInfo { Kind = EventsPanelCardKind.PEER, Label = "6200", Channels = ["^SIP/0004756200"] };
        var row = registration.Row(now);
        foreach (var alias in new[] { "eveo-alpha", "eveo-alpha-voip", "eveo-alpha-voip.sufficit.com.br" })
            check((registration with { Node = alias }).Row(now).Node == "eveo-alpha-voip", "Alpha aliases match AMI");
        check(!AuthorizedObservation.Create([card], [row], context).Rows.Any(), "Reproduces missing GUID PJSIP registration on legacy SIP card");
        var cards = EndpointRegistration.Attach([card], [registration]);
        var observation = AuthorizedObservation.Create(cards, [row], context);
        check(cards.Length == 1 && observation.Rows.Length == 1, "Canonical registration attaches to existing SIP card without duplicate");
        check(row.Node == "google-voip" && row.Account == context.ToString("N"), "Registration carries proven tenant and telemetry node");
        check(row.Peer?.Registration == "registered" && row.Peer.Reachability == "unknown" && row.Peer.Device == "unknown", "Registration does not fabricate qualify or free state");
        check(OperatorTile.Describe([row]).Tone == "registered", "Idle PJSIP registration appears registered, not qualify-confirmed");
        var browser = registration with { WebRtc = true };
        var deviceRows = EndpointRegistration.Merge([], [registration, browser], now);
        var deviceCards = EndpointRegistration.Attach([card], [browser, registration]);
        var devices = AuthorizedObservation.Create(deviceCards, deviceRows, context);
        var deviceTiles = OperatorTile.Create(devices.Cards, devices.ByCard);
        var target = new EndpointContactTarget(context, id);
        check(deviceTiles.All(tile => EndpointContactTarget.From(tile, context) == target
            && EndpointContactTarget.From(tile, null) == target), "Contact management resolves the same customer and AOR across devices");
        var tile = deviceTiles[0];
        check(EndpointContactTarget.From(tile with { Keys = ["^PJSIP/6200"] }, context) is null
            && EndpointContactTarget.From(tile with { Keys = [$"^PJSIP/{id:N}.*"] }, context) is null,
            "Never choose a contact owner by extension number or wildcard");
        check(EndpointContactTarget.From(tile with { Keys = [.. tile.Keys, $"PJSIP/{Guid.NewGuid():N}"] }, context) is null
            && EndpointContactTarget.From(tile with { Rows = [row with { Key = $"PJSIP/{Guid.NewGuid():N}" }] }, context) is null
            && EndpointContactTarget.From(tile, Guid.NewGuid()) is null
            && EndpointContactTarget.From(tile with { Rows = [] }, null) is null
            && EndpointContactTarget.From(tile with { Kind = EventsPanelCardKind.TRUNK }, context) is null,
            "Ambiguous, foreign or unowned targets and trunks cannot manage contacts");
        check(deviceRows.Select(r => r.Id).Distinct().Count() == 2 && deviceCards.Length == 1
            && deviceTiles.Select(t => t.Device).Order().SequenceEqual(["pjsip", "webrtc"])
            && deviceTiles.All(t => t.Peer?.Registration == "registered"), "Phone and browser registrations on the same AOR have distinct registered tiles");
        var browserOnly = AuthorizedObservation.Create(EndpointRegistration.Attach([], [browser]), [browser.Row(now)], context);
        check(OperatorTile.Create(browserOnly.Cards, browserOnly.ByCard).Single().Device == "webrtc", "A browser-only registration creates a WebRTC tile");
        var legacy = row with { Id = "legacy-sip", Key = "SIP/0004756200", Account = null,
            Peer = new PeerEvidence { Registration = "registered", Reachability = "online" } };
        var dual = AuthorizedObservation.Create(cards, [legacy, row], context);
        var tiles = OperatorTile.Create(dual.Cards, dual.ByCard);
        check(tiles.Select(tile => tile.Device).Order().SequenceEqual(["pjsip", "sip"])
            && tiles.All(tile => tile.Status.Tone == (tile.Device == "sip" ? "online" : "registered") && tile.Peer?.Registration == "registered"),
            "One extension with active SIP and PJSIP contacts shows both technologies independently");
        check(registration.Current(now) && !registration.Current(now.AddSeconds(16)), "Registration snapshot freshness bounded independently of expiry");
        check(!(registration with { ExpiresAt = now }).Current(now), "Expired contact is not current");
        check(!(registration with { ObservedAt = now.AddMinutes(1) }).Current(now), "Future observation rejected");
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(new { sub = "reader", authorization = new { schemaVersion = 1, grants = new[] { "telephony.panel:" + context } } }));
        var permissions = CurrentAuthorization.Parse(json.RootElement, "reader");
        var full = registration with { Capacity = new(5, 5, now.AddSeconds(4)) };
        var fullRows = EndpointRegistration.Merge([legacy], [full, full with { Node = "eveo" }, full with { WebRtc = true }], now);
        var portfolio = AuthorizedObservation.ForPortfolio(new Dictionary<Guid, EventsPanelCardInfo[]> { [context] = cards }, fullRows, permissions);
        var fullTiles = OperatorTile.Create(portfolio.Cards, portfolio.ByCard, true, portfolio.CardContexts);
        check(fullTiles.Count(t => t.ContactLimit == "5/5") == 2 && fullTiles.Single(t => t.Device == "sip").ContactLimit is null,
            "The same full AOR appears once per PJSIP and WebRTC tile, never on legacy SIP or multiplied by nodes");
        var fullTile = fullTiles.Single(t => t.Device == "pjsip");
        check(fullTile.Status.Tone == "registered" && (fullTile with { ContextId = Guid.NewGuid() }).ContactLimit is null
            && (fullTile with { Kind = EventsPanelCardKind.TRUNK }).ContactLimit is null
            && (fullTile with { Keys = [.. fullTile.Keys, $"^PJSIP/{Guid.NewGuid():N}"] }).ContactLimit is null,
            "A capacity warning preserves connection state and requires a single authorized extension");
        string? Limit(EndpointRegistration value, DateTimeOffset at)
        {
            var view = AuthorizedObservation.ForManager([value.Row(at)]);
            return OperatorTile.Create(view.Cards, view.ByCard).Single().ContactLimit;
        }
        var cgnat = full with { Capacity = new(1, 1, now.AddMinutes(1), ReplacesExisting: true) };
        check(Limit(cgnat, now) is null && Limit(cgnat with { WebRtc = true }, now) is null
            && Limit(cgnat with { Capacity = new(2, 1, now.AddMinutes(1), ReplacesExisting: true) }, now) is null
            && cgnat.Row(now).Peer?.Registration == "registered",
            "CGNAT replaces older contacts without warning or hiding the registration on either device");
        check(Limit(full, now) == "5/5" && Limit(full with { Capacity = new(1, 1, now.AddMinutes(1)) }, now) == "1/1"
            && Limit(full with { Capacity = new(2, 1, now.AddMinutes(1)) }, now) == "2/1",
            "Manager tiles show the actual configured limit even after a policy reduction");
        check(Limit(registration, now) is null && Limit(full with { Capacity = new(4, 5, now.AddMinutes(1)) }, now) is null
            && Limit(full with { Capacity = new(1, 0, now.AddMinutes(1)) }, now) is null
            && Limit(full, now.AddSeconds(4)) is null && Limit(full with { ObservedAt = now.AddSeconds(-16) }, now) is null,
            "Older APIs, free slots, unset limits and expired or stale counts produce no warning");
        check(!AuthorizedObservation.ForCustomer(cards, [row with { Account = Guid.NewGuid().ToString("N") }], permissions, context).Rows.Any(), "Foreign registration cannot enter a customer projection");
        var qualified = row with { Id = "ami", Peer = new PeerEvidence { Reachability = "online", Device = "InUse", RoundTripMilliseconds = 12 }, Updated = now.AddSeconds(1) };
        var combined = EndpointRegistration.Merge([qualified], [registration], now);
        check(combined.Length == 1 && combined[0].Updated == qualified.Updated, "Newer AMI observation cannot supersede combined registration evidence");
        var merged = combined.Single();
        check(merged.Peer?.Registration == "registered" && merged.Peer.Reachability == "online" && merged.Peer.Device == "InUse" && merged.Peer.RoundTripMilliseconds == 12,
            "Snapshot preserves independent AMI qualify, RTT and device state");

        var shortCard = new EventsPanelCardInfo { Kind = EventsPanelCardKind.PEER, Label = "6001", Channels = [$"^PJSIP/{id:N}"] };
        var legacyContact = new LegacySipPresence.Contact(context, id, "0004756001", "Unmonitored");
        var sip = new LegacySipPresence(now.ToUnixTimeSeconds(), [legacyContact]);
        var scoped = AuthorizedObservation.ForPortfolio(new Dictionary<Guid, EventsPanelCardInfo[]> { [context] = [shortCard] }, [], permissions);
        scoped.AddLegacySip(sip with { Ts = sip.Ts - 361 }, null, [], now);
        scoped.AddLegacySip(sip with { Rows = [legacyContact with { ContextId = Guid.NewGuid() }] }, null, [], now);
        scoped.AddLegacySip(sip with { Rows = [legacyContact with { EndpointId = Guid.NewGuid() }] }, null, [], now);
        check(scoped.Rows.Length == 0, "Old SIP data, mismatched company and unproven alias never create presence");
        scoped.AddLegacySip(sip, null, [], now);
        var sipTile = OperatorTile.Create(scoped.Cards, scoped.ByCard, true, scoped.CardContexts).Single();
        check(sipTile.Where == "SIP · 0004756001 · google-voip" && sipTile.DisplayTitle == "6001"
            && sipTile.Keys.SequenceEqual(shortCard.Channels), "Full observed SIP code remains visible separately from the short extension");
        var sipPeer = sipTile.Rows.Single();
        check(OperatorTile.SipNumbers([sipPeer, sipPeer, sipPeer with { Kind = "call", Key = "SIP/0004756002" },
            sipPeer with { Key = "SIP/0004756003-1234" }, sipPeer with { Key = "PJSIP/0004756004" }]) == "0004756001",
            "Only distinct legacy SIP peers supply a display number, never calls, channels or PJSIP");
        check(sipTile.Status.Tone == "registered" && sipTile.Device == "sip" && sipTile.ContextId == context
            && sipTile.Keys.Length == 1 && !EndpointSupervisionTarget.For(sipTile, context, true, now).Any(),
            "Legacy registration adds evidence only, with no invented qualify, duplicate card or supervision target");
        var explicitView = AuthorizedObservation.ForCustomer([shortCard], [], permissions, context);
        explicitView.AddLegacySip(sip with { Rows = [legacyContact with { Status = "OK" }] }, context, [], now);
        check(OperatorTile.Create(explicitView.Cards, explicitView.ByCard).Single().Status.Tone == "online", "Confirmed chan_sip peer on the company board");
        var removed = AuthorizedObservation.ForCustomer([shortCard], [], permissions, context);
        removed.AddLegacySip(sip, context, [legacy with { Key = "SIP/0004756001", Peer = new PeerEvidence {
            Registration = "unregistered", RegistrationObservedAt = now.AddSeconds(1) } }], now.AddSeconds(2));
        check(OperatorTile.Create(removed.Cards, removed.ByCard).Single().Status.Tone == "offline",
            "A later unregister event takes precedence over a periodic SIP snapshot");
    }
}
