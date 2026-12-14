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
        check(!AuthorizedObservation.ForCustomer(cards, [row with { Account = Guid.NewGuid().ToString("N") }], permissions, context).Rows.Any(), "Foreign registration cannot enter a customer projection");
        var qualified = row with { Id = "ami", Peer = new PeerEvidence { Reachability = "online", Device = "InUse", RoundTripMilliseconds = 12 }, Updated = now.AddSeconds(1) };
        var combined = EndpointRegistration.Merge([qualified], [registration], now);
        check(combined.Length == 1 && combined[0].Updated == qualified.Updated, "Newer AMI observation cannot supersede combined registration evidence");
        var merged = combined.Single();
        check(merged.Peer?.Registration == "registered" && merged.Peer.Reachability == "online" && merged.Peer.Device == "InUse" && merged.Peer.RoundTripMilliseconds == 12,
            "Snapshot preserves independent AMI qualify, RTT and device state");
    }
}
