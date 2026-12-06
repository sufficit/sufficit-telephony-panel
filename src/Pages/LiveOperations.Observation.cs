using Sufficit.Telephony.Panel.Operations;

namespace Sufficit.Telephony.Panel.Pages;

public partial class LiveOperations
{
    private string? ObservationError;
    private string? QueueError;
    private QueueBoardSample[] QueueSamples = [];
    private bool QueueLoading = true;
    private bool QueueCoverageIncomplete => QueueError is not null || ObservationError is not null
        || Error is not null || DemoQueueCoverageIncomplete;

    private async Task RefreshObservation(int version)
    {
        var context = Context;
        try
        {
            var connection = await Access.Connection(lifetime.Token);
            if (version != selectionVersion) return;
            Connection = connection;
            if (!connection.Connected) await connection.Connect(lifetime.Token);
            if (version != selectionVersion) return;
            await ReadRows();
            if (version == selectionVersion) ObservationError = null;
        }
        catch (Exception e) when (context.HasValue && e is not UnauthorizedAccessException && !lifetime.IsCancellationRequested)
        {
            if (version != selectionVersion) return;
            var permissions = await Access.Permissions(lifetime.Token);
            if (version != selectionVersion) return;
            if (!permissions.CanRead(context.Value)) throw new UnauthorizedAccessException();
            if (ObservationError is null) Diagnostics.Report(e, "live-observation");
            ObservationError = Text["Live status unavailable. Showing the customer's configured resources."];
            Permissions = permissions;
            Observation = AuthorizedObservation.ForCustomer(PortalCards, [], permissions, context.Value);
            Cards = Observation.Cards;
            Rows = Observation.Rows;
            QueueSamples = [];
            QueueError = null;
            InboundError = null;
            inventoryTiles = null;
            Pending = null;
            HangupPending = null;
            BoardAction = null;
        }
    }

    private async Task ReadRows()
    {
        var version = selectionVersion;
        var selectedContext = Context;
        var samples = await QueueAccess.Read(selectedContext, lifetime.Token);
        if (version != selectionVersion) return;
        QueueSamples = samples;
        QueueError = !QueueAccess.Configured ? Text["QUEUE monitoring is not configured on this panel."]
            : samples.Any(s => QueueSourceHealth.Problem(s, DateTimeOffset.UtcNow) is not null)
                ? Text["Some QUEUE sources are unavailable. Queue activity is shown only with current controller data."] : null;
        var permissions = await Access.Permissions(lifetime.Token);
        if (version != selectionVersion) return;
        var observation = await Access.Observation(selectedContext, PortalCards, lifetime.Token);
        if (version != selectionVersion) return;
        Permissions = permissions;
        Observation = observation;
        InboundError = Access.InboundUnavailable ? Text["Some call sources are unavailable. Call totals may be incomplete."] : null;
        Observation.AddQueue(QueueBoardProjection.Create(samples, Observation.Rows, selectedContext, DateTimeOffset.UtcNow));
        Cards = Observation.Cards;
        Rows = Observation.Rows;
        await RefreshInventory();
    }
}
