using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Sufficit.Telephony.Panel.Security;

/// <summary>Identities the panel builds by itself (impersonation and displays) never carry a role.</summary>
static class SessionIdentityChecks
{
    public static void Run(Action<bool, string> check)
    {
        var manager = new ClaimsPrincipal(new ClaimsIdentity([new("sub", "manager-1"), new("name", "Ana"), new("role", "manager"),
            new("panel_session", "handle-1")], "panel", "name", "role"));
        var context = Guid.NewGuid();
        var person = new ClaimsPrincipal(PanelImpersonation.PersonIdentity(manager, "person-1", null, "return-1", context));
        check(person.FindFirstValue("sub") == "person-1" && person.Identity!.Name == "person-1", "The impersonated subject is the person, named by id when Identity sent no name");
        check(!person.Claims.Any(c => c.Type == "role") && !person.IsInRole("manager"), "The manager role is never copied to the impersonated identity");
        check(person.FindFirstValue(PanelImpersonation.ActorClaim) == "manager-1" && person.FindFirstValue(PanelImpersonation.ActorNameClaim) == "Ana",
            "The acting manager stays recorded");
        check(person.FindFirstValue(PanelImpersonation.ReturnSessionClaim) == "return-1", "The parked manager session is referenced");
        check(person.FindFirstValue(PanelImpersonation.ContextClaim) == context.ToString("N"), "The requested customer is recorded");
        check(person.FindFirst("panel_session") is null, "The manager session handle is not inherited");
        check(PanelImpersonation.IsImpersonating(person) && !PanelImpersonation.IsImpersonating(manager), "Impersonation is detected by the actor claim");
        check(PanelImpersonation.PersonIdentity(manager, "person-1", "Bia", "return-1", Guid.Empty).FindFirst(PanelImpersonation.ContextClaim) is null,
            "No customer claim without a requested customer");

        var parked = PanelImpersonation.WithoutSessionHandle(manager);
        check(parked.FindFirst("panel_session") is null && parked.HasClaim("role", "manager") && parked.Name == "Ana",
            "The parked manager identity keeps everything but the session handle");

        // AuthenticationProperties keeps whole seconds.
        var expires = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()).AddMinutes(30);
        var properties = PanelImpersonation.PersonProperties(new("token-1", expires, "Bia"));
        check(properties.ExpiresUtc == expires && properties.GetTokenValue("access_token") == "token-1" && properties.GetTokenValue("refresh_token") is null
            && !properties.IsPersistent, "An impersonation session ends with its token and cannot be renewed");

        var paired = new DisplayPairing.Paired("display-1", "Sala 2", context, "access-1", "refresh-1", expires);
        var display = new ClaimsPrincipal(DisplayPairing.Identity(paired));
        check(display.FindFirstValue("sub") == "display-1" && display.FindFirstValue("panel_kind") == "display" && display.Identity!.Name == "Sala 2",
            "A display identity carries its subject, name and kind");
        check(!display.Claims.Any(c => c.Type == "role") && !PanelImpersonation.IsImpersonating(display), "A display identity has no role and no actor");
        var now = expires.AddMinutes(-30);
        var displayProperties = DisplayPairing.Properties(paired, now);
        check(displayProperties.IsPersistent && displayProperties.ExpiresUtc == now.Add(DisplayPairing.SessionLifetime)
            && displayProperties.GetTokenValue("refresh_token") == "refresh-1" && displayProperties.GetTokenValue("access_token") == "access-1",
            "A display session is persistent and keeps the refresh token on the server");
    }
}
