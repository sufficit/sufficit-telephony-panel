using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.JSInterop;
using Microsoft.AspNetCore.Components.Authorization;
using Sufficit.Blazor.UI.Components;
using Sufficit.Identity.Authorization;
using Sufficit.Telephony.Panel;
using Sufficit.Telephony.Monitor;
using Sufficit.Telephony.Panel.Localization;
using Sufficit.Telephony.Panel.Monitoring;
using Sufficit.Telephony.Panel.Operations;
using Sufficit.Telephony.Panel.Security;

namespace Sufficit.Telephony.Panel.Pages;

// Development-only synthetic fixture behind ?preview=true. Nothing here runs in Production: every entry point is
// guarded by Demo, which requires the Development environment. The browser checks in tests/ drive these scenarios.
public partial class LiveOperations
{
    private bool DemoQueueCoverageIncomplete;
    /// <summary>Fills the session instead of reading it; a refusal thrown here is shown like a real one.</summary>
    private void LoadPreview(Guid? id, Guid? representative)
    {
        Session.Permissions = CustomerAccessPreview.Read(Navigation.Uri);
        if (!Permissions.GlobalPanel && Permissions.PanelContexts.Count > 1) Session.OwnRepresentative = CustomerAccessPreview.First;
        if (representative.HasValue) { LoadPortfolioPreview(representative.Value); return; }
        Session.Context = Permissions.SelectContext(id);
        if (Permissions.SingleContext.HasValue) Session.ClientName = Context!.Value.ToString("D");
        AccessResolved();
        LoadDemo();
    }
    private void LoadDemo()
    {
        Session.Cards = [new() { Label = "Hugo · atendimento", Kind = EventsPanelCardKind.PEER, Channels = ["PJSIP/6007"] }, new() { Label = "Recepção", Kind = EventsPanelCardKind.PEER, Channels = ["PJSIP/1001"] }, new() { Label = "Comercial", Kind = EventsPanelCardKind.PEER, Channels = ["PJSIP/1002"] }, new() { Label = "Operadora · saída", Kind = EventsPanelCardKind.TRUNK, Channels = ["PJSIP/trunk-demo"] }, new() { Label = "Atendimento geral", Kind = EventsPanelCardKind.QUEUE, Channels = ["fila-demo"] }];
        Cards[0].Channels.Add("^PJSIP/22222222222272228222222222222222");
        var now = DateTimeOffset.UtcNow;
        var tenant = Guid.Parse("11111111-1111-7111-8111-111111111111");
        Session.Rows = [new("demo-call", "eveo-voip", "call", "PJSIP/6007-000000ab", "Up", "Cliente demonstração", "6007", tenant.ToString("N"), now.AddMinutes(-3), now, new Dictionary<string,string> { ["linkedid"] = "demo-linked-1" }),
            new("demo-local-1", "eveo-voip", "call", "Local/6007@from-queue-0001;1", "Down", "Cliente demonstração", "6007", tenant.ToString("N"), now.AddMinutes(-3), now, new Dictionary<string,string> { ["linkedid"] = "demo-linked-1" }),
            new("demo-local-2", "eveo-voip", "call", "Local/6007@from-queue-0001;2", "Ring", "Cliente demonstração", "6007", tenant.ToString("N"), now.AddMinutes(-3), now, new Dictionary<string,string> { ["linkedid"] = "demo-linked-1" }),
            new("demo-uncorrelated", "google-voip", "call", "SIP/exemplo-sem-correlacao-000000cd", "Down", "Origem não informada", "", null, now.AddMinutes(-1), now, new Dictionary<string,string>()),
            new("demo-peer", "apoint-voip", "peer", "PJSIP/1001", "Registered", "", "", null, now, now, new Dictionary<string,string>()) { Peer = new() { Registration = "registered", RegistrationObservedAt = now, LastRegisteredObservedAt = now, LastEventType = "PeerStatusEvent" } },
            new("demo-trunk", "google-voip", "peer", "PJSIP/trunk-demo", "Reachable", "", "", null, now, now, new Dictionary<string,string>()) { Peer = new() { Reachability = "online", ReachabilityObservedAt = now, LastEventType = "ContactStatusEvent", LastReachabilityIsContact = true } },
            new("demo-agent", "eveo-voip", "agent", "fila-demo/PJSIP/6007", Text["In conversation"], "", "", null, now, now, new Dictionary<string,string> { ["queue"] = "fila-demo", ["paused"] = "false", ["membername"] = "Hugo" }),
            new("demo-wait", "eveo-voip", "waiting", "PJSIP/6007-000000ab", "waiting", "Cliente demonstração", "", tenant.ToString("N"), now.AddSeconds(-43), now, new Dictionary<string,string> { ["queue"] = "fila-demo", ["linkedid"] = "demo-linked-1" }),
            new("demo-hugo", "eveo-voip", "peer", "PJSIP/6007", "Reachable", "", "", null, now.AddMinutes(-8), now, new Dictionary<string,string>()) { Peer = new() { Registration = "registered", Reachability = "online", Device = "2", RegistrationObservedAt = now.AddMinutes(-7), LastRegisteredObservedAt = now.AddMinutes(-7), ReachabilityObservedAt = now, DeviceObservedAt = now, RoundTripMilliseconds = 12.5m, LastEventType = "ContactStatusEvent", LastReachabilityIsContact = true } },
            new("demo-other", "google-voip", "peer", "PJSIP/2003", "Unregistered", "", "", null, now, now, new Dictionary<string,string>()) { Peer = new() { Registration = "unregistered", Reachability = "offline", RegistrationObservedAt = now, LastRegisteredObservedAt = now.AddMinutes(-6), ReachabilityObservedAt = now, LastEventType = "PeerStatusEvent" } }];
        var demoQuery = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(Navigation.Uri).Query);
        // Development-only state fixture; the production path never calls LoadDemo.
        if (demoQuery.TryGetValue("callmotionpreview", out var motionState))
        {
            var state = motionState.ToString() switch { "dialing" => "Ring", "ringing" => "Ringing", "answered" => "Up", "idle" => null, _ => "Up" };
            // Keep a trunk in the same state to prove that only extensions animate.
            if (state is not null)
                Session.Rows = Rows.Append(new ObservedResource("demo-trunk-call", "google-voip", "call", "PJSIP/trunk-demo-000000aa", state,
                    "", "", tenant.ToString("N"), now, now, new Dictionary<string, string>())).ToArray();
            Session.Rows = Rows.Where(row => row.Id != "demo-call" || state is not null)
                .Select(row => row.Id == "demo-call" ? row with { State = state! } : row).ToArray();
        }
        if (demoQuery.TryGetValue("ringbackpreview", out var ringbackState))
        {
            // Card patterns are regular expressions. Do not match the originating PJSIP/6007 leg.
            Session.Cards = Cards.Append(new EventsPanelCardInfo { Label = "6007 · destino", Kind = EventsPanelCardKind.PEER, Channels = ["^SIP/6007"] }).ToArray();
            Session.Rows = Rows.Select(row => row.Id == "demo-call" ? row with { State = ringbackState == "answered" ? "Up" : "Ring" } : row).ToArray();
            if (ringbackState != "removed")
                Session.Rows = Rows.Append(new ObservedResource("demo-ringback-destination", "eveo-voip", "call", "SIP/6007-000000aa",
                    ringbackState == "ringing" ? "Ringing" : ringbackState == "answered" ? "Up" : "Down",
                    "Cliente demonstração", "6007", tenant.ToString("N"), now, now,
                    new Dictionary<string, string> { ["linkedid"] = "demo-linked-1" })).ToArray();
        }
        if (demoQuery.TryGetValue("dialfailurepreview", out var failureState))
        {
            Session.Rows = Rows.Where(row => row.Id != "demo-call" || failureState == "new-attempt")
                .Select(row => row.Id == "demo-hugo" ? row with { Peer = row.Peer! with { Device = "1" } } : row).ToArray();
            if (failureState != "normal")
            {
                var occurred = failureState == "expired" ? now.AddSeconds(-11) : now;
                Session.Rows = Rows.Append(new ObservedResource("demo-failure", "eveo-voip", "call-result", "PJSIP/6007",
                    failureState == "no-route" ? "3" : failureState == "immediate" ? "attempt-ended" : "28", null,
                    failureState == "missing-data" ? "" : "001234", tenant.ToString("N"), occurred, occurred,
                    failureState == "missing-data" ? new Dictionary<string, string>()
                        : new Dictionary<string, string> { ["cause"] = failureState == "immediate" ? "16" : failureState == "no-route" ? "3" : "28" })).ToArray();
            }
        }
        if (demoQuery.TryGetValue("presencepreview", out var presenceValue) && presenceValue.ToString() is { } presenceState)
            Session.Rows = Rows.Where(row => row.Id != "demo-call" && !(row.Kind == "call" && RecentDialFailure.Endpoint(row.Key) == "PJSIP/6007")).Append(
                new ObservedResource("demo-presence", "eveo-voip", ExtensionPresenceState.Kind, "6007", presenceState == "busy" ? "away" : presenceState, null, null, null,
                    now.AddMinutes(-5), now.AddMinutes(-5), presenceState is "away" or "busy"
                        ? new Dictionary<string, string> { ["message"] = "Almoço, volto 14h", ["subtype"] = presenceState == "busy" ? "busy" : "" }
                        : new Dictionary<string, string>())).ToArray();
        if (demoQuery.TryGetValue("refusalpreview", out var refusalLevel) && refusalLevel == "confirmed")
            Session.Rows = Rows.Append(new ObservedResource("demo-dnd", "eveo-voip", ConfirmedDoNotDisturb.Kind, "6007", "on", null, null, null,
                now.AddMinutes(-30), now.AddMinutes(-30), new Dictionary<string, string> { ["source"] = "devstate" })).ToArray();
        if (demoQuery.ContainsKey("refusalpreview"))
        {
            // Extension refusing calls while free (Do not disturb on the phone).
            Session.Rows = Rows.Where(row => row.Id != "demo-call" && !(row.Kind == "call" && RecentDialFailure.Endpoint(row.Key) == "PJSIP/6007")).Append(
                new ObservedResource("demo-refusal", "eveo-voip", RecentCallRefusal.Kind, "PJSIP/6007", RecentCallRefusal.State, null, null,
                    tenant.ToString("N"), now.AddMinutes(-3), now.AddSeconds(-4),
                    new Dictionary<string, string> { ["cause"] = "17", ["count"] = "42" })).ToArray();
        }
        if (demoQuery.ContainsKey("numberpreview"))
            Session.Rows = Rows.Select(row => row.Kind is "call" or "waiting"
                ? row with { Caller = demoQuery["numberpreview"] == "e164" ? "552140627711" : "5508000000697", Destination = demoQuery["numberpreview"] == "e164" ? "5511999999999" : "+5508000000697" } : row).ToArray();
        if (demoQuery.TryGetValue("supervisionpreview", out var supervisionScenario) && supervisionScenario == "multiple")
            Session.Rows = Rows.Append(Rows[0] with { Id = "demo-second-call", Key = "PJSIP/6007-000000ef" }).ToArray();
        if (DemoEndpointResolution) Session.Rows = Rows.Where(row => row.Kind is not ("call" or "waiting")).ToArray();
        Session.Cards = Cards.Concat(new EventsPanelCardInfo[] {
            new() { Label = "DID · 551140001234 · Recepção", Kind = EventsPanelCardKind.TRUNK, Channels = [$"entry:did:{tenant:N}:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa:configured"] },
            new() { Label = "DID · 551140005678 · Linha antiga", Kind = EventsPanelCardKind.TRUNK, Channels = [$"entry:did:{tenant:N}:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb:expired"] },
            new() { Label = "WhatsApp · +5511999991234 · Comercial", Kind = EventsPanelCardKind.TRUNK, Channels = [$"entry:whatsapp:{tenant:N}:{new string('c', 64)}:disabled"] }
        }).ToArray();
        if (Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(Navigation.Uri).Query).ContainsKey("queueidentitypreview"))
        {
            var legacyCard = Cards.Single(c => c.Kind == EventsPanelCardKind.QUEUE);
            legacyCard.Label = "0000006500"; legacyCard.Channels = ["0000006500"];
            Session.Rows = Rows.Select(row => row.Details.GetValueOrDefault("queue") == "fila-demo"
                ? row with { Details = new Dictionary<string, string>(row.Details) { ["queue"] = "0000006500" } } : row).ToArray();
        }
        if (demoQuery.ContainsKey("contactlimitpreview"))
        {
            var expiry = now.AddMinutes(5);
            EndpointRegistration[] registrations =
            [
                new(tenant, Guid.Parse("33333333-3333-7333-8333-333333333333"), "6001", "6001 · Recepção", "eveo-alpha", now, expiry, null, null) { Capacity = new(5, 5, expiry) },
                new(tenant, Guid.Parse("44444444-4444-7444-8444-444444444444"), "6002", "6002 · Comercial", "eveo-alpha", now, expiry, null, null) { Capacity = new(4, 5, expiry) },
                new(tenant, Guid.Parse("55555555-5555-7555-8555-555555555555"), "6003", "6003 · Atendimento", "eveo", now, expiry, null, null) { Capacity = new(1, 1, expiry, ReplacesExisting: true), WebRtc = true }
            ];
            Session.Cards = EndpointRegistration.Attach(Cards, registrations);
            Session.Rows = EndpointRegistration.Merge(Rows, registrations, now);
        }
        var demoObservation = AuthorizedObservation.Create(Cards, Rows, tenant);
        demoTiles = OperatorTile.Create(Cards, demoObservation.ByCard);
        // Dense operator-board fixture only: never mixed into production observations
        // or the call/channel counting fixture above.
        demoTiles = demoTiles.Concat(Enumerable.Range(1, 72).Select(i =>
        {
            var node = i % 3 == 0 ? "google-voip" : i % 3 == 1 ? "eveo-voip" : "apoint-voip";
            var number = (6100 + i).ToString();
            var resource = new ObservedResource("board-demo-" + i, node, "peer", "PJSIP/" + number,
                "unknown", "", "", null, now, now, new Dictionary<string, string>())
            { Peer = new PeerEvidence { Registration = i % 9 == 0 ? "unregistered" : i % 5 == 0 ? "unknown" : "registered",
                Reachability = i % 9 == 0 ? "offline" : i % 5 == 0 ? "unknown" : "online",
                Device = i % 11 == 0 ? "6" : i % 7 == 0 ? "2" : "unknown",
                RegistrationObservedAt = now, ReachabilityObservedAt = now } };
            return new OperatorTile(resource.Id, $"{number} · {new[] { "Atendimento", "Comercial", "Suporte", "Recepção" }[i % 4]}", node, EventsPanelCardKind.PEER, [resource]);
        })).ToArray();
        Session.Supervisor = (Guid.Parse("22222222-2222-7222-8222-222222222222"), "Hugo · demonstração");
        Session.Observation = Context is { } context ? AuthorizedObservation.Create(Cards, Rows, context) : AuthorizedObservation.ForManager(Rows);
        if (!Context.HasValue) Session.Cards = Observation.Cards;
        Session.Rows = Observation.Rows;
        if (DiagnosticPreview)
        {
            var seed = Rows.First(r => r.Kind == "call");
            Session.Rows = [seed, seed with { Id = "missing-context", Account = null },
                seed with { Id = "local-channel", Key = "Local/6007@demo-000000ab;1" },
                // Answered 20 minutes ago with no further events: must stay supervisable.
                seed with { Id = "answered-channel", Key = "PJSIP/6008-000000ac", Updated = now.AddMinutes(-20) }];
            Session.Error = Text["Could not query the telephony service. Try refreshing; if it persists, check the connection and permissions."];
            Session.Failure = new("demo-error-reference", now, "FileNotFoundException");
            Session.QueueError = Text["Some QUEUE sources are unavailable. Queue activity is shown only with current controller data."];
            var scope = Guid.Parse("11111111-1111-7111-8111-111111111111");
            Session.QueueSamples = [new("google-voip", scope, new(scope.ToString("N"), Guid.NewGuid().ToString("N"), default, false, false, []), true),
                new("eveo-voip", scope, new(scope.ToString("N"), Guid.NewGuid().ToString("N"), now, true, false, []), true)];
        }
        if (demoQuery.GetValueOrDefault("sessionpreview") == "expired")
        {
            Session.Clear();
            Session.Error = ErrorText(new UnauthorizedAccessException());
            Session.Failure = new("demo-session-expired", now, nameof(UnauthorizedAccessException));
        }
        LoadQueueDemo();
        if (demoQuery.ContainsKey("trunkpreview") && (Context is null || Context == tenant))
        {
            var replicas=new[] {"google-voip","eveo-voip","apoint-voip"}.Select((node,index)=> {
                var row=new ObservedResource(node+"|trunk-demo-call",node,"call","SIP/provider-000000ef","Up","600"+index,"700"+index,
                    tenant.ToString("N"),now.AddSeconds(-40),now,new Dictionary<string,string>{["uniqueid"]="1234567890."+(100+index),["linkedid"]="trunk-demo-"+node});
                return new OperatorTile("trunk-demo|"+node,"Fornecedor demonstração",node,EventsPanelCardKind.TRUNK,[row]){Keys=["SIP/provider"]};
            }).ToArray();
            demoTiles=demoTiles.Concat(replicas).ToArray();Session.Rows=Rows.Concat(replicas.SelectMany(t=>t.Rows)).ToArray();
        }
        Session.Rows=Rows.Select((r,index)=>r.Kind=="call" && string.IsNullOrWhiteSpace(r.Details.GetValueOrDefault("uniqueid"))
            ? r with {Details=new Dictionary<string,string>(r.Details){["uniqueid"]="1234567890."+index}} : r).ToArray();
        DemoQueueCoverageIncomplete = demoQuery.GetValueOrDefault("queuesummarypreview") == "partial";
        if (DemoQueueCoverageIncomplete && demoTiles.FirstOrDefault(t => t.Queue is not null) is { } nativeQueue)
        {
            var replicaRows = nativeQueue.Rows.Select(r => r with {
                Id = r.Id + "-replica", Node = "apoint-voip",
                Caller = r.Kind == "waiting" ? "6008" : r.Caller,
                Key = r.Kind == "waiting" ? "SIP/0000006008-000000ee" : r.Key,
                Details = r.Kind == "waiting" ? new Dictionary<string, string>(r.Details) {
                    ["uniqueid"] = "queue-demo-replica", ["linkedid"] = "queue-demo-replica"
                } : r.Details
            }).ToArray();
            Session.Rows = Rows.Concat(Rows.Where(r => r.Kind == "call" && r.Node == nativeQueue.Node
                && r.Details.GetValueOrDefault("uniqueid") == "queue-demo-1").Select(r => r with {
                    Id = r.Id + "-replica", Node = "apoint-voip", Caller = "6008", Key = "SIP/0000006008-000000ee",
                    Details = new Dictionary<string,string>(r.Details) { ["uniqueid"] = "queue-demo-replica", ["linkedid"] = "queue-demo-replica" }
                })).ToArray();
            demoTiles = demoTiles.Concat(new[] {
                nativeQueue with { Id = nativeQueue.Id + "-replica", Node = "apoint-voip", Rows = replicaRows },
                new OperatorTile("historical-queue", "0000006500", "google-voip", EventsPanelCardKind.QUEUE, [])
                    { Keys = ["0000006500"], LastSeen = now.AddDays(-1) }
            }).ToArray();
        }
    }
    private void LoadQueueDemo()
    {
        // Development-only fixture: exercise the real merge, filters and renderer without PBX access.
        if (!Demo) return;
        var values = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(Navigation.Uri).Query);
        if (!values.TryGetValue("acdpreview", out var scenario)) return;
        var now = DateTimeOffset.UtcNow;
        var tenant = Guid.Parse("11111111-1111-7111-8111-111111111111");
        var queueId = "11111111111171118111111111116599";
        var channel = new ObservedResource("queue-demo-call", "google-voip", "call", "SIP/0000006007-000000ef", "Up", "6007", "6599", tenant.ToString("N"),
            now.AddSeconds(-10), now, new Dictionary<string, string> { ["uniqueid"] = "queue-demo-1", ["linkedid"] = "queue-demo-1" });
        var phase = scenario.ToString() is "greeting" or "offering" or "connected" ? scenario.ToString() : "waiting";
        var ended = scenario == "empty";
        var snapshot = new QueueBoardSnapshot(tenant.ToString("N"), "22222222222272228222222222222222", now, true, false,
            [new(queueId, "Homologação Sufficit — 6599", ended || phase == "connected" ? 0 : 1, 2, ended ? null : now.AddSeconds(-10),
                Offering: phase == "offering" ? 1 : 0, Connected: phase == "connected" ? 1 : 0, Greeting: phase == "greeting" ? 1 : 0)],
            ended ? [] : [new("33333333333373338333333333333333", queueId, phase, now.AddSeconds(-10), channel.Details["uniqueid"], channel.Key, "6007")]);
        if (scenario == "legacy") snapshot = snapshot with { Visits = null };
        var sample = new QueueBoardSample("google-voip", tenant, snapshot, scenario != "stale");
        var native = new EventsPanelCardInfo { Label = "Hugo · piloto 6599", Kind = EventsPanelCardKind.PEER, Channels = ["SIP/0000006007"] };
        // The same queue served by two nodes: one card per node, equal in company, name and address.
        QueueBoardSample[] samples = scenario == "replicas" ? [sample, sample with { Node = "eveo-voip" }] : [sample];
        var projection = QueueBoardProjection.Create(samples, ended ? [] : [channel], Context, now);
        var fixture = Context is { } context ? AuthorizedObservation.Create([native], ended ? [] : [channel], context)
            : AuthorizedObservation.ForManager(ended ? [] : [channel]);
        fixture.AddQueue(projection);
        demoTiles = demoTiles.Concat(OperatorTile.Create(fixture.Cards, fixture.ByCard)).ToArray();
        Session.Cards = Cards.Concat(fixture.Cards).ToArray();
        Session.Rows = Rows.Concat(fixture.Rows).ToArray();
    }
}
