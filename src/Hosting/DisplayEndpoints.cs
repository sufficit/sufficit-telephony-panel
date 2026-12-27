using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Sufficit.Telephony.Panel.Security;

namespace Sufficit.Telephony.Panel.Hosting;

/// <summary>
/// Monitoring display pairing: /display shows a code, staff pair it from the customer's panel access screen (Blazor),
/// the display signs in.
/// </summary>
public static class DisplayEndpoints
{
    /// <summary>Rate limiter policy shared by the anonymous pairing endpoints.</summary>
    public const string RateLimit = "display";

    public static IEndpointRouteBuilder MapDisplay(this IEndpointRouteBuilder source, string pathBase)
    {
        var cookiePath = pathBase.Length > 0 ? pathBase : "/";
        source.MapGet("/display", (HttpContext ctx, DisplayPairing display) =>
        {
            if (ctx.User.Identity?.IsAuthenticated == true && ctx.Request.Query["new"] != "1")
                return Results.Redirect(pathBase + "/board");
            string id, code;
            try { (id, code) = display.Begin(); }
            catch (InvalidOperationException) { return Results.StatusCode(503); }
            ctx.Response.Cookies.Append(DisplayPairing.Cookie, id, new CookieOptions
            { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax, MaxAge = DisplayPairing.CodeLifetime, Path = cookiePath });
            return Results.Content(DisplayPage.Html(DisplayPairing.Display(code), pathBase), "text/html; charset=utf-8");
        }).AllowAnonymous().RequireRateLimiting(RateLimit);

        source.MapGet("/display/status", (HttpContext ctx, DisplayPairing display) =>
            Results.Ok(new { status = display.Status(ctx.Request.Cookies[DisplayPairing.Cookie]) })).AllowAnonymous();

        source.MapGet("/display/complete", async (HttpContext ctx, DisplayPairing display, TimeProvider clock) =>
        {
            var paired = display.Take(ctx.Request.Cookies[DisplayPairing.Cookie]);
            ctx.Response.Cookies.Delete(DisplayPairing.Cookie, new CookieOptions { Path = cookiePath, Secure = true });
            if (paired is null) return Results.Redirect(pathBase + "/display");
            await ctx.SignInAsync(PanelAuthenticationRegistration.SessionScheme,
                new ClaimsPrincipal(DisplayPairing.Identity(paired)), DisplayPairing.Properties(paired, clock.GetUtcNow()));
            return Results.Redirect(pathBase + "/board?contextid=" + paired.Context.ToString("N"));
        }).AllowAnonymous();

        // Called by the Blazor panel access screen (server side). The enrollment code is the authorization.
        source.MapPost("/api/display/pair", async (DisplayPairRequest request, DisplayPairing display, CancellationToken ct) =>
            await display.PairAsync(request.Code, request.EnrollmentCode, ct) switch
            {
                DisplayPairing.PairResult.Paired => Results.Ok(new { status = "paired" }),
                DisplayPairing.PairResult.UnknownCode => Results.NotFound(new { status = "unknown_code" }),
                DisplayPairing.PairResult.NotDisplaySafe => Results.UnprocessableEntity(new { status = "not_display_safe" }),
                _ => Results.BadRequest(new { status = "invalid_enrollment" }),
            }).AllowAnonymous().DisableAntiforgery().RequireRateLimiting(RateLimit);
        return source;
    }
}
