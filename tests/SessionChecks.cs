using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Sufficit.Telephony.Panel.Security;

/// <summary>Server-side session store: role revocation, token expiry and Identity failures all deny access.</summary>
static class SessionChecks
{
    public static async Task Run(Action<bool, string> Check)
    {
        var clock = new FakeClock();
        var http = new FakeHttp { Body = "{\"sub\":\"operator-a\",\"role\":[\"manager\"]}" };
        using var sessions = new PanelSessions(http, clock);
        AuthenticationTicket Ticket(string subject, DateTimeOffset? expiry = null)
        {
            var principal = new ClaimsPrincipal(new ClaimsIdentity([new("sub", subject), new("role", "manager")], "panel", "name", "role"));
            var properties = new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddHours(1) };
            properties.StoreTokens([new() { Name = "access_token", Value = "synthetic-" + Guid.NewGuid().ToString("N") }, new() { Name = "expires_at", Value = (expiry ?? clock.Now.AddHours(1)).ToString("O") }]);
            return new(principal, properties, "panel");
        }
        Check(!await sessions.IsManagerAsync(new ClaimsPrincipal(), default), "Anonymous must fail closed");
        var ticket = Ticket("operator-a");
        var key = await sessions.StoreAsync(ticket);
        Check(key.Length == 32 && Guid.TryParseExact(key, "N", out _), "Session handles follow compact UUID format");
        Check(await sessions.IsManagerAsync(ticket.Principal, default), "Current manager accepted");
        await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => sessions.IsManagerAsync(ticket.Principal, default)));
        Check(http.Requests == 1, "Concurrent cache hits do not fan out identity queries");
        http.Body = "{\"sub\":\"operator-a\",\"role\":[\"user\"]}";
        clock.Now = clock.Now.AddSeconds(61);
        Check(!await sessions.IsManagerAsync(ticket.Principal, default), "Removed manager role rejected after bounded TTL");
        Check(await sessions.RetrieveAsync(key) is null, "Revoked session evicted");
        var wrong = Ticket("operator-b"); await sessions.StoreAsync(wrong);
        http.Body = "{\"sub\":\"operator-a\",\"role\":[\"manager\"]}";
        Check(!await sessions.IsManagerAsync(wrong.Principal, default), "Userinfo subject mismatch rejected");
        var expired = Ticket("operator-a", clock.Now.AddSeconds(-1)); await sessions.StoreAsync(expired);
        Check(!await sessions.IsManagerAsync(expired.Principal, default), "Expired token rejected independently of role cache");
        var failure = Ticket("operator-a"); await sessions.StoreAsync(failure);
        http.Status = System.Net.HttpStatusCode.ServiceUnavailable;
        Check(!await sessions.IsManagerAsync(failure.Principal, default), "Identity failure cannot grant access");
        http.Status = System.Net.HttpStatusCode.OK; http.Body = "not json";
        Check(!await sessions.IsManagerAsync(failure.Principal, default), "Malformed identity response denied");
        http.Body = "{\"sub\":\"operator-a\",\"role\":\"manager\"}";
        Check(await sessions.IsManagerAsync(failure.Principal, default), "Scalar role works on recovery");
        await sessions.RemoveAsync(failure.Principal.FindFirstValue("panel_session")!);
        Check(!await sessions.IsManagerAsync(failure.Principal, default), "Logout invalidates existing circuit access");
    }
}
