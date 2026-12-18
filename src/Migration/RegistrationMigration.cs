using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Sufficit.Telephony.Panel.Security;

namespace Sufficit.Telephony.Panel.Migration;

/// <summary>Only the local collector writes snapshots. The web process has no PBX or database credentials for this report.</summary>
public static class RegistrationMigration
{
    public const string Policy = "registration-migration";

    public static void AddPolicy(AuthorizationOptions options) => options.AddPolicy(Policy, policy => policy
        .AddAuthenticationSchemes("panel").RequireAuthenticatedUser().RequireRole("manager")
        .RequireAssertion(async context => context.Resource is HttpContext http && await AllowedAsync(http,
            http.RequestServices.GetRequiredService<PanelSessions>())));

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/migration", (IConfiguration config, TimeProvider clock, CancellationToken ct) =>
            SnapshotAsync(SnapshotPath(config), clock, ct)).RequireAuthorization(Policy);
    }

    public static string SnapshotPath(IConfiguration config) => config["Panel:MigrationSnapshot"]
        ?? "/var/lib/sufficit-telephony-panel/migration/current.json";

    public static Task<bool> AllowedAsync(HttpContext http, PanelSessions sessions) =>
        AllowedAsync(http.User, sessions, http.RequestAborted);

    public static async Task<bool> AllowedAsync(ClaimsPrincipal user, PanelSessions sessions, CancellationToken ct) =>
        user.Identity?.IsAuthenticated == true && user.IsInRole("manager")
        && !PanelImpersonation.IsImpersonating(user) && await sessions.IsManagerAsync(user, ct);

    public static async Task<IResult> SnapshotAsync(string path, TimeProvider clock, CancellationToken ct) =>
        await ReadSnapshotAsync(path, clock, ct) is { } data
            ? Results.Json(data) : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

    public static async Task<JsonElement?> ReadSnapshotAsync(string path, TimeProvider clock, CancellationToken ct)
    {
        try
        {
            // Open once so an atomic replace cannot mix data from different readings.
            await using var stream = File.OpenRead(path);
            if (stream.Length is > 2000000 or 0) return null;
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var data = doc.RootElement;
            var age = clock.GetUtcNow().ToUnixTimeSeconds() - data.GetProperty("ts").GetInt64();
            var rows = data.GetProperty("rows");
            var count = data.GetProperty("base").GetInt32();
            if (age is < -60 or > 900 || count <= 0 || rows.GetArrayLength() < count
                || data.GetProperty("states").GetArrayLength() == 0) return null;
            return data.Clone();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
            or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return null;
        }
    }
}
