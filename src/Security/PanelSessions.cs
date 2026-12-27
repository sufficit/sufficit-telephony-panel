using Microsoft.Extensions.Logging;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Caching.Memory;
using Sufficit.Identity.Authorization;

namespace Sufficit.Telephony.Panel.Security;

/// <summary>Bounded server-only ticket/token cache; browser cookies contain only a random handle.</summary>
public sealed class PanelSessions(IHttpClientFactory clients, TimeProvider clock, SessionFileStore? files = null, ILogger<PanelSessions>? log = null, PanelOptions? options = null) : ITicketStore, IDisposable
{
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 200 });
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly CurrentAuthorizationClient authorization = new(clients, clock);
    private readonly PanelPortfolioClient portfolio = new(clients, clock, options);
    public async Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        var key = Guid.CreateVersion7().ToString("N");
        await RenewAsync(key, ticket);
        return key;
    }
    /// <remarks>
    /// The cookie handler calls this, not <see cref="StoreAsync"/>, when someone signs in over an open session
    /// (aspnetcore#22135): the new ticket must carry the handle too, or the session is unusable and sign-in loops.
    /// </remarks>
    public Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        var identity = (ClaimsIdentity)ticket.Principal.Identity!;
        foreach (var stale in identity.FindAll("panel_session").ToArray()) identity.RemoveClaim(stale);
        identity.AddClaim(new Claim("panel_session", key));
        Remember(key, ticket);
        files?.Save(key, ticket);
        return Task.CompletedTask;
    }
    private void Remember(string key, AuthenticationTicket ticket) =>
        cache.Set(key, new SessionEntry(ticket), new MemoryCacheEntryOptions
        { Size = 1, AbsoluteExpiration = ticket.Properties.ExpiresUtc ?? DateTimeOffset.UtcNow.AddHours(8) });
    public Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        var ticket = Entry(key)?.Ticket;
        if (ticket is null) log?.LogWarning("Panel session {Key} presented by a browser is unknown or expired", Short(key));
        return Task.FromResult(ticket);
    }
    public Task RemoveAsync(string key) { Forget(key); return Task.CompletedTask; }
    private void Forget(string key) { cache.Remove(key); files?.Remove(key); }
    // Memory first; after a restart the encrypted file restores the session once.
    private SessionEntry? Entry(string key)
    {
        if (cache.Get<SessionEntry>(key) is { } entry) return entry;
        if (files?.Load(key) is not { } ticket) return null;
        Remember(key, ticket);
        return cache.Get<SessionEntry>(key);
    }

    public async Task<string?> GetAccessTokenAsync(ClaimsPrincipal principal, CancellationToken ct)
    {
        if (!(await AuthorizationAsync(principal, ct)).PanelAllowed) return null;
        var key = principal.FindFirstValue("panel_session");
        return key is null ? null : Entry(key)?.Ticket.Properties.GetTokenValue("access_token");
    }

    /// <summary>Current panel permissions for a fresh sign-in, before any session handle exists.</summary>
    public async Task<CurrentAuthorization> PermissionsAsync(string subject, string accessToken, CancellationToken ct)
    {
        try { return await authorization.ReadAsync(subject, accessToken, ct); }
        catch (Exception error) when (error is HttpRequestException or JsonException or OperationCanceledException or InvalidOperationException or KeyNotFoundException or UnauthorizedAccessException)
        { return CurrentAuthorization.None; }
    }

    public async Task<Guid?> InitialContextAsync(ClaimsPrincipal principal, Guid? context, CancellationToken ct)
    {
        var expanded = await AuthorizationAsync(principal, ct);
        var token = Entry(principal.FindFirstValue("panel_session") ?? "")?.Ticket.Properties.GetTokenValue("access_token");
        if (token is null || expanded.GlobalPanel || expanded.PanelContexts.Count < 2) return context;
        var direct = await authorization.ReadAsync(principal.FindFirstValue("sub")!, token, ct);
        return context == direct.SingleContext ? null : context;
    }

    public async Task<bool> IsManagerAsync(ClaimsPrincipal principal, CancellationToken ct) =>
        (await AuthorizationAsync(principal, ct)).Manager;

    public async Task<CurrentAuthorization> AuthorizationAsync(ClaimsPrincipal principal, CancellationToken ct)
    {
        var key = principal.FindFirstValue("panel_session");
        if (principal.Identity?.IsAuthenticated != true || key is null)
        {
            if (principal.Identity?.IsAuthenticated == true)
                log?.LogWarning("Authenticated principal {Subject} has no panel session handle", principal.FindFirstValue("sub"));
            return CurrentAuthorization.None;
        }
        await gate.WaitAsync(ct);
        try
        {
            var entry = Entry(key);
            if (entry is null) { log?.LogWarning("Panel session {Key} not found for subject {Subject}", Short(key), principal.FindFirstValue("sub")); return CurrentAuthorization.None; }
            var token = entry.Ticket.Properties.GetTokenValue("access_token");
            if (string.IsNullOrEmpty(token) || !DateTimeOffset.TryParse(entry.Ticket.Properties.GetTokenValue("expires_at"), out var expires)
                || expires <= clock.GetUtcNow())
            {
                // display sessions hold a refresh token (system user enrollment); person sessions end with their access token.
                token = await RefreshAsync(key, entry.Ticket, ct);
                if (token is null)
                {
                    log?.LogWarning("Panel session {Key} of {Subject} ended: access token expired at {ExpiresAt} and no renewal", Short(key),
                        principal.FindFirstValue("sub"), entry.Ticket.Properties.GetTokenValue("expires_at"));
                    Forget(key); return CurrentAuthorization.None;
                }
            }
            try
            {
                var permissions = await authorization.ReadAsync(principal.FindFirstValue("sub")!, token, ct);
                if (!permissions.PanelAllowed)
                {
                    log?.LogWarning("Panel session {Key} of {Subject} ended: Identity reports no panel access", Short(key), principal.FindFirstValue("sub"));
                    Forget(key);
                }
                permissions = await portfolio.Expand(permissions, token, ct);
                // "Entrar como": the person's view, never listen/whisper in their name.
                return PanelImpersonation.IsImpersonating(principal) ? permissions with { Manager = false, MonitorContexts = [] } : permissions;
            }
            catch (Exception error) when (error is HttpRequestException or JsonException or OperationCanceledException or InvalidOperationException or KeyNotFoundException or UnauthorizedAccessException)
            {
                log?.LogWarning("Panel session {Key} of {Subject}: permission read failed ({ErrorType}: {Message})", Short(key),
                    principal.FindFirstValue("sub"), error.GetType().Name, error.Message);
                return CurrentAuthorization.None;
            }
        }
        finally { gate.Release(); }
    }
    /// <summary>Set at startup by the display pairing service; renews the access token of a session that has a refresh token.</summary>
    public Func<string, CancellationToken, Task<(string Access, string Refresh, DateTimeOffset ExpiresAt)?>>? Refresher { get; set; }

    private async Task<string?> RefreshAsync(string key, AuthenticationTicket ticket, CancellationToken ct)
    {
        var refresh = ticket.Properties.GetTokenValue("refresh_token");
        if (Refresher is null || string.IsNullOrEmpty(refresh)) return null;
        if (await Refresher(refresh, ct) is not { } renewed) return null;
        ticket.Properties.UpdateTokenValue("access_token", renewed.Access);
        ticket.Properties.UpdateTokenValue("refresh_token", renewed.Refresh);
        ticket.Properties.UpdateTokenValue("expires_at", renewed.ExpiresAt.ToString("o", System.Globalization.CultureInfo.InvariantCulture));
        await RenewAsync(key, ticket);
        return renewed.Access;
    }

    private static string Short(string key) => key.Length > 8 ? key[..8] : key;

    public void Dispose() { authorization.Dispose(); portfolio.Dispose(); cache.Dispose(); gate.Dispose(); }
}
