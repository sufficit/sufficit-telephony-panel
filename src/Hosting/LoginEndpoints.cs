using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Sufficit.Telephony.Panel.Security;

namespace Sufficit.Telephony.Panel.Hosting;

/// <summary>Sign-in challenge, sign-out, automatic sign-in of anonymous navigations and the denied-access support context.</summary>
public static class LoginEndpoints
{
    /// <summary>Runs after authentication: anonymous page navigations start the Identity sign-in on their own.</summary>
    public static IApplicationBuilder UseAutomaticSignIn(this IApplicationBuilder source, string pathBase) => source.Use(async (ctx, next) =>
    {
        if (AutoSignIn.Applies(ctx.Request, ctx.User.Identity?.IsAuthenticated == true))
        {
            // A sign-in that just finished and still lands here unauthenticated would loop until Identity rate-limits
            // (2026-11-06). Stop at the landing page instead and keep the evidence in the log.
            if (AutoSignIn.CompletedAttempt(ctx.Request))
            {
                var sent = ctx.Request.Headers.Cookie.SelectMany(h => (h ?? "").Split(';')).Select(c => c.Trim())
                    .Where(c => c.StartsWith("__Host-Sufficit.Telephony.Panel", StringComparison.Ordinal)
                        || c.StartsWith("__Secure-Sufficit.Telephony.Panel", StringComparison.Ordinal))
                    .Select(c => c.Split('=')[0]).ToArray();
                ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Panel.Login")
                    .LogWarning("Automatic sign-in stopped: the previous attempt did not produce a usable session (panel cookies sent: {Cookies})",
                        sent.Length == 0 ? "none" : string.Join(", ", sent));
                ctx.Response.Redirect(pathBase + "/?login=failed");
                return;
            }
            ctx.Response.Redirect(AutoSignIn.LoginPath(ctx.Request, pathBase));
            return;
        }
        // A request that is authenticated clears the attempt marker, so the next expiry can sign in again.
        if (ctx.User.Identity?.IsAuthenticated == true) AutoSignIn.ClearAttempt(ctx, pathBase);
        await next();
    });

    public static IEndpointRouteBuilder MapLogin(this IEndpointRouteBuilder source, string pathBase)
    {
        source.MapGet("/login", async (HttpContext ctx) =>
        {
            try
            {
                var returnUrl = ctx.Request.Query["returnUrl"].ToString();
                var safeReturn = PanelReturnUrl.Validate(returnUrl, pathBase);
                AutoSignIn.ClearAttempt(ctx, pathBase);
                var challenge = AutoSignIn.Challenge(safeReturn, ctx.Request.Query["automatic"] == "1");
                // fresh=1: a new Identity authentication (max_age=0), required by "Entrar como" for an old sign-in.
                if (ctx.Request.Query["fresh"] == "1")
                    challenge = new OpenIdConnectChallengeProperties(challenge.Items) { RedirectUri = challenge.RedirectUri, MaxAge = TimeSpan.Zero };
                await ctx.ChallengeAsync(PanelAuthenticationRegistration.ChallengeScheme, challenge);
            }
            catch (Exception error) when (!ctx.Response.HasStarted && !ctx.RequestAborted.IsCancellationRequested)
            {
                // Discovery/PAR can fail before a remote callback (e.g. an unprovisioned
                // client). Fail closed with a useful screen, not an unhandled blank 500.
                ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Panel.Login")
                    .LogWarning("Identity challenge unavailable ({ErrorType})", error.GetType().Name);
                ctx.Response.Clear();
                ctx.Response.Headers["Cache-Control"] = "no-store";
                ctx.Response.Redirect(pathBase + "/?login=failed");
            }
        });
        // Support chat context for a denied sign-in: read from the short-lived protected cookie, never from query input.
        source.MapGet("/support/denied", (HttpContext ctx, SupportChat support) =>
        {
            if (!support.Enabled) return Results.NotFound();
            var request = support.UnprotectDenied(ctx.Request.Cookies[SupportChat.DeniedCookie]);
            return request is null ? Results.NotFound()
                : Results.Ok(support.Payload(request, ctx.Request.Query["locale"] == "pt-BR" ? "pt-BR" : "en", ctx.Request.Query["dark"] == "true"));
        });
        source.MapPost("/logout", async (HttpContext ctx) =>
        {
            await ctx.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(ctx);
            await ctx.SignOutAsync(PanelAuthenticationRegistration.SessionScheme);
            // ?signedout=1 keeps the landing page instead of starting a new automatic sign-in.
            return Results.LocalRedirect(pathBase + "/?signedout=1");
        });
        return source;
    }
}
