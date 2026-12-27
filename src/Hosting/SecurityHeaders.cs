using Sufficit.Telephony.Panel.Security;

namespace Sufficit.Telephony.Panel.Hosting;

/// <summary>Response headers applied to every request before authentication.</summary>
public static class SecurityHeaders
{
    private const string MigrationPolicy = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; object-src 'none'; base-uri 'self'; form-action 'none'; frame-ancestors 'none'";

    /// <summary>
    /// Policy of the interactive pages. Scripts come only from the panel itself and, when the support chat is
    /// configured, from the chat origin (its SDK and widget frame). Inline styles stay allowed because components
    /// position and size elements through style attributes; inline scripts are not. Product icons of the sign-in
    /// page are images served by the landing pages service.
    /// </summary>
    public static string ContentPolicy(string? supportOrigin, string frameAncestors, bool inlineScript = false, string? imageOrigin = null)
    {
        var support = supportOrigin is { Length: > 0 } ? " " + supportOrigin : "";
        return "default-src 'self'; "
            + $"script-src 'self'{(inlineScript ? " 'unsafe-inline'" : "")}{support}; "
            + "style-src 'self' 'unsafe-inline'; "
            + $"img-src 'self' data: blob:{support}{(imageOrigin is { Length: > 0 } ? " " + imageOrigin : "")}; "
            + "font-src 'self' data:; "
            + "connect-src 'self'; "
            + $"frame-src {(support.Length > 0 ? support.TrimStart() : "'none'")}; "
            + "object-src 'none'; base-uri 'self'; form-action 'self'; "
            + $"frame-ancestors {frameAncestors}";
    }

    public static IApplicationBuilder UsePanelSecurityHeaders(this IApplicationBuilder source, PanelOptions options)
    {
        var support = source.ApplicationServices.GetRequiredService<SupportChat>();
        var supportOrigin = support.Enabled ? new Uri(support.BaseUrl).GetLeftPart(UriPartial.Authority) : null;
        var landing = source.ApplicationServices.GetRequiredService<Showcase.ProductShowcase>().Origin;
        var pages = ContentPolicy(supportOrigin, "'none'", imageOrigin: landing);
        var embedded = ContentPolicy(supportOrigin, options.FrameAncestors.Trim(), imageOrigin: landing);
        // The pairing screen is a static page with one inline polling script and no user content.
        var display = ContentPolicy(null, "'none'", inlineScript: true);
        return source.Use(async (ctx, next) =>
        {
            var path = ctx.Request.Path.Value?.TrimEnd('/') ?? "";
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
            ctx.Response.Headers["X-Frame-Options"] = "DENY";
            ctx.Response.Headers["Cache-Control"] = "no-store";
            ctx.Response.Headers.ContentSecurityPolicy = path.Equals("/migration", StringComparison.OrdinalIgnoreCase) ? MigrationPolicy
                : path.Equals("/display", StringComparison.OrdinalIgnoreCase) ? display : pages;
            // Only the Hermes embed of one customer's board may be framed, and only by the listed origins.
            if (HttpMethods.IsGet(ctx.Request.Method) && ctx.Request.Path == "/board" && HermesBoard.Context(ctx.Request.Query).HasValue)
            {
                ctx.Response.OnStarting(() =>
                {
                    if (ctx.Response.StatusCode == StatusCodes.Status200OK)
                    {
                        ctx.Response.Headers.Remove("X-Frame-Options");
                        ctx.Response.Headers.ContentSecurityPolicy = embedded;
                    }
                    return Task.CompletedTask;
                });
            }
            await next();
        });
    }
}
