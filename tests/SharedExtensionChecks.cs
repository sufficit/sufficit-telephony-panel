using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Sufficit.Telephony.Panel;
using Sufficit.Telephony.Panel.Operations;
using Sufficit.Telephony.Panel.Security;

/// <summary>Queue members that belong to another company: who may read their registration, and what the others see.</summary>
internal static class SharedExtensionChecks
{
    private sealed class PrincipalProvider(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(principal));
    }
    private sealed class Http(bool manager, Guid company, EventsPanelCardInfo[] cards, EndpointRegistration[] devices) : HttpMessageHandler, IHttpClientFactory
    {
        public int Everyone;
        public bool CatalogueDown, EveryoneDown;
        public HttpClient CreateClient(string name) => new(this, false) { BaseAddress = new("http://127.0.0.1/") };
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            object body = uri.AbsolutePath switch
            {
                "/connect/userinfo" => new { sub = "shared", role = manager ? "manager" : "customer", authorization = new { schemaVersion = 1, grants = manager ? [] : new[] { "telephony.panel:" + company } } },
                "/telephony/panel/contexts" => new[] { company },
                "/telephony/panel/cards" => cards,
                "/telephony/panel/endpoint-presence" => uri.Query.Contains("contextid") ? devices.Where(d => d.ContextId == company).ToArray() : devices,
                _ => throw new InvalidOperationException(uri.AbsolutePath)
            };
            var global = uri.AbsolutePath.EndsWith("endpoint-presence") && !uri.Query.Contains("contextid");
            if (global) Interlocked.Increment(ref Everyone);
            var down = global && EveryoneDown || uri.AbsolutePath.EndsWith("cards") && CatalogueDown;
            return Task.FromResult(new HttpResponseMessage(down ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK)
                { Content = new StringContent(JsonSerializer.Serialize(body, new JsonSerializerOptions(JsonSerializerDefaults.Web))) });
        }
    }

    public static async Task Run(Action<bool, string> check)
    {
        var company = Guid.NewGuid(); var other = Guid.NewGuid();
        var own = Guid.NewGuid(); var idle = Guid.NewGuid(); var shared = Guid.NewGuid(); var stranger = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        EndpointRegistration Device(Guid context, Guid id) => new(context, id, "0000006001", "6001", "eveo-voip", now, now.AddMinutes(5), null, null);
        EventsPanelCardInfo Card(Guid id) => new() { Kind = EventsPanelCardKind.PEER, Label = "x", Channels = [$"^PJSIP/{id:N}"] };
        async Task<ExtensionRegistrations> Read(Http http, params Guid[] members)
        {
            var clock = new FakeClock();
            using var sessions = new PanelSessions(http, clock);
            var principal = new ClaimsPrincipal(new ClaimsIdentity([new("sub", "shared")], "panel"));
            var properties = new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddHours(1) };
            properties.StoreTokens([new() { Name = "access_token", Value = "shared-" + Guid.NewGuid() }, new() { Name = "expires_at", Value = clock.Now.AddHours(1).ToString("O") }]);
            await sessions.StoreAsync(new AuthenticationTicket(principal, properties, "panel"));
            using var telemetry = new SharedTelemetry(new ConfigurationBuilder().Build(), NullLogger<SharedTelemetry>.Instance);
            using var pool = new OperationsPool(sessions, telemetry);
            var access = new OperationsAccess(new PrincipalProvider(principal), sessions, pool, new OperationsApi(http), new([]), NullLogger<OperationsAccess>.Instance);
            return await access.ExtensionRegistrations(company, members.Select(m => m.ToString("N")).ToArray(), default);
        }
        Http Api(bool manager) => new(manager, company, [Card(own), Card(idle)], [Device(company, own), Device(other, shared), Device(other, stranger)]);
        bool Has(ExtensionRegistrations r, Guid id) => r.For(company, id.ToString("N")).Length == 1;
        bool Proves(ExtensionRegistrations r, Guid id) => r.Proves(id.ToString("N"));

        var api = Api(true);
        var manager = await Read(api, own, idle, shared);
        check(Has(manager, own) && Has(manager, shared) && !Has(manager, idle) && Proves(manager, idle), "A manager sees the registration of a shared member");
        check(manager.Rows.All(r => r.EndpointId != stranger), "Devices of the other company that are not members stay out");
        api = Api(true);
        await Read(api, own, idle);
        check(api.Everyone == 0, "Without shared members the other companies are not read");

        api = Api(false);
        var customer = await Read(api, own, idle, shared);
        check(api.Everyone == 0 && Has(customer, own) && !Has(customer, shared), "A customer never reads another company");
        check(Proves(customer, idle) && !Proves(customer, shared), "A customer's shared member is unknown, not unregistered");

        api = Api(true); api.EveryoneDown = true;
        var partial = await Read(api, own, shared);
        check(Has(partial, own) && !Proves(partial, shared), "A failed read of the owner keeps the company's devices and proves nothing");
        api = Api(true); api.CatalogueDown = true;
        var blind = await Read(api, own, shared);
        check(Has(blind, own) && !Proves(blind, shared), "Without the catalogue nobody is called unregistered");
    }
}
