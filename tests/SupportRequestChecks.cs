using System.Security.Claims;
using Sufficit.Identity.Authorization;
using Sufficit.Telephony.Panel.Security;

/// <summary>The support request names exactly the grant that is missing, never more.</summary>
static class SupportRequestChecks
{
    public static void Run(Action<bool, string> check)
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity([new("sub", "user-1"), new("name", "Ana"), new("email", "ana@example.com")], "test"));
        var customer = Guid.Parse("026246a851a7485991e0b06e1bebb045");
        var id = customer.ToString("N");
        var reader = new CurrentAuthorization(false, [customer], []);

        var monitor = SupportChat.Blocked("monitor-missing", user, reader, customer, "Clínica Sol", "/board", "eveo PJSIP/6001");
        check(monitor.Request == "telephony.monitor:" + id, "A reader without supervision is missing only the monitor grant");
        check(monitor.Context == $"{id} (Clínica Sol)" && monitor.Subject == "user-1" && monitor.Email == "ana@example.com",
            "The request identifies the customer by id and name, and the person");
        check(monitor.Reference.EndsWith("/board · eveo PJSIP/6001", StringComparison.Ordinal), "The reference ends with the page and the resource");

        var stranger = SupportChat.Blocked("monitor-missing", user, CurrentAuthorization.None, customer, "", "/board", "x");
        check(stranger.Request == $"telephony.panel:{id}, telephony.monitor:{id}", "Without any grant both the panel and the monitor grants are missing");
        check(stranger.Context == id, "Without a customer name only the id is shown");

        var foreign = SupportChat.Blocked("context-not-authorized", user, reader, Guid.NewGuid(), id, "/board", "x");
        check(foreign.Request.StartsWith("telephony.panel:", StringComparison.Ordinal) && !foreign.Request.Contains("monitor"),
            "A foreign customer asks for the panel grant only");
        check(!foreign.Context.Contains('('), "A customer name that is just an identifier is not repeated");

        var extension = SupportChat.Blocked("preferred-extension-missing", user, new CurrentAuthorization(true, [], []), Guid.Empty, "", "/", "x");
        check(extension.Request.Contains("preferred supervision extension") && extension.Context == "unknown",
            "A missing extension is not a grant request, and an unknown customer says so");
    }
}
