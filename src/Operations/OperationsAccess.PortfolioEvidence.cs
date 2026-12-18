using System.Collections.Concurrent;
using System.Text.Json;

namespace Sufficit.Telephony.Panel.Operations;

public sealed partial class OperationsAccess
{
    private readonly ConcurrentDictionary<Guid, (DateTimeOffset At, InboundCallSource[]? Sources)> portfolioInbound = new();
    public bool RegistrationUnavailable { get; private set; }

    // A snapshot outage must not invalidate the catalogue or unrelated evidence.
    // Caller cancellation, loss of authorization and ownership errors still propagate.
    private static bool SourceUnavailable(Exception ex, CancellationToken caller) =>
        !caller.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException or JsonException;

    private async Task<EndpointRegistration[]> PortfolioRegistrations(
        string token, Guid[] ids, bool manager, CancellationToken ct)
    {
        var keys = manager ? new[] { Guid.Empty } : ids;
        var allowed = ids.ToHashSet();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(5));
        // Start with unqueried and oldest contexts. A slow PBX must not starve later companies.
        var now = DateTimeOffset.UtcNow;
        var due = keys.Where(id => !registrations.TryGetValue(id, out var entry) || entry.Until <= now)
            .OrderBy(id => registrations.GetValueOrDefault(id).Until).ToArray();
        foreach (var batch in due.Chunk(6))
        {
            if (budget.IsCancellationRequested) break;
            await Task.WhenAll(batch.Select(async id =>
            {
                try
                {
                    var contacts = await api.Registrations(token, manager ? null : id, budget.Token);
                    registrations[id] = (DateTimeOffset.UtcNow.AddSeconds(10), contacts);
                }
                catch (Exception e) when (SourceUnavailable(e, ct))
                {
                    // Keep the failure distinct from a successful, empty result.
                    registrations[id] = (DateTimeOffset.UtcNow, []);
                }
            }));
        }
        ct.ThrowIfCancellationRequested();
        now = DateTimeOffset.UtcNow;
        RegistrationUnavailable = keys.Any(id => !registrations.TryGetValue(id, out var entry) || entry.Until <= now);
        return keys.Where(registrations.ContainsKey).SelectMany(id => registrations.GetValueOrDefault(id).Rows ?? [])
            .Where(r => allowed.Contains(r.ContextId) && r.Current(now)).ToArray();
    }

    private async Task<ObservedResource[]> PortfolioCalls(string token, Dictionary<Guid, EventsPanelCardInfo[]> scoped,
        ObservedResource[] rows, CancellationToken ct)
    {
        foreach (var removed in portfolioInbound.Keys.Except(scoped.Keys)) portfolioInbound.TryRemove(removed, out _);
        var ids = scoped.Where(pair => NeedsInbound(pair.Value)).Select(pair => pair.Key).ToArray();
        var now = DateTimeOffset.UtcNow;
        // Refresh a bounded set per tick, prioritizing companies with an active call.
        // Asking every PBX about each idle company would outlive both freshness windows.
        var active = rows.Where(r => r.Kind == "call").Select(r => Guid.TryParse(r.Account, out var id) ? id : Guid.Empty).ToHashSet();
        var due = ids.Where(id => !portfolioInbound.TryGetValue(id, out var entry) || now - entry.At >= TimeSpan.FromSeconds(4))
            .OrderBy(id => portfolioInbound.GetValueOrDefault(id).At).ToArray();
        var selected = due.Where(active.Contains).Take(4).Concat(due).Distinct().Take(6);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(2));
        await Task.WhenAll(selected.Select(async id =>
        {
            try
            {
                var sources = await api.Inbound(token, id, budget.Token);
                portfolioInbound[id] = (DateTimeOffset.UtcNow, sources);
            }
            catch (Exception ex) when (SourceUnavailable(ex, ct))
            {
                portfolioInbound[id] = (DateTimeOffset.UtcNow, null);
            }
        }));
        ct.ThrowIfCancellationRequested();
        now = DateTimeOffset.UtcNow;
        var fresh = new Dictionary<Guid, InboundCallSource[]>();
        InboundUnavailable = false;
        foreach (var id in ids)
        {
            if (!portfolioInbound.TryGetValue(id, out var entry) || entry.Sources is null || now - entry.At > TimeSpan.FromSeconds(8))
            {
                InboundUnavailable = true;
                continue;
            }
            InboundUnavailable |= entry.Sources.Any(s => !s.Fresh(now));
            fresh[id] = entry.Sources;
        }
        return InboundCallSnapshot.Merge(rows, fresh.Values.SelectMany(s => s).Where(s => s.Fresh(now))
                .SelectMany(s => s.Calls).Where(c => c.Fresh(now)))
            .Concat(fresh.SelectMany(p => InboundCallSnapshot.IdleEvidence(scoped[p.Key], p.Value, p.Key, now))).ToArray();
    }
}
