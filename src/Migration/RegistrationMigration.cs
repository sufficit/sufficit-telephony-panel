using System.Text.Json;
using Sufficit.Telephony.Panel.Security;

namespace Sufficit.Telephony.Panel.Migration;

/// <summary>Only the local collector writes snapshots. The web process has no PBX or database credentials for this report.</summary>
public static class RegistrationMigration
{
    private static readonly string Page = ReadPage();

    private static string ReadPage()
    {
        using var stream = typeof(RegistrationMigration).Assembly
            .GetManifestResourceStream("Sufficit.Telephony.Panel.Migration.Index.html")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static void Map(WebApplication app)
    {
        var group = app.MapGroup("").RequireAuthorization("manager");
        group.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var sessions = http.RequestServices.GetRequiredService<PanelSessions>();
            if (!await AllowedAsync(http, sessions)) return Results.StatusCode(StatusCodes.Status403Forbidden);
            http.Response.Headers.CacheControl = "private, no-store";
            return await next(context);
        });
        group.MapGet("/migration", (HttpContext ctx) =>
        {
            var nonce = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(18));
            ctx.Response.Headers.ContentSecurityPolicy = $"default-src 'none'; connect-src 'self'; script-src 'nonce-{nonce}'; style-src 'nonce-{nonce}'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
            return Results.Content(Page.Replace("@@NONCE@@", nonce), "text/html; charset=utf-8");
        });
        group.MapGet("/api/migration", (IConfiguration config, TimeProvider clock, CancellationToken ct) =>
            SnapshotAsync(config["Panel:MigrationSnapshot"] ?? "/var/lib/sufficit-telephony-panel/migration/current.json", clock, ct));
    }

    public static async Task<bool> AllowedAsync(HttpContext http, PanelSessions sessions) =>
        http.User.Identity?.IsAuthenticated == true && http.User.IsInRole("manager")
        && !PanelImpersonation.IsImpersonating(http.User)
        && await sessions.IsManagerAsync(http.User, http.RequestAborted);

    public static async Task<IResult> SnapshotAsync(string path, TimeProvider clock, CancellationToken ct)
    {
        try
        {
            // Open once so an atomic replace cannot mix data from different readings.
            await using var stream = File.OpenRead(path);
            if (stream.Length is > 2000000 or 0) return Unavailable();
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var data = doc.RootElement;
            var age = clock.GetUtcNow().ToUnixTimeSeconds() - data.GetProperty("ts").GetInt64();
            var rows = data.GetProperty("rows");
            var count = data.GetProperty("base").GetInt32();
            if (age is < -60 or > 900 || count <= 0 || rows.GetArrayLength() < count
                || data.GetProperty("states").GetArrayLength() == 0) return Unavailable();
            return Results.Json(data.Clone());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
            or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return Unavailable();
        }

        static IResult Unavailable() => Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
}
