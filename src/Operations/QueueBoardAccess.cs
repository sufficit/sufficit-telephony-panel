using Sufficit.Telephony.Panel.Security;

namespace Sufficit.Telephony.Panel.Operations;

public sealed class QueueBoardAccess(PanelAccess access, QueueBoardReader reader, QueueDiagnosticsReader? diagnostics = null)
{
    public bool Configured => reader.Configured;
    public async Task<T> Diagnostic<T>(Guid context, Guid node, string endpoint, CancellationToken ct) where T : class
    {
        var permissions = await access.PermissionsAsync(ct);
        if (!permissions.CanRead(context)) throw new UnauthorizedAccessException("Context is not authorized.");
        if (diagnostics is null) throw new InvalidOperationException("Call diagnostics are not configured.");
        var result = await diagnostics.Read<T>(context, node, endpoint, ct);
        permissions = await access.PermissionsAsync(ct);
        if (!permissions.CanRead(context)) throw new UnauthorizedAccessException("Context access expired.");
        return result;
    }
    public async Task<QueueBoardSample[]> Read(Guid? context, CancellationToken ct, RepresentativePortfolio? portfolio = null)
    {
        var permissions = await access.PermissionsAsync(ct);
        if (portfolio is not null)
        {
            portfolio.Check(permissions);
            var scoped = await reader.ReadContexts(portfolio.Companies.Keys, ct);
            portfolio.Check(await access.PermissionsAsync(ct));
            return scoped.Where(s => portfolio.Companies.ContainsKey(s.ContextId)).ToArray();
        }
        context = permissions.SelectContext(context);
        var result = context is null && !permissions.GlobalPanel
            ? await reader.ReadContexts(permissions.PanelContexts, ct)
            : await reader.Read(context, ct);
        permissions = await access.PermissionsAsync(ct);
        permissions.SelectContext(context);
        return result.Where(s => permissions.CanRead(s.ContextId) || permissions.GlobalPanel && s.ContextId == Guid.Empty).ToArray();
    }

    /// <summary>
    /// The reading of every company leaves its extensions out. Adds those of <paramref name="company"/> to its samples;
    /// queue activity stays the one already read, so that all companies keep one coherent observation.
    /// </summary>
    public async Task<QueueBoardSample[]> WithAgents(QueueBoardSample[] samples, Guid? company, CancellationToken ct)
    {
        bool Missing(QueueBoardSample s) => s.ContextId == company && s.Snapshot is { Agents: null };
        if (company is null || !samples.Any(Missing)) return samples;
        var agents = (await Read(company, ct)).Where(s => s.ContextId == company && s.Snapshot?.Agents is not null)
            .ToDictionary(s => s.NodeId, s => s.Snapshot!.Agents);
        return samples.Select(s => Missing(s) && agents.TryGetValue(s.NodeId, out var known)
            ? s with { Snapshot = s.Snapshot! with { Agents = known } } : s).ToArray();
    }

    /// <summary>
    /// When the queues found an extension without a registered device, on every configured node. The controller keeps
    /// these changes as events of a visit with the endpoint's own id, for seven days.
    /// </summary>
    public async Task<QueueAbsenceHistory> Absences(Guid context, Guid endpoint, CancellationToken ct)
    {
        const int maxPages = 20;
        var periods = new List<QueueAbsencePeriod>(); var unavailable = new List<string>();
        foreach (var source in (await Read(context, ct)).Where(s => s.ContextId == context && s.NodeId != Guid.Empty).DistinctBy(s => s.NodeId))
        {
            var events = new List<QueueDiagnosticEvent>();
            long? after = 0;
            try
            {
                for (var page = 0; page < maxPages && after is { } cursor; page++)
                {
                    var result = await Diagnostic<QueueDiagnosticEvents>(context, source.NodeId, $"calls/{endpoint:N}/events?after={cursor}&limit=100", ct);
                    events.AddRange(result.Items);
                    if (!result.Health.StorageAvailable && !unavailable.Contains(source.Node)) unavailable.Add(source.Node);
                    after = result.NextCursor;
                }
                if (after is not null && !unavailable.Contains(source.Node)) unavailable.Add(source.Node);
            }
            // One node without an answer must not hide what the others know.
            catch (Exception e) when (!ct.IsCancellationRequested && (e is InvalidOperationException or HttpRequestException or IOException or System.Text.Json.JsonException or OperationCanceledException))
            { if (!unavailable.Contains(source.Node)) unavailable.Add(source.Node); }
            periods.AddRange(QueueAbsencePeriod.Build(source.Node, events));
        }
        ct.ThrowIfCancellationRequested();
        return new([.. periods.OrderByDescending(p => p.From)], [.. unavailable]);
    }
}
