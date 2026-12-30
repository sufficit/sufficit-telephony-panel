using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using System.Collections.Immutable;
using System.Net;
using System.Text.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Sufficit.EndPoints.Security;
using Sufficit.Identity.Authorization;
using Sufficit.Telephony.Panel;
using Sufficit.Telephony.Panel.Operations;
using Sufficit.Telephony.Panel.Security;

internal static class RepresentativePortfolioChecks
{
    public static async Task Run(Action<bool, string> check)
    {
        var own = Guid.NewGuid(); var child = Guid.NewGuid(); var foreign = Guid.NewGuid();
        var direct = new CurrentAuthorization(false, [own], [own]);
        var queried = new List<Guid>();
        Task<IEnumerable<Guid>> Read(Guid id, CancellationToken ct)
        { queried.Add(id); return Task.FromResult<IEnumerable<Guid>>(id == own ? [own, child, child, Guid.Empty] : [foreign]); }
        var expanded = await TelephonyPortfolio.Expand(direct, Read, default);
        check(expanded.PanelContexts.SetEquals([own, child]), "Representative keeps self and distinct direct customers");
        check(queried.SequenceEqual([own]) && !expanded.CanRead(foreign), "Portfolio expansion never traverses represented customers");
        check(expanded.CanMonitor(own) && !expanded.CanMonitor(child) && !expanded.Manager, "Representation never grants monitor or manager");
        queried.Clear();
        await TelephonyPortfolio.Expand(CurrentAuthorization.None, Read, default);
        await TelephonyPortfolio.Expand(new(true, [], []), Read, default);
        check(queried.Count == 0, "Denied and global permissions do not query portfolios");
        var revoked = await TelephonyPortfolio.Expand(direct, (_, _) => Task.FromResult<IEnumerable<Guid>>([]), default);
        check(!revoked.CanRead(child) && revoked.CanRead(own), "Ended relationship disappears without losing own access");
        try { await TelephonyPortfolio.Expand(direct, (_, _) => throw new InvalidOperationException("unavailable"), default); check(false, "Portfolio failure must propagate"); }
        catch (InvalidOperationException) { check(true, "Unavailable authority never produces expanded grants"); }

        var relationClock = new FakeClock();
        using var relations = new TelephonyPortfolioCache(relationClock);
        queried.Clear();
        await relations.Read(own, Read, default);
        await relations.Read(own, Read, default);
        check(queried.Count == 1, "Repeated API card reads share the short portfolio cache");
        relationClock.Now += TimeSpan.FromSeconds(11);
        try { await relations.Read(own, (_, _) => throw new InvalidOperationException("unavailable"), default); check(false, "Stale relation survived"); }
        catch (InvalidOperationException) { check(true, "Expired API relationships fail closed"); }
        check(!(await relations.Read(own, (_, _) => Task.FromResult<IEnumerable<Guid>>([]), default)).Any(), "API cache accepts relationship removal");

        var http = new FakeHttp { Body = JsonSerializer.Serialize(new[] { own, child }) };
        var clock = new FakeClock();
        using var client = new PanelPortfolioClient(http, clock);
        check((await client.Expand(direct, "token", default)).CanRead(child), "Panel reads expanded portfolio from API");
        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => client.Expand(direct, "token", default)));
        check(http.Requests == 1, "Concurrent portfolio reads share bounded cache");
        clock.Now += TimeSpan.FromSeconds(61); http.Status = HttpStatusCode.ServiceUnavailable;
        try { await client.Expand(direct, "token", default); check(false, "Expired portfolio must not survive failure"); }
        catch (HttpRequestException) { check(true, "No stale portfolio on failed refresh"); }
        http.Status = HttpStatusCode.OK; http.Body = JsonSerializer.Serialize(new[] { own });
        check(!(await client.Expand(direct, "token", default)).CanRead(child), "Portfolio revocation applies to same token");
        http.Body = JsonSerializer.Serialize(new[] { own, Guid.Empty });
        try { await client.Expand(direct, "another-token", default); check(false, "Global escalation must fail"); }
        catch (InvalidOperationException) { check(true, "Portfolio cannot turn a contextual grant global"); }
        check(!(await client.Expand(CurrentAuthorization.None, "token", default)).PanelAllowed, "Cached portfolio cannot revive revoked direct grant");

        var sessionHttp = new SessionHttp(own, child);
        using var sessions = new PanelSessions(sessionHttp, clock);
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new("sub", "representative")], "panel"));
        var properties = new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddHours(1) };
        properties.StoreTokens([new() { Name = "access_token", Value = "session-token" },
            new() { Name = "expires_at", Value = clock.Now.AddHours(1).ToString("O") }]);
        await sessions.StoreAsync(new AuthenticationTicket(principal, properties, "panel"));
        check((await sessions.AuthorizationAsync(principal, default)).CanRead(child), "Actual panel session sees represented context");
        check(await sessions.InitialContextAsync(principal, own, default) is null, "Representative landing opens aggregate instead of own-only context");
        check(await sessions.InitialContextAsync(principal, child, default) == child, "Explicit represented company remains selectable");

        EventsPanelCardInfo Card(string key) => new() { Label = "Same name", Kind = EventsPanelCardKind.PEER, Channels = ["^SIP/" + key] };
        var patterns = new EventsPanelCardInfo { Kind = EventsPanelCardKind.PEER, Label = "Bounds", Channels =
            ["^SIP/100$", "^PJSIP/wss-a_3.z", "^IAX2/key", "SIP/100", "^SIP/", "^SIP/x.*", "^SIP/x$extra",
             "^SIP/x$$", "^PJSIP/☃", "^IAX2/a/b", "^Local/123", "^sip/lower", "^SIP/a\n", "^SIP/[0-9]"] };
        check(AuthorizedObservation.OwnedEndpoints([patterns]).SetEquals(["SIP/100", "PJSIP/wss-a_3.z", "IAX2/key"]),
            "Only literal, anchored, nonempty device keys attribute unowned endpoint events");
        var ownCard = Card("own"); var childCard = Card("child");
        var catalogues = new Dictionary<Guid, EventsPanelCardInfo[]> { [own] = [ownCard, Card("idle")], [child] = [childCard, Card("idle")] };
        ObservedResource Peer(string id, string key, string account = "") => new(id, "pbx", "peer", "SIP/" + key, "available", "", "", account, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, new Dictionary<string, string>());
        var rows = new[] { Peer("own", "own"), Peer("child", "child"), Peer("ambiguous", "idle"), Peer("foreign", "child", foreign.ToString()), Peer("unknown", "foreign") };
        var view = AuthorizedObservation.ForPortfolio(catalogues, rows, expanded);
        check(view.Cards.Length == 4 && view.Rows.Length == 2, "Aggregate includes idle catalogues, excludes foreign and ambiguous observations");
        check(view.Rows.All(r => Guid.TryParse(r.Account, out var id) && expanded.CanRead(id)), "Attributed status carries exact catalogue context");
        var tiles = OperatorTile.Create(view.Cards, view.ByCard, true, view.CardContexts);
        check(tiles.Length == 4 && tiles.Select(t => t.Id).Distinct().Count() == 4, "Idle same-name endpoints retain separate company identities");
        check(tiles.All(t => t.ContextId == own || t.ContextId == child), "The owner is retained on idle tiles");
        var discovered = Peer("found", "new", child.ToString("N"));
        var augmented = AuthorizedObservation.ForPortfolio(catalogues,
            [..rows, discovered, Peer("existing", "own", own.ToString()), Peer("unowned", "new"),
            Peer("foreign-new", "extra", foreign.ToString()), discovered with { Id = "channel", Kind = "call", Key = "SIP/untrusted-12345678" }], expanded);
        check(augmented.Cards.Length == 5 && augmented.Rows.Any(r => r.Id == "found")
            && !augmented.Rows.Any(r => r.Id is "foreign-new" or "unowned" or "channel"), "Discovery needs explicit ownership and a device or queue");
        check(augmented.CardContexts[augmented.Cards.Single(c => c.Label == "SIP/new")] == child,
            "The discovered device has the represented company's context");
        var trunks = new[] { own, child }.Select(id => new OperatorTile("trunk", "Central", "pbx", EventsPanelCardKind.TRUNK, []) { ContextId = id });
        check(TrunkCardGrouping.Merge(trunks).Select(t => t.ContextId).Distinct().Count() == 2, "Equal trunk names across companies cannot collapse");
        var url = $"https://panel.test/board?representativeid={own:N}";
        check(BoardViewQuery.Parse(url).Parameters()["representativeid"] as string == own.ToString("N"), "Portfolio link round trip");
        foreach (var invalid in new[] { url + "&contextid=" + child, url + "&company=" + child, url + "&representativeid=" + own, url + "bad" })
            check(BoardViewQuery.Parse(invalid).RepresentativeId == Guid.Empty, "Ambiguous portfolio never selects the full exchange");
        await VerifyPortfolio(check, true);
        await VerifyPortfolio(check, false);
        view = AuthorizedObservation.ForPortfolio(catalogues, rows, direct);
        check(view.Cards.Length == 2 && view.Rows.All(r => r.Account == own.ToString("N")), "Revoked catalogue is excluded even when still cached");
    }
    private sealed class Provider(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(principal));
    }

    private static async Task VerifyPortfolio(Action<bool, string> check, bool manager)
    {
        var ids = Enumerable.Range(0, 159).Select(_ => Guid.NewGuid()).ToArray();
        var http = new PortfolioHttp(ids, manager);
        var clock = new FakeClock();
        using var sessions = new PanelSessions(http, clock);
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new("sub", "portfolio-test")], "panel"));
        var properties = new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddHours(1) };
        properties.StoreTokens([new() { Name = "access_token", Value = "portfolio-token" },
            new() { Name = "expires_at", Value = clock.Now.AddHours(1).ToString("O") }]);
        await sessions.StoreAsync(new AuthenticationTicket(principal, properties, "panel"));
        using var shared = new SharedTelemetry(new ConfigurationBuilder().Build(), NullLogger<SharedTelemetry>.Instance);
        using var pool = new OperationsPool(sessions, shared);
        var access = new OperationsAccess(new Provider(principal), sessions, pool, new OperationsApi(http), new([]), NullLogger<OperationsAccess>.Instance);
        if (manager)
        {
            var search = await access.Representatives(ids[0].ToString("N"), default);
            check(search.Single().Id == ids[0] && search.Single().Title == "Representative", "Manager search normalizes the identifier");
        }
        else
        {
            try { await access.Representatives("test", default); check(false, "Representative cannot search all companies"); }
            catch (UnauthorizedAccessException) { check(true, "Search restricted to managers"); }
            try { await access.Portfolio(ids[1], null, default); check(false, "A represented company is not a portfolio root"); }
            catch (UnauthorizedAccessException) { check(true, "A linked account cannot be used as the root"); }
        }
        var roster = await access.Portfolio(ids[0], null, default);
        check(roster.Companies.Count == 159 && roster.Companies[ids[1]] == "Customer 1", "159 portfolio companies with display titles");
        var snapshot = await access.Observation(null, [], default, roster);
        check(snapshot.Cards.Length == 159 && snapshot.CardContexts.Values.ToHashSet().SetEquals(ids), "Every idle company is represented, also for managers");
        var peers = OperatorTile.Create(snapshot.Cards, snapshot.ByCard, true, snapshot.CardContexts);
        check(peers.Length == ids.Length && BoardTotals.Reachable(peers) == 115
            && peers.Where(t => t.Status.Tone == "registered").Select(t => t.ContextId!.Value).ToHashSet().SetEquals(ids.Take(115)),
            "Portfolio keeps contacts when every inbound request times out, even with identical short numbers");
        check(http.Inbound == 6 && access.InboundUnavailable && !access.RegistrationUnavailable,
            "A large portfolio limits enrichment calls and marks the correct incomplete source");
        check(ReferenceEquals(roster, await access.Portfolio(ids[0], roster, default)), "Polling reuses the short-lived checked selection");
        await access.Observation(null, [], default, roster);
        check(http.Cards == 159 && http.Sales == (manager ? 1 : 0), "No customer access to commercial data and no repeated catalogue reads");
        if (!manager)
        {
            clock.Now = clock.Now.AddSeconds(65);
            http.Revoked = true;
            try { await access.Portfolio(ids[0], roster, default); check(false, "Revocation must clear old view"); }
            catch (UnauthorizedAccessException) { check(true, "Revoked representation is not cached beyond permission validity"); }
        }
        else
        {
            OperationsAccess Fresh() => new(new Provider(principal), sessions, pool, new OperationsApi(http), new([]), NullLogger<OperationsAccess>.Instance);
            var central = Fresh();
            var complete = await central.Observation(null, [], default);
            check(!central.RegistrationUnavailable && complete.Rows.Length > 0, "The whole exchange shows the registered devices");
            central = Fresh(); http.Presence = HttpStatusCode.ServiceUnavailable; http.PresenceReads = 0;
            await central.Observation(null, [], default);
            check(central.RegistrationUnavailable, "Without registrations the whole exchange stays on screen, marked as incomplete");
            await central.Observation(null, [], default);
            check(central.RegistrationUnavailable && http.PresenceReads == 1, "A failing source is not asked at every tick and stays marked");
            http.Presence = HttpStatusCode.Forbidden;
            try { await Fresh().Observation(null, [], default); check(false, "Refused registrations accepted"); }
            catch (UnauthorizedAccessException) { check(true, "A refused access is not an unavailable source"); }
            http.Presence = HttpStatusCode.OK;
            http.Revoked = true;
            try { await access.Portfolio(ids[0], null, default); check(false, "Mismatched portfolio accepted"); }
            catch (InvalidDataException) { check(true, "Wrong root rejected"); }
        }
    }

    private sealed class PortfolioHttp(Guid[] ids, bool manager) : HttpMessageHandler, IHttpClientFactory
    {
        public int Cards, Sales, Inbound, PresenceReads;
        public HttpStatusCode Presence = HttpStatusCode.OK;
        private readonly Guid[] endpoints = ids.Select(_ => Guid.NewGuid()).ToArray();
        public bool Revoked;
        public HttpClient CreateClient(string name) => new(this, false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(uri.Query);
            var path = uri.AbsolutePath.ToLowerInvariant();
            int Index(string field)
            {
                var index = Array.IndexOf(ids, Guid.Parse(query[field].ToString()));
                return index >= 0 ? index : throw new Exception("Foreign company");
            }
            object body;
            if (path == "/connect/userinfo") body = new { sub = "portfolio-test", role = manager ? "manager" : "customer",
                authorization = new { schemaVersion = 1, grants = manager ? Array.Empty<string>() : new[] { "telephony.panel:" + ids[0] } } };
            else if (!manager && path == "/telephony/panel/contexts") body = Revoked ? ids[..1] : ids;
            else if (manager && path == "/sales/representative/list" && query["filter"] == ids[0].ToString("D"))
                body = new[] { new { id = ids[0], title = "Representative", total = 158 } };
            else if (manager && path == "/sales/representative/customers" && query["onlyActive"] == "true"
                && query["includeRepresentative"] == "true" && Index("representativeId") == 0)
            {
                Sales++;
                body = ids.Select((id, i) => new { id, title = "Customer " + i, isRepresentative = i == 0 && !Revoked, activeServices = 1, balance = 12345 });
            }
            else if (!manager && path == "/contact/title") body = new { title = "Customer " + Index("contactid") };
            else if (path == "/telephony/panel/cards")
            {
                Interlocked.Increment(ref Cards);
                var endpoint = endpoints[Index("contextid")];
                body = new[] { new { kind = "PEER", label = "Ramal 6001", channels = new[] { $"^PJSIP/{endpoint:N}" } } };
            }
            else if (path == "/telephony/panel/inbound" && Index("contextid") >= 0)
            {
                Interlocked.Increment(ref Inbound);
                throw new TaskCanceledException("Simulated inbound HTTP timeout");
            }
            else if (path == "/telephony/panel/endpoint-presence")
            {
                Interlocked.Increment(ref PresenceReads);
                if (Presence != HttpStatusCode.OK) return Task.FromResult(new HttpResponseMessage(Presence));
                var now = DateTimeOffset.UtcNow;
                var selected = manager ? -1 : Index("contextid");
                var contacts = Enumerable.Range(0, 115).Where(i => manager || selected == i)
                    .Select(i => new EndpointRegistration(ids[i], endpoints[i], "6001", "Ramal 6001", "google", now, now.AddMinutes(10), null, null)).ToList();
                if (manager) contacts.Add(new(Guid.NewGuid(), Guid.NewGuid(), "6001", "Foreign", "google", now, now.AddMinutes(10), null, null));
                body = contacts;
            }
            else throw new Exception("Unexpected portfolio read " + path);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body)) });
        }
    }
    private sealed class SessionHttp(Guid own, Guid child) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            object body = request.RequestUri!.AbsolutePath == "/telephony/panel/contexts" ? new[] { own, child }
                : new { sub = "representative", authorization = new { schemaVersion = 1, grants = new[] { "telephony.panel:" + own } } };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body)) });
        }
    }
}
