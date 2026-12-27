using System.Net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.HttpOverrides;
using Sufficit.Identity.Authorization;
using Sufficit.Telephony.Panel.Migration;
using Sufficit.Telephony.Panel.Security;

namespace Sufficit.Telephony.Panel.Hosting;

/// <summary>Session cookie backed by the server-side ticket store, plus the Identity OIDC challenge.</summary>
public static class PanelAuthenticationRegistration
{
    public const string SessionScheme = "panel";
    public const string ChallengeScheme = "oidc";
    public const string ManagerPolicy = "manager";

    public static IServiceCollection AddPanelAuthentication(this IServiceCollection source, IConfiguration configuration, PanelOptions options, string pathBase)
    {
        source.AddAuthentication(o =>
        {
            o.DefaultScheme = SessionScheme;
            o.DefaultChallengeScheme = ChallengeScheme;
        }).AddCookie(SessionScheme, o =>
        {
            // __Host-: host-only, Path=/, no Domain. A stale same-name cookie from an older deployment (domain-wide or
            // another path) was sent first and hid the fresh session, so sign-in looped (2026-11-06).
            o.Cookie.Name = "__Host-Sufficit.Telephony.Panel";
            o.Cookie.Path = "/";
            o.Cookie.HttpOnly = true;
            o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.ExpireTimeSpan = TimeSpan.FromHours(8);
            o.SlidingExpiration = false;
            o.Events.OnValidatePrincipal = async ctx =>
            {
                if (!(await ctx.HttpContext.RequestServices.GetRequiredService<PanelSessions>()
                    .AuthorizationAsync(ctx.Principal!, ctx.HttpContext.RequestAborted)).PanelAllowed) ctx.RejectPrincipal();
            };
            o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
            o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
        }).AddOpenIdConnect(ChallengeScheme, o =>
        {
            o.Authority = options.IdentityAuthority;
            o.ClientId = "sufficit-telephony-panel";
            o.ClientSecret = configuration["Identity:ClientSecret"];
            o.SignInScheme = SessionScheme;
            o.ResponseType = "code";
            o.UsePkce = true;
            // Keep the already registered callback while the dedicated UI moves to root.
            if (pathBase.Length == 0) o.CallbackPath = "/telephony-panel/signin-oidc";
            // The current Identity manifest grants authorization/token but not PAR.
            // Explicitly use the supported authorization-code + PKCE flow; do not request
            // unrelated administrative permissions or modify the shared Identity service.
            o.PushedAuthorizationBehavior = PushedAuthorizationBehavior.Disable;
            o.SaveTokens = true;
            o.MapInboundClaims = false;
            o.GetClaimsFromUserInfoEndpoint = true;
            o.Scope.Clear();
            // The already-provisioned entitlements scope supplies the legacy Endpoints
            // audience. It does not authorize Panel access: these two permission values
            // are excluded by Identity and resolved separately through current UserInfo.
            foreach (var scope in new[] { "openid", "profile", "roles", "entitlements" }) o.Scope.Add(scope);
            o.ClaimActions.MapUniqueJsonKey("role", "role");
            o.TokenValidationParameters.NameClaimType = "name";
            o.TokenValidationParameters.RoleClaimType = "role";
            o.Events.OnTokenValidated = ctx => TokenValidated(ctx, pathBase);
            o.Events.OnTicketReceived = ctx =>
            {
                AutoSignIn.TicketReceived(ctx.HttpContext, ctx.Properties);
                return Task.CompletedTask;
            };
            o.Events.OnRemoteFailure = ctx => RemoteFailure(ctx, pathBase);
        });
        source.AddOptions<CookieAuthenticationOptions>(SessionScheme)
            .Configure<PanelSessions>((o, store) => o.SessionStore = store);
        // Challenge the API through the session cookie. An OIDC challenge fetches discovery
        // metadata before its redirect event, even when the client only needs a 401.
        source.AddAuthorization(o =>
        {
            o.AddPolicy(ManagerPolicy, p => p.AddAuthenticationSchemes(SessionScheme).RequireAuthenticatedUser().RequireRole("manager"));
            RegistrationMigration.AddPolicy(o);
        });
        source.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            o.ForwardLimit = 1;
            o.KnownProxies.Add(IPAddress.Loopback);
        });
        return source;
    }

    private static async Task TokenValidated(TokenValidatedContext ctx, string pathBase)
    {
        var log = ctx.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Panel.Login");
        var subject = ctx.Principal?.FindFirst("sub")?.Value;
        var token = ctx.TokenEndpointResponse?.AccessToken;
        // Identity authenticated the person; the panel still needs its own permission. Deny here,
        // before creating a session, so the user sees "no access" instead of a failed sign-in.
        var permissions = subject is null || string.IsNullOrEmpty(token) ? CurrentAuthorization.None
            : await ctx.HttpContext.RequestServices.GetRequiredService<PanelSessions>().PermissionsAsync(subject, token, ctx.HttpContext.RequestAborted);
        if (!permissions.PanelAllowed)
        {
            log.LogWarning("Sign-in denied: subject {Subject} has no panel permission", subject ?? "unknown");
            // Keep only what support needs (no tokens) for 10 minutes, so the denial page can open the chat.
            var support = ctx.HttpContext.RequestServices.GetRequiredService<SupportChat>();
            ctx.Response.Cookies.Append(SupportChat.DeniedCookie, support.ProtectDenied(SupportChat.Denied(ctx.Principal, permissions)), new CookieOptions
            { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax, MaxAge = TimeSpan.FromMinutes(10), Path = pathBase.Length > 0 ? pathBase : "/" });
            ctx.HandleResponse();
            ctx.Response.Redirect(pathBase + "/?login=denied");
            return;
        }
        log.LogWarning("Sign-in completed for subject {Subject} (manager: {Manager})", subject, permissions.Manager);
    }

    private static async Task RemoteFailure(RemoteFailureContext ctx, string pathBase)
    {
        ctx.HandleResponse();
        // A failed callback (stale/duplicate state, missing correlation cookie) does not
        // sign anyone out: a session already present in this browser stays active.
        // Tell the user which account remains instead of a misleading "failed" over live data.
        var existing = await ctx.HttpContext.AuthenticateAsync(SessionScheme);
        var subject = existing.Succeeded ? existing.Principal?.FindFirst("sub")?.Value : null;
        ctx.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Panel.Login")
            .LogWarning("Sign-in callback failed ({Failure}); existing session kept for subject {Subject}",
                ctx.Failure?.GetType().Name ?? "unknown", subject ?? "none");
        ctx.Response.Redirect(pathBase + (subject is null ? "/?login=failed" : "/?login=kept"));
    }
}
