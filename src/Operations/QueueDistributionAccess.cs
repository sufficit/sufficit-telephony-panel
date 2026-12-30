using Sufficit.Telephony.Panel.Security;
using Sufficit.Telephony.Streaming;

namespace Sufficit.Telephony.Panel.Operations;

/// <summary>
/// Tenant-scoped reads of queue distribution from two sources: the collector (native app_queue queues) and
/// the Queue controller diagnostics (new queues). The company filter is built here from the current
/// permissions; an empty filter (every company) is reserved for managers.
/// </summary>
public sealed class QueueDistributionAccess(PanelAccess access, SharedTelemetry telemetry,
    QueueBoardAccess? queueBoard = null, ControllerQueueDistribution? controller = null) : IQueueDistributionSource
{
    public bool Enabled => telemetry.Enabled || (queueBoard?.Configured == true && controller is not null);

    public async Task<DistributionReply> Read(Guid? context, string node, string queue, bool summary, CancellationToken ct, string search = "")
    {
        var permissions = await access.PermissionsAsync(ct);
        context = permissions.SelectContext(context);
        var request = new DistributionRequest { Node = node, Queue = queue, Summary = summary, Search = search.Length > 128 ? search[..128] : search };
        if (context is { } selected) request.Accounts.Add(selected.ToString("N"));
        else if (!permissions.Manager && !permissions.GlobalPanel)
        {
            // A customer without a selected context sees only its own companies, never unattributed queues.
            if (permissions.PanelContexts.Count == 0) throw new UnauthorizedAccessException("No authorized context.");
            foreach (var id in permissions.PanelContexts.Take(1000)) request.Accounts.Add(id.ToString("N"));
        }
        DistributionReply reply;
        InvalidOperationException? collectorError = null;
        if (telemetry.Enabled)
            try { reply = await telemetry.Distribution(request, ct); }
            catch (InvalidOperationException e) { collectorError = e; reply = new DistributionReply(); }
        else reply = new DistributionReply();
        var controllerQueues = await ControllerQueues(context, node, queue, summary, search, ct);
        if (controllerQueues is not null) QueueDistributionView.Merge(reply, controllerQueues);
        else if (collectorError is not null) throw collectorError;
        permissions = await access.PermissionsAsync(ct);
        if (context is { } still && !permissions.CanRead(still)) throw new UnauthorizedAccessException("Context access expired.");
        // Defence in depth: drop anything the current permissions cannot read, even if the collector returned it.
        if (!permissions.Manager || context.HasValue)
        {
            bool Allowed(string account) => Guid.TryParse(account, out var id) && permissions.CanRead(id) && (!context.HasValue || id == context);
            var filtered = new DistributionReply { StartedAtMs = reply.StartedAtMs, NowMs = reply.NowMs };
            filtered.Queues.AddRange(reply.Queues.Where(q => Allowed(q.Account)));
            filtered.Members.AddRange(reply.Members.Where(m => Allowed(m.Account)));
            filtered.Calls.AddRange(reply.Calls.Where(c => Allowed(c.Account)));
            return filtered;
        }
        return reply;
    }

    /// <summary>New (Queue controller) queues the user can read: sources come from the permission-filtered queue board.</summary>
    private async Task<DistributionReply?> ControllerQueues(Guid? context, string node, string queue, bool summary, string search, CancellationToken ct)
    {
        if (queueBoard is null || controller is null || !queueBoard.Configured) return null;
        try
        {
            var samples = await queueBoard.Read(context, ct);
            var result = new DistributionReply();
            // Native queues are named by number and never belong to the controller.
            if (queue.Length > 0 && !Guid.TryParseExact(queue, "N", out _)) return result;
            // The search also matches extensions, known only from the members.
            var replies = await controller.Read(samples.Where(s => node.Length == 0 || s.MatchesNode(node)), queue, !summary || search.Trim().Length > 0, ct);
            foreach (var data in replies) QueueDistributionView.Merge(result, QueueDistributionView.Filter(data, "", search.Trim(), queue));
            return result;
        }
        catch (Exception e) when (!ct.IsCancellationRequested && (e is InvalidOperationException or HttpRequestException or InvalidDataException or IOException or System.Text.Json.JsonException or OperationCanceledException)) { return null; }
    }

    /// <summary>Strategy and member penalties of a Queue controller queue (read-only monitoring route); null when unavailable.</summary>
    public async Task<QueueConfigurationItem?> Configuration(Guid context, string node, string queueId, CancellationToken ct)
    {
        if (queueBoard is null || !Guid.TryParseExact(queueId, "N", out _)) return null;
        try
        {
            var source = (await queueBoard.Read(context, ct)).FirstOrDefault(s => s.Node == node && s.NodeId != Guid.Empty);
            if (source is null) return null;
            var set = await queueBoard.Diagnostic<QueueConfigurationSet>(context, source.NodeId, "configuration", ct);
            return set.Items.FirstOrDefault(i => i.QueueId == queueId);
        }
        // Older controllers (before 0.20.9) refuse the route: the panel simply shows no configuration.
        catch (Exception e) when (e is InvalidOperationException or HttpRequestException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException) { return null; }
    }

    /// <summary>Per-shift metrics of a Queue controller queue (sufficit-ari /report/shift, last seven days); empty when unavailable.</summary>
    public async Task<QueueShiftView[]> Shifts(Guid context, string node, string queueId, IReadOnlyList<QueueConfigShift> shifts, CancellationToken ct)
    {
        if (queueBoard is null || shifts.Count == 0 || !Guid.TryParseExact(queueId, "N", out var queue)) return [];
        var now = DateTimeOffset.UtcNow;
        try
        {
            var source = (await queueBoard.Read(context, ct)).FirstOrDefault(s => s.Node == node && s.NodeId != Guid.Empty);
            if (source is null) return [];
            var views = new List<QueueShiftView>(shifts.Count);
            foreach (var shift in shifts.Take(12))
            {
                QueueShiftReport? report = null;
                // Before sufficit-ari 0.20.14 the route is refused: the shift still shows, without numbers.
                try { report = await queueBoard.Diagnostic<QueueShiftReport>(context, source.NodeId, shift.ReportQuery(), ct); }
                catch (Exception e) when (e is InvalidOperationException or HttpRequestException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException) { }
                views.Add(QueueShiftView.Build(shift, report, queue, now));
            }
            return [.. views];
        }
        catch (Exception e) when (e is InvalidOperationException or HttpRequestException or UnauthorizedAccessException) { return []; }
    }
}
