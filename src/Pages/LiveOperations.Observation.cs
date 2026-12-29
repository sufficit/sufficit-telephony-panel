using Sufficit.Identity.Authorization;
using Sufficit.Telephony.Panel.Operations;

namespace Sufficit.Telephony.Panel.Pages;

// The page's side of LiveObservationSession: what the markup reads from it and what it does at each point of a load.
public partial class LiveOperations : ILiveObservationView
{
    private LiveObservationSession Session = null!;
    private ChannelActions Actions = null!;

    // Read-only names for the markup and filters. Only the session, and the Development preview through it, write them.
    private Guid? Context => Session.Context;
    private string ClientName => Session.ClientName;
    private Guid? RepresentativeId => Session.RepresentativeId;
    private Guid? OwnRepresentative => Session.OwnRepresentative;
    private RepresentativePortfolio? Portfolio => Session.Portfolio;
    private CurrentAuthorization Permissions => Session.Permissions;
    private Guid? DeniedContext => Session.DeniedContext;
    private CurrentAuthorization DeniedGrants => Session.DeniedGrants;
    private (Guid Id, string Title)? Supervisor => Session.Supervisor;
    private PanelDiagnostic? SupervisorFailure => Session.SupervisorFailure;
    private bool Busy => Session.Busy;
    private bool QueueLoading => Session.QueueLoading;
    private OperationsConnection? Connection => Session.Connection;
    private AuthorizedObservation Observation => Session.Observation;
    private EventsPanelCardInfo[] Cards => Session.Cards;
    private ObservedResource[] Rows => Session.Rows;
    private ObservedCallGroup[] CallGroups => Session.CallGroups;
    private QueueBoardSample[] QueueSamples => Session.QueueSamples;
    private string? Error => Session.Error;
    private PanelDiagnostic? Failure => Session.Failure;
    private string? ObservationError => Session.ObservationError;
    private string? QueueError => Session.QueueError;
    private string? InboundError => Session.InboundError;
    private bool QueueCoverageIncomplete => QueueError is not null || ObservationError is not null
        || Error is not null || DemoQueueCoverageIncomplete;

    void ILiveObservationView.Changed() => StateHasChanged();
    void ILiveObservationView.AccessResolved() => AccessResolved();
    void ILiveObservationView.PortfolioChanged() { CloseTile(); Actions.CancelAll(); }
    void ILiveObservationView.EvidenceLost() { inventoryTiles = null; Actions.CancelAll(); }
    void ILiveObservationView.Cleared()
    {
        inventoryTiles = null; demoTiles = []; SelectedTileId = null; ContactTile = null; RepresentativeResults = [];
        Actions.CancelAll();
        BoardConfiguration = new(); SettingsOpened = false;
    }
    Task ILiveObservationView.Observed() => RefreshInventory();

    private void AccessResolved()
    {
        if (Permissions.SingleContext.HasValue) WriteUrl();
        if (!Permissions.Manager && Tab == "settings") Tab = "board";
    }
}
