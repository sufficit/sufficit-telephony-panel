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
            if (!connection.Connected)
            {
                try { await connection.Connect(lifetime.Token); }
                catch (Exception e) when ((RepresentativeId.HasValue || context.HasValue) && !lifetime.IsCancellationRequested
                    && e is HttpRequestException or OperationCanceledException or InvalidOperationException)
                {
                    // Registrations and queues have their own authenticated sources.
                    if (ObservationError is null) Diagnostics.Report(e, "live-stream-connect");
                }
            }
            if (version != selectionVersion) return;
            await ReadRows();
            if (version == selectionVersion) ObservationError = null;
        }
        catch (Exception e) when ((context.HasValue || Portfolio is not null) && e is not UnauthorizedAccessException && !lifetime.IsCancellationRequested)
        {
            if (version != selectionVersion) return;
            var permissions = await Access.Permissions(lifetime.Token);
            if (version != selectionVersion) return;
            if (RepresentativeId is { } id)
            {
                // Resolve authorization again before keeping even idle catalogue data.
                var portfolio = await Access.Portfolio(id, Portfolio, lifetime.Token);
                if (version != selectionVersion) return;
                var catalogues = await Access.PortfolioCatalogues(portfolio.Companies.Keys, lifetime.Token);
                if (version != selectionVersion) return;
                portfolio.Check(permissions);
                Portfolio = portfolio;
                Observation = AuthorizedObservation.ForPortfolio(catalogues, [], permissions);
                CloseTile();
            }
            else
            {
                if (context is not { } company || !permissions.CanRead(company)) throw new UnauthorizedAccessException();
                Observation = AuthorizedObservation.ForCustomer(PortalCards, [], permissions, company);
            }
            if (ObservationError is null) Diagnostics.Report(e, "live-observation");
            ObservationError = Text["Live status unavailable. Showing the customer's configured resources."];
            Permissions = permissions;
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
        var portfolio = RepresentativeId is { } id ? await Access.Portfolio(id, Portfolio, lifetime.Token) : null;
        if (version != selectionVersion) return;
        var observation = await Access.Observation(selectedContext, PortalCards, lifetime.Token, portfolio);
        if (version != selectionVersion) return;
        if (portfolio is not null && QueueLoading)
        {
            // Paint phone evidence as soon as it is authorized, independently of slow queue nodes.
            Portfolio = portfolio;
            Observation = observation;
            Cards = observation.Cards;
            Rows = observation.Rows;
            StateHasChanged();
        }
        var samples = await QueueAccess.Read(selectedContext, lifetime.Token, portfolio);
        if (version != selectionVersion) return;
        var permissions = await Access.Permissions(lifetime.Token);
        if (version != selectionVersion) return;
        portfolio?.Check(permissions);
        if (portfolio is not null && Portfolio is { } prior && !prior.Companies.Keys.ToHashSet().SetEquals(portfolio.Companies.Keys))
        {
            CloseTile(); Pending = null; HangupPending = null; BoardAction = null;
        }
        Portfolio = portfolio;
        QueueSamples = samples;
        QueueError = !QueueAccess.Configured ? Text["QUEUE monitoring is not configured on this panel."]
            : samples.Any(s => QueueSourceHealth.Problem(s, DateTimeOffset.UtcNow) is not null)
                ? Text["Some QUEUE sources are unavailable. Queue activity is shown only with current controller data."] : null;
        Permissions = permissions;
        Observation = observation;
        InboundError = Access.RegistrationUnavailable ? Text["Some registration sources are unavailable. Extension totals may be incomplete."]
            : Access.InboundUnavailable ? Text["Some call sources are unavailable. Call totals may be incomplete."] : null;
        Observation.AddQueue(QueueBoardProjection.Create(samples, Observation.Rows, selectedContext, DateTimeOffset.UtcNow));
        Cards = Observation.Cards;
        Rows = Observation.Rows;
        await RefreshInventory();
    }
}
