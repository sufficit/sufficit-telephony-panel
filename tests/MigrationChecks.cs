using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Sufficit.Telephony.Panel.Migration;
using Sufficit.Telephony.Panel.Security;

static class MigrationChecks
{
    public static async Task Run(Action<bool, string> check)
    {
        var clock = new FakeClock();
        var client = new FakeHttp { Body = """{"sub":"user","role":["manager"]}""" };
        using var sessions = new PanelSessions(client, clock);
        var http = new DefaultHttpContext();
        http.Request.Method = "GET";
        http.Request.Headers.Accept = "text/html";
        http.Request.Path = "/migration";
        check(AutoSignIn.Applies(http.Request, false) && PanelReturnUrl.Validate("/migration", "") == "/migration", "Manager deep link");
        check(!await RegistrationMigration.AllowedAsync(http, sessions), "Anonymous denied");
        var identity = new ClaimsIdentity([new Claim("sub", "user"), new Claim("role", "administrator")], "panel", "name", "role");
        http.User = new ClaimsPrincipal(identity);
        var props = new AuthenticationProperties();
        props.StoreTokens([new AuthenticationToken { Name = "access_token", Value = "fixture" },
            new AuthenticationToken { Name = "expires_at", Value = clock.Now.AddHours(1).ToString("o") }]);
        await sessions.StoreAsync(new AuthenticationTicket(http.User, props, "panel"));
        check(!await RegistrationMigration.AllowedAsync(http, sessions), "Administrator alone denied");
        identity.AddClaim(new Claim("role","manager"));
        check(await RegistrationMigration.AllowedAsync(http, sessions), "Active manager accepted");
        var actor = new Claim(PanelImpersonation.ActorClaim, "operator");
        identity.AddClaim(actor);
        check(!await RegistrationMigration.AllowedAsync(http, sessions), "Impersonation denied");
        identity.RemoveClaim(identity.FindFirst(PanelImpersonation.ActorClaim)!);
        clock.Now = clock.Now.AddMinutes(2);
        client.Body = """{"sub":"user","role":["administrator"]}""";
        check(!await RegistrationMigration.AllowedAsync(http, sessions), "Revoked manager denied even with stale role");

        var path = Path.GetTempFileName();
        async Task<int?> Status() => ((IStatusCodeHttpResult)await RegistrationMigration.SnapshotAsync(path,clock,default)).StatusCode;
        try
        {
            check(await Status() == 503, "Empty snapshot unavailable");
            await File.WriteAllTextAsync(path, "{");
            check(await Status() == 503, "Partial snapshot unavailable");
            await File.WriteAllTextAsync(path, System.Text.Json.JsonSerializer.Serialize(new {
                ts = clock.Now.ToUnixTimeSeconds(), @base = 1, rows = new[] { new { code="0000000000" } }, states = new[] { "Migrar" }
            }));
            check((await Status()) is null or 200, "Fresh snapshot available");
            clock.Now = clock.Now.AddMinutes(16);
            check(await Status() == 503, "Stale snapshot hidden");
            check(typeof(RegistrationMigration).Assembly.GetManifestResourceNames()
                .Contains("Sufficit.Telephony.Panel.Migration.Index.html"), "Migration template embedded");
        }
        finally { File.Delete(path); }
    }
}
