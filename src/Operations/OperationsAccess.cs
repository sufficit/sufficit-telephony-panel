using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Components.Authorization;
using Sufficit.Telephony.Panel;
using Sufficit.Telephony.Monitor;
using Sufficit.Telephony.Panel.Security;
using Sufficit.Identity.Authorization;

namespace Sufficit.Telephony.Panel.Operations;

/// <summary>All upstream access remains server-side and acts as the current user.</summary>
public sealed partial class OperationsAccess(AuthenticationStateProvider authentication, PanelSessions sessions,
    OperationsPool pool, OperationsApi api, SupervisionPrefixPolicy prefixes, ILogger<OperationsAccess> logger, IConfiguration? configuration = null)
{
    public async Task<Guid?> InitialContext(Guid? context, CancellationToken ct) =>
        await sessions.InitialContextAsync((await authentication.GetAuthenticationStateAsync()).User, context, ct);

    private readonly ConcurrentDictionary<Guid, (DateTimeOffset Expires, EventsPanelCardInfo[] Cards)> catalogues = new();
    private async Task<EventsPanelCardInfo[]> Catalogue(Guid context, CancellationToken ct)
    {
        if (catalogues.TryGetValue(context, out var entry) && entry.Expires > DateTimeOffset.UtcNow) return entry.Cards;
        var cards = await Cards(context, ct);
        catalogues[context] = (DateTimeOffset.UtcNow.AddSeconds(60), cards);
        return cards;
    }

    private async Task<string> Token(CancellationToken ct)
    {
        var principal = (await authentication.GetAuthenticationStateAsync()).User;
        var token = await sessions.GetAccessTokenAsync(principal, ct)
            ?? throw new UnauthorizedAccessException("Invalid session. Sign in to Sufficit Identity again.");
        return token;
    }
    public async Task<QueueResourceIdentity?> QueueIdentity(string extension, Guid? context, CancellationToken ct)
    {
        var permissions = await Permissions(ct);
        context = permissions.SelectContext(context);
        var result = await api.QueueIdentity(await Token(ct), extension, context, ct);
        permissions = await Permissions(ct);
        permissions.SelectContext(context);
        if (result is not null && !permissions.CanRead(result.ContextId)) throw new UnauthorizedAccessException();
        return result;
    }
    public async Task<AnnouncementPass[]> Announcements(Guid context,string node,string channel,DateTimeOffset entered,CancellationToken ct)
    {
        if (!(await Permissions(ct)).CanRead(context)) throw new UnauthorizedAccessException();
        var result = await api.Announcements(await Token(ct),context,node,channel,entered,ct);
        if (!(await Permissions(ct)).CanRead(context)) throw new UnauthorizedAccessException();
        return result;
    }

    public async Task<QueueAccounting> Accounting(Guid context,string node,string recordId,CancellationToken ct)
    {
        if(!(await Permissions(ct)).CanRead(context))throw new UnauthorizedAccessException();
        var result=await api.Accounting(await Token(ct),context,node,recordId,ct);
        if(!(await Permissions(ct)).CanRead(context))throw new UnauthorizedAccessException();
        return result;
    }
    public async Task<CurrentAuthorization> Permissions(CancellationToken ct) =>
        await sessions.AuthorizationAsync((await authentication.GetAuthenticationStateAsync()).User, ct);

    private readonly ConcurrentDictionary<Guid, (DateTimeOffset Until, EndpointRegistration[] Rows)> registrations = new();
    public async Task<EndpointContactSnapshot> Contacts(EndpointContactTarget target, CancellationToken ct)
    {
        if (!(await Permissions(ct)).CanRead(target.ContextId)) throw new UnauthorizedAccessException();
        var snapshot = await api.Contacts(await Token(ct), target, ct);
        if (!(await Permissions(ct)).CanRead(target.ContextId)) throw new UnauthorizedAccessException();
        return snapshot;
    }

    public async Task DiscardContacts(EndpointContactTarget target, string[] revisions, CancellationToken ct)
    {
        // Recheck access to this board. The extension API enforces the caller's dial plan entitlement.
        if (!(await Permissions(ct)).CanRead(target.ContextId)) throw new UnauthorizedAccessException();
        await api.DiscardContacts(await Token(ct), target, revisions, ct);
        registrations.TryRemove(target.ContextId, out _);
        registrations.TryRemove(Guid.Empty, out _);
    }

    private readonly ConcurrentDictionary<Guid, DateTimeOffset> registrationRetry = new();
    /// <summary>
    /// Registered devices. While the API fails, the last reading is used until each contact stops being current, the
    /// incomplete source is flagged and the API is not asked again at every tick. Refused access still raises.
    /// </summary>
    private async Task<EndpointRegistration[]> Registrations(Guid? context, CancellationToken ct)
    {
        var (rows, complete) = await ReadRegistrations(context, ct);
        if (!complete) RegistrationUnavailable = true;
        return rows;
    }
    private async Task<(EndpointRegistration[] Rows, bool Complete)> ReadRegistrations(Guid? context, CancellationToken ct)
    {
        var key = context ?? Guid.Empty;
        if (registrations.TryGetValue(key, out var cached) && cached.Until > DateTimeOffset.UtcNow)
            return (cached.Rows.Where(r => r.Current(DateTimeOffset.UtcNow)).ToArray(), true);
        var rows = cached.Rows ?? [];
        var complete = false;
        if (!registrationRetry.TryGetValue(key, out var retry) || retry <= DateTimeOffset.UtcNow)
            try
            {
                rows = await api.Registrations(await Token(ct), context, ct);
                registrations[key] = (DateTimeOffset.UtcNow.AddSeconds(10), rows);
                registrationRetry.TryRemove(key, out _);
                complete = true;
            }
            catch (Exception e) when (SourceUnavailable(e, ct))
            {
                registrationRetry[key] = DateTimeOffset.UtcNow.AddSeconds(10);
            }
        return (rows.Where(r => r.Current(DateTimeOffset.UtcNow)).ToArray(), complete);
    }
    public async Task<Dictionary<Guid, EventsPanelCardInfo[]>> PortfolioCatalogues(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        var permissions = await Permissions(ct);
        if (ids.Count is 0 or > 1000 || !ids.All(permissions.CanRead)) throw new UnauthorizedAccessException();
        foreach (var removed in catalogues.Keys.Except(ids).ToArray()) catalogues.TryRemove(removed, out _);
        var scoped = new Dictionary<Guid, EventsPanelCardInfo[]>();
        var total = 0;
        foreach (var batch in ids.Chunk(6))
        {
            var replies = await Task.WhenAll(batch.Select(async id => (id, cards: await Catalogue(id, ct))));
            foreach (var (id, cards) in replies)
            {
                total += cards.Length;
                if (total > 10000) throw new InvalidOperationException("More than 10,000 resources. Select a company.");
                scoped[id] = cards;
            }
        }
        if (!ids.All((await Permissions(ct)).CanRead)) throw new UnauthorizedAccessException();
        return scoped;
    }

    private static bool NeedsInbound(EventsPanelCardInfo[] cards) =>
        cards.Any(c => c.Kind == EventsPanelCardKind.PEER || InboundCatalogueEntry.State(c.Channels) is not null
            && c.Channels.Single().StartsWith("entry:did:", StringComparison.Ordinal));
    public bool InboundUnavailable { get; private set; }
    private async Task<ObservedResource[]> InboundRows(Guid context, EventsPanelCardInfo[] cards, ObservedResource[] rows, CancellationToken ct)
    {
        if (!NeedsInbound(cards)) return rows;
        var sources = await api.Inbound(await Token(ct), context, ct);
        if (!(await Permissions(ct)).CanRead(context)) throw new UnauthorizedAccessException();
        var now = DateTimeOffset.UtcNow;
        InboundUnavailable |= sources.Any(s => !s.Fresh(now));
        return InboundCallSnapshot.Merge(rows, sources.Where(s => s.Fresh(now)).SelectMany(s => s.Calls).Where(c => c.Fresh(now)))
            .Concat(InboundCallSnapshot.IdleEvidence(cards, sources, context, now)).ToArray();
    }
    public async Task<AuthorizedObservation> Observation(Guid? context, EventsPanelCardInfo[] cards, CancellationToken ct, RepresentativePortfolio? portfolio = null)
    {
        var permissions = await Permissions(ct);
        context = permissions.SelectContext(context);
        var connection = await Connection(ct);
        var rows = connection.Connected ? connection.Projection.Snapshot(DateTimeOffset.UtcNow) : [];
        if (portfolio is not null || context is null && !permissions.GlobalPanel)
        {
            portfolio?.Check(permissions);
            var ids = portfolio is null ? permissions.PanelContexts.ToArray() : portfolio.Companies.Keys.ToArray();
            var scoped = await PortfolioCatalogues(ids, ct);
            var token = await Token(ct);
            var presence = await PortfolioRegistrations(token, ids, permissions.Manager, ct);
            rows = await PortfolioCalls(token, scoped, rows, ct);
            permissions = await Permissions(ct);
            portfolio?.Check(permissions);
            if (!permissions.PanelAllowed || !ids.All(permissions.CanRead)) throw new UnauthorizedAccessException();
            var now = DateTimeOffset.UtcNow;
            var current = presence.Where(r => r.Current(now)).ToLookup(r => r.ContextId);
            foreach (var id in ids) scoped[id] = EndpointRegistration.Attach(scoped[id], current[id]);
            rows = EndpointRegistration.Merge(rows, current.SelectMany(g => g), now);
            var view = AuthorizedObservation.ForPortfolio(scoped, rows, permissions);
            await AddLegacySip(view, null, rows, ct);
            return view;
        }
        RegistrationUnavailable = false;
        // Registration is a separate read-only snapshot: idle realtime PJSIP contacts may emit no AMI events.
        // Never store it in the shared stream or infer an account from a channel display number.
        if (context.HasValue || permissions.Manager)
        {
            var presence = await Registrations(context, ct);
            permissions = await Permissions(ct);
            context = permissions.SelectContext(context);
            if (!context.HasValue && !permissions.Manager) throw new UnauthorizedAccessException();
            presence = presence.Where(r => permissions.CanRead(r.ContextId)).ToArray();
            rows = EndpointRegistration.Merge(rows, presence, DateTimeOffset.UtcNow);
            if (context.HasValue) cards = EndpointRegistration.Attach(cards, presence);
        }
        InboundUnavailable = false;
        if (context is { } inboundContext)
        {
            try { rows = await InboundRows(inboundContext, cards, rows, ct); }
            catch (Exception ex) when (SourceUnavailable(ex, ct)) { InboundUnavailable = true; }
            permissions = await Permissions(ct);
            permissions.SelectContext(inboundContext);
            var selected = permissions.Manager
                ? AuthorizedObservation.Create(cards, AuthorizedObservation.InheritCallAccounts(rows), inboundContext)
                : AuthorizedObservation.ForCustomer(cards, rows, permissions, inboundContext);
            await AddLegacySip(selected, inboundContext, rows, ct);
            return selected;
        }
        if (permissions.Manager) return AuthorizedObservation.ForManager(AuthorizedObservation.InheritCallAccounts(rows));
        return AuthorizedObservation.ForCustomer(cards, rows, permissions, context);
    }
    public async Task<OperationsConnection> Connection(CancellationToken ct) =>
        await pool.Get((await authentication.GetAuthenticationStateAsync()).User, ct);
    public async Task<EventsPanelCardInfo[]> Cards(Guid? context, CancellationToken ct)
    {
        var permissions = await Permissions(ct);
        context = permissions.SelectContext(context);
        if (context is null) return [];
        var cards = await api.Cards(await Token(ct), context, ct);
        if (!(await Permissions(ct)).CanRead(context.Value)) throw new UnauthorizedAccessException();
        return cards;
    }
    public async Task<(Guid Id, string Title)[]> Search(string text, CancellationToken ct)
    {
        var permissions = await Permissions(ct);
        if (!permissions.PanelAllowed) throw new UnauthorizedAccessException();
        if (!permissions.GlobalPanel) return permissions.PanelContexts
            .Where(id => id.ToString("D").Contains(text, StringComparison.OrdinalIgnoreCase)
                || id.ToString("N").Contains(text, StringComparison.OrdinalIgnoreCase))
            .Take(20).Select(id => (id, id.ToString("D"))).ToArray();
        var json = await api.Search(await Token(ct), text, ct);
        if (json.ValueKind != System.Text.Json.JsonValueKind.Array) return [];
        return json.EnumerateArray().Take(20).Where(x => x.TryGetProperty("id", out var id) && id.TryGetGuid(out _))
            .Select(x => (x.GetProperty("id").GetGuid(), x.TryGetProperty("title", out var title) ? title.GetString() ?? "Sem nome" : "Sem nome")).ToArray();
    }
    public async Task<(Guid Id, string Title)?> Supervisor(CancellationToken ct) => await api.Supervisor(await Token(ct), ct);
    /// <summary>Every device of the preferred extension (SIP phone, WebRTC, legacy login, other node), via the PBX supervisor context.</summary>
    public static string SupervisorChannel(Guid supervisor) => $"Local/{supervisor:N}@sufficit-app-monitor-supervisor";
    public Task MonitorPrefix(string ruleId, TelephonyMonitorActionMode mode, CancellationToken ct) =>
        MonitorPrefix(prefixes.Get(ruleId), mode, ct);

    public Task MonitorEndpointPrefix(EndpointSupervisionTarget target, TelephonyMonitorActionMode mode, CancellationToken ct)
    {
        // Candidate fields are not trusted: the shared path re-reads scoped API cards,
        // checks exact PEER identity and current observations before originating.
        if (target.ContextId == Guid.Empty || string.IsNullOrWhiteSpace(target.Node)
            || !SupervisionPrefixPolicy.SafePrefix(target.Prefix))
            throw new InvalidOperationException("Invalid supervision endpoint.");
        return MonitorPrefix(new SupervisionPrefixRule { Id = "endpoint", ContextId = target.ContextId,
            Node = target.Node, CardKey = target.PeerKey, Prefix = target.Prefix }, mode, ct, target);
    }

    private async Task MonitorPrefix(SupervisionPrefixRule rule, TelephonyMonitorActionMode mode, CancellationToken ct,
        EndpointSupervisionTarget? endpoint = null)
    {
        var permissions = await Permissions(ct);
        if (!permissions.CanRead(rule.ContextId) || !permissions.CanMonitor(rule.ContextId)) throw new UnauthorizedAccessException();
        RequireSupervisionMode(mode, "Invalid supervision mode.");
        await Supervise(SupervisionText, mode, ct, async (connection, token, now) =>
        {
            var cards = await api.Cards(token, rule.ContextId, ct);
            var rows = connection.Projection.Snapshot(DateTimeOffset.UtcNow);
            if (!(endpoint is null ? SupervisionPrefixPolicy.Authorized(rule, cards) : endpoint.Authorized(cards))
                || !(endpoint is null ? SupervisionPrefixPolicy.Observed(rule, rows, connection.Connected, DateTimeOffset.UtcNow)
                    : endpoint.Observed(rows, connection.Connected, DateTimeOffset.UtcNow)))
                throw new InvalidOperationException("The prefix has no fresh authorized observation or spans conflicting contexts.");
            return new(rule.ContextId, rule.Node, rule.Prefix, null);
        });
    }
    /// <summary>Managers: continuous supervision of a shared trunk prefix (see <see cref="SharedSupervisionPrefix"/>).</summary>
    public async Task MonitorSharedPrefix(string node, string prefix, TelephonyMonitorActionMode mode, CancellationToken ct)
    {
        var permissions = await Permissions(ct);
        if (!permissions.Manager) throw new UnauthorizedAccessException();
        RequireSupervisionMode(mode, "Invalid supervision mode.");
        if (string.IsNullOrWhiteSpace(node) || !SupervisionPrefixPolicy.SafePrefix(prefix) || prefix.StartsWith("Local/", StringComparison.Ordinal))
            throw new InvalidOperationException("Invalid supervision prefix.");
        await Supervise(SupervisionText, mode, ct, async (connection, token, now) =>
        {
            var supervisorContext = await api.SupervisorContext(token, ct) ?? throw new InvalidOperationException("Your preferred supervision extension has no company.");
            var rows = connection.Connected ? connection.Projection.Snapshot(now) : [];
            var companies = SharedSupervisionPrefix.Companies(rows, node, prefix);
            if (companies.Length == 0) throw new InvalidOperationException("The prefix has no current observed call on this server.");
            logger.LogWarning("Shared-prefix supervision by manager {Subject}: mode={Mode} node={Node} prefix={Prefix} companies={Companies}",
                (await authentication.GetAuthenticationStateAsync()).User.FindFirst("sub")?.Value ?? "unknown", mode, node, prefix, string.Join(",", companies));
            return new(supervisorContext, node, prefix, null);
        });
    }
    public async Task Hangup(ObservedResource expected, CancellationToken ct)
    {
        var permissions = await Permissions(ct);
        if (!permissions.Manager) throw new UnauthorizedAccessException();
        var connection = await Connection(ct);
        if (!await connection.ActionGate.WaitAsync(0, ct)) throw new InvalidOperationException(SupervisionText.Busy);
        try
        {
            var row = connection.Projection.Snapshot(DateTimeOffset.UtcNow).FirstOrDefault(r => r.Id == expected.Id && r.Node == expected.Node && r.Key == expected.Key);
            if (row is null || row.Node != expected.Node || row.Key != expected.Key
                || row.Details.GetValueOrDefault("uniqueid") != expected.Details.GetValueOrDefault("uniqueid")
                || ChannelHangupGuard.BlockReason(row, permissions.Manager, connection.Connected) is not null)
                throw new InvalidOperationException("The selected channel ended or changed. Refresh before trying again.");
            await api.Hangup(await Token(ct), row, ct);
        }
        finally { connection.ActionGate.Release(); }
    }
    public async Task Monitor(Guid context, string targetId, TelephonyMonitorActionMode mode, CancellationToken ct)
    {
        var permissions = await Permissions(ct);
        if (!permissions.CanRead(context) || !permissions.CanMonitor(context)) throw new UnauthorizedAccessException();
        RequireSupervisionMode(mode, "Invalid monitoring mode.");
        await Supervise(MonitoringText, mode, ct, async (connection, token, now) =>
        {
            // Re-query tenant authorization before every mutation; UI selection is not authority.
            var cards = await api.Cards(token, context, ct);
            // Same rows the board displayed: DID inbound sources and, for managers, inherited call accounts.
            var rows = connection.Connected ? connection.Projection.Snapshot(DateTimeOffset.UtcNow) : [];
            InboundCallSource[] sources;
            try { sources = await api.Inbound(token, context, ct); }
            catch (HttpRequestException) { sources = []; } // the AMI projection alone still decides
            rows = InboundCallSnapshot.Merge(rows, sources.Where(s => s.Fresh(DateTimeOffset.UtcNow)).SelectMany(s => s.Calls)
                .Where(c => c.Fresh(DateTimeOffset.UtcNow)));
            if (permissions.Manager) rows = AuthorizedObservation.InheritCallAccounts(rows);
            var blocked = MonitorTarget.BlockReason(rows, targetId, context, cards, connection.Connected, DateTimeOffset.UtcNow);
            if (blocked is not null)
            {
                logger.LogWarning("Channel supervision rejected: reason={Reason} manager={Manager}", blocked, permissions.Manager);
                throw new InvalidOperationException("The call lacks recent confirmation, does not belong to this customer or has ended. Wait for a new event.");
            }
            var row = rows.First(x => x.Id == targetId);
            return new(context, row.Node, row.Key[..row.Key.LastIndexOf('-')], row.Key);
        });
    }

    /// <summary>Refusal texts of one supervision entry point; the wording differs between the board and the channel list.</summary>
    private sealed record SupervisionWording(string Busy, string Cooldown, string NoExtension);
    private static readonly SupervisionWording SupervisionText = new("A request is already in progress.",
        "Wait 15 seconds before starting another supervision request.", "Set your preferred extension in the portal to enable supervision.");
    private static readonly SupervisionWording MonitoringText = new("A request is already in progress.",
        "Wait 15 seconds before starting another monitoring session.", "Set your preferred extension in the portal before monitoring.");

    /// <summary>What to supervise, already re-authorized against the current catalogue and observations.</summary>
    private sealed record SupervisionTarget(Guid ContextId, string Node, string PeerKey, string? ChannelKey);

    private static void RequireSupervisionMode(TelephonyMonitorActionMode mode, string message)
    {
        if (mode is not (TelephonyMonitorActionMode.Listen or TelephonyMonitorActionMode.Whisper)) throw new InvalidOperationException(message);
    }

    /// <summary>
    /// The single place that originates supervision: one request at a time per session, 15 seconds between requests,
    /// the supervisor's own preferred extension, and the cooldown only starts once <paramref name="resolve"/>
    /// confirmed the target. A refused request never consumes the cooldown.
    /// </summary>
    private async Task Supervise(SupervisionWording text, TelephonyMonitorActionMode mode, CancellationToken ct,
        Func<OperationsConnection, string, DateTimeOffset, Task<SupervisionTarget>> resolve)
    {
        var connection = await Connection(ct);
        if (!await connection.ActionGate.WaitAsync(0, ct)) throw new InvalidOperationException(text.Busy);
        try
        {
            var now = DateTimeOffset.UtcNow;
            if (now - connection.LastAction < TimeSpan.FromSeconds(15)) throw new InvalidOperationException(text.Cooldown);
            var token = await Token(ct);
            var supervisor = await api.Supervisor(token, ct) ?? throw new InvalidOperationException(text.NoExtension);
            var target = await resolve(connection, token, now);
            connection.LastAction = now;
            await api.Action(token, new TelephonyMonitorActionRequest
            {
                ContextId = target.ContextId, Mode = mode, SupervisorExtension = "wss-" + supervisor.Id.ToString("N"),
                SupervisorProtocol = "PJSIP", SupervisorChannel = SupervisorChannel(supervisor.Id),
                TargetPeerKey = target.PeerKey, TargetChannelKey = target.ChannelKey, Node = target.Node, Timeout = 30000,
                CallerId = "Sufficit Monitor"
            }, ct);
        }
        finally { connection.ActionGate.Release(); }
    }
}
