using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Components.Authorization;
using Sufficit.Telephony.Panel.Operations;
using Sufficit.Telephony.Panel.Security;

/// <summary>Extensions of the queue page: read per company, with the registered devices as evidence.</summary>
internal static class QueueExtensionChecks
{
    private sealed class PrincipalProvider(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(principal));
    }
    /// <summary>Manager access; the reading of every company has no extensions, the one of a company has.</summary>
    private sealed class Http(Guid node, Guid company, Guid other, string extension, FakeClock clock) : HttpMessageHandler, IHttpClientFactory
    {
        public List<Guid> Requested { get; } = [];
        public bool Down;
        public HttpClient CreateClient(string name) => new(this, false);
        private QueueBoardSnapshot Sample(Guid context, int waiting, QueueAgentPresence[]? agents) => new(context.ToString("N"), node.ToString("N"), clock.Now, true, false,
            [new QueueBoardQueue(context.ToString("N"), "Principal", waiting, 0, clock.Now)], [], agents);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            object body;
            if (path == "/connect/userinfo") body = new { sub = "queue-extensions", role = "manager", authorization = new { schemaVersion = 1, grants = Array.Empty<string>() } };
            else if (path == $"/api/queue/nodes/{node:N}/snapshot") body = new { nodeId = node.ToString("N"), snapshots = new[] { Sample(company, 3, null), Sample(other, 1, null) } };
            else
            {
                var context = Guid.Parse(path.Split('/')[4]); Requested.Add(context);
                if (Down) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                body = Sample(context, 9, [new(context.ToString("N"), extension, default, null, null, null, Monitored: false)]);
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body, new JsonSerializerOptions(JsonSerializerDefaults.Web))) });
        }
    }

    public static async Task Run(Action<bool, string> check)
    {
        var company = Guid.NewGuid(); var other = Guid.NewGuid(); var node = Guid.NewGuid(); var endpoint = Guid.NewGuid();
        var clock = new FakeClock(); var http = new Http(node, company, other, endpoint.ToString("N"), clock);
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new("sub", "queue-extensions")], "panel"));
        var properties = new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddHours(1) };
        properties.StoreTokens([new() { Name = "access_token", Value = "queue-extensions-test" }, new() { Name = "expires_at", Value = clock.Now.AddHours(1).ToString("O") }]);
        using var sessions = new PanelSessions(http, clock);
        await sessions.StoreAsync(new AuthenticationTicket(principal, properties, "panel"));
        var key = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(key, new string('x', 40));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(key, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            QueueBoardAccess Access(QueueBoardReader reader) => new(new PanelAccess(new PrincipalProvider(principal), sessions), reader);
            QueueBoardReader Reader() => new([new("test-node", node, [], "http://127.0.0.1/", key, true)], http, clock);
            using var reader = Reader();
            var access = Access(reader);
            var all = await access.Read(null, default);
            check(all.Length == 2 && all.All(s => s.Snapshot!.Agents is null), "The reading of every company has no extensions");
            check(ReferenceEquals(await access.WithAgents(all, null, default), all) && http.Requested.Count == 0, "Without a company nothing else is read");
            var chosen = await access.WithAgents(all, company, default);
            check(http.Requested.SequenceEqual([company]), "Only the chosen company is read");
            check(chosen.Length == 2 && chosen.Single(s => s.ContextId == company).Snapshot is { Agents.Length: 1 } read && read.Queues[0].Waiting == 3
                && chosen.Single(s => s.ContextId == other).Snapshot!.Agents is null, "Extensions are added and the queue activity already read is kept");
            http.Down = true;
            using var failing = Reader();
            var kept = await Access(failing).WithAgents(all, company, default);
            check(kept.All(s => s.Available && s.Snapshot!.Agents is null), "A failed extension read never hides the queues");

            var now = DateTimeOffset.UtcNow;
            var device = new EndpointRegistration(company, endpoint, "0000006001", "6001 Recepção", "eveo-voip", now, now.AddMinutes(5), "192.0.2.7", "Synthetic Phone");
            QueueAgentOverview Agent(ExtensionRegistrations? registrations, string search = "") => QueueMonitorOverview.Build(chosen, now, search, registrations: registrations).Agents.Single();
            check(Agent(null) is { ObservedAt: null } blank && blank.State(now) == "No current data", "An extension nobody watches has no invented date or state");
            var known = Agent(new([device], true), "Recepção");
            check(known.State(now) == "Registered" && known.IsRegistered(now) && known.ObservedAt == now && known.Contacts.Single().IpAddress == "192.0.2.7",
                "A registered device gives state, time and contact, and is found by name");
            check(Agent(new([], true)).State(now) == "No registration found", "No device after every source answered");
            check(Agent(new([], false)).State(now) == "No current data", "A missing source never reads as an extension without a device");
            check(Agent(new([device with { ContextId = other }], true)).State(now) == "No registration found", "Another company's device is never used");
            var shared = device with { ContextId = other };
            check(Agent(new([shared], true) { Outside = new HashSet<Guid> { endpoint }, OutsideRead = true }).State(now) == "Registered", "A member shared by another company shows its registration there");
            check(Agent(new([], true) { Outside = new HashSet<Guid> { endpoint } }).State(now) == "No current data", "Who cannot read the owner never sees a shared member as unregistered");
            check(new ExtensionRegistrations([device], true).For(company, "0000006001").Length == 1 && new ExtensionRegistrations([device], true).For(company, "6001").Length == 0,
                "A legacy title matches exactly, a short number never does");

            var watched = new QueueAgentPresence(company.ToString("N"), endpoint.ToString("N"), now, false, false, false);
            var source = chosen.Single(s => s.ContextId == company);
            var overview = QueueMonitorOverview.Build([source with { Snapshot = source.Snapshot! with { Agents = [watched] } }], now, registrations: new([device], true));
            check(overview.Agents.Single().State(now) == "Unregistered", "Current presence of the queues decides over the registration list");

            var legacy = new LegacySipPresence(now.ToUnixTimeSeconds(), [new(company, endpoint, "0000006001", "OK"), new(other, Guid.NewGuid(), "0000006002", "OK")]);
            check(legacy.Registrations(r => r.ContextId == company) is [{ Node: "google-voip" } sip] && sip.EndpointId == endpoint && legacy.Current(now) && !legacy.Current(now.AddMinutes(7)),
                "Legacy SIP evidence is limited to the company and to its collection interval");
        }
        finally { File.Delete(key); }
    }
}
