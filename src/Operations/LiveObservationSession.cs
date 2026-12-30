using Sufficit.Identity.Authorization;
using Sufficit.Telephony.Panel.Localization;

namespace Sufficit.Telephony.Panel.Operations;

/// <summary>
/// The selected company or portfolio of one page and everything read for it: permissions, catalogue, observation, queues
/// and their errors. Selecting starts a new version; whatever an older version still brings is discarded. Runs on the
/// page's synchronization context, so it needs no locks. The Development preview fills the same state itself.
/// </summary>
public sealed class LiveObservationSession(ILiveObservationSource source, ILiveObservationView view, PanelDiagnostics diagnostics,
    PanelText text, TimeProvider clock, CancellationToken ct)
{
    /// <summary>The catalogue is read again, and with it the permission for the company, once it is older than this.</summary>
    public static readonly TimeSpan CatalogueLifetime = TimeSpan.FromSeconds(60);
    /// <summary>Pause before a selection that failed for a passing reason is tried again by itself.</summary>
    public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(15);
    private DateTimeOffset? retryAt;
    private DateTimeOffset catalogueRead;
    private EventsPanelCardInfo[] portalCards = [];
    private ObservedResource[] rows = [];

    /// <summary>Changes with every selection; compare it after an await to know whether the answer still matters.</summary>
    public int Version { get; private set; }
    public Guid? Context { get; internal set; }
    public string ClientName { get; internal set; } = "";
    public Guid? RepresentativeId { get; private set; }
    public Guid? OwnRepresentative { get; internal set; }
    public RepresentativePortfolio? Portfolio { get; internal set; }
    public CurrentAuthorization Permissions { get; internal set; } = CurrentAuthorization.None;
    /// <summary>Context requested in the URL that the current permissions do not cover (shown instead of an empty board).</summary>
    public Guid? DeniedContext { get; private set; }
    public CurrentAuthorization DeniedGrants { get; private set; } = CurrentAuthorization.None;
    public (Guid Id, string Title)? Supervisor { get; internal set; }
    public PanelDiagnostic? SupervisorFailure { get; private set; }

    /// <summary>A selection or a search is running; polling waits for it.</summary>
    public bool Busy { get; internal set; }
    /// <summary>The queues of this selection were not read yet.</summary>
    public bool QueueLoading { get; private set; } = true;
    public OperationsConnection? Connection { get; private set; }
    public AuthorizedObservation Observation { get; internal set; } = new();
    public EventsPanelCardInfo[] Cards { get; internal set; } = [];
    public ObservedResource[] Rows
    {
        get => rows;
        internal set { rows = value; CallGroups = ObservedCallGroup.Create(value); }
    }
    public ObservedCallGroup[] CallGroups { get; private set; } = [];
    public QueueBoardSample[] QueueSamples { get; internal set; } = [];

    /// <summary>The selection failed and nothing is shown; polling stops until the next selection, which a passing failure repeats by itself.</summary>
    public string? Error { get; internal set; }
    public PanelDiagnostic? Failure { get; internal set; }
    /// <summary>Live evidence is missing; the configured resources stay on screen.</summary>
    public string? ObservationError { get; private set; }
    public string? QueueError { get; internal set; }
    public string? InboundError { get; private set; }

    /// <param name="initialLoad">First load of the page: without a requested company, a representative starts on its own portfolio.</param>
    /// <param name="preview">Development preview: fills the state instead of reading it; its failures are handled the same way.</param>
    public async Task Select(Guid? id, string title, Guid? representative, bool initialLoad, Action? preview)
    {
        var version = ++Version;
        DeniedContext = null;
        RepresentativeId = representative; Portfolio = null; OwnRepresentative = null;
        QueueLoading = true; Busy = true; retryAt = null;
        Error = null; Failure = null; SupervisorFailure = null; QueueError = null; InboundError = null; ObservationError = null;
        QueueSamples = []; Rows = []; Cards = []; portalCards = []; Supervisor = null;
        Context = id; ClientName = title;
        Observation = new(); Connection = null;
        view.Changed();
        try
        {
            if (preview is not null) { preview(); return; }
            var permissions = await source.Permissions(ct);
            if (version != Version) return;
            var own = await source.OwnRepresentative(permissions, ct);
            if (version != Version) return;
            Permissions = permissions;
            OwnRepresentative = own;
            if (initialLoad && !id.HasValue) RepresentativeId ??= own;
            if (RepresentativeId is { } selectedRepresentative)
            {
                var portfolio = await source.Portfolio(selectedRepresentative, null, ct);
                if (version != Version) return;
                Portfolio = portfolio;
                view.Changed();
                var catalogues = await source.PortfolioCatalogues(portfolio.Companies.Keys, ct);
                if (version != Version) return;
                Observation = AuthorizedObservation.ForPortfolio(catalogues, [], permissions);
                Cards = Observation.Cards;
                view.Changed();
            }
            else id = Permissions.SelectContext(id);
            Context = id;
            if (Permissions.SingleContext.HasValue) ClientName = id!.Value.ToString("D");
            view.AccessResolved();
            var cards = id.HasValue ? await source.Cards(id, ct) : [];
            if (version != Version) return;
            portalCards = cards;
            if (!RepresentativeId.HasValue) Cards = cards;
            catalogueRead = clock.GetUtcNow();
            if (id is { } selected)
            {
                Observation = AuthorizedObservation.ForCustomer(cards, [], Permissions, selected);
                view.Changed();
            }
            try
            {
                var supervisor = Permissions.Manager || Permissions.MonitorContexts.Count > 0 ? await source.Supervisor(ct) : null;
                if (version != Version) return;
                Supervisor = supervisor;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            { SupervisorFailure = diagnostics.Report(e, "supervisor-extension-read"); }
            if (version == Version) await Refresh(version);
        }
        // The page was closed while reading: nobody is left to see a failure.
        catch (Exception) when (ct.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (version == Version)
            {
                // Read the permissions before they are cleared: a valid session asking for a foreign company.
                var granted = Permissions;
                Fail(e);
                if (e is UnauthorizedAccessException && id is { } requested && requested != Guid.Empty && granted.PanelAllowed && !granted.CanRead(requested))
                { DeniedContext = requested; DeniedGrants = granted; }
            }
        }
        finally { if (version == Version) Busy = QueueLoading = false; }
    }

    /// <summary>One polling step. False when there was nothing to poll or another selection took over: the page has nothing to repaint.</summary>
    /// <param name="settings">Read after the observation, under the same failure handling.</param>
    public async Task<bool> Poll(Func<Task> settings)
    {
        if (Busy) return false;
        var version = Version;
        try
        {
            if (Error is not null)
            {
                if (retryAt is not { } at || clock.GetUtcNow() < at) return false;
                await Select(Context, ClientName, RepresentativeId, false, null);
                version = Version;
                if (Error is null) await settings();
                return true;
            }
            var context = Context;
            if (context.HasValue && clock.GetUtcNow() - catalogueRead > CatalogueLifetime)
            {
                var cards = await source.Cards(context, ct);
                if (version != Version) return false;
                portalCards = cards; Cards = cards;
                catalogueRead = clock.GetUtcNow();
            }
            await Refresh(version);
            await settings();
        }
        catch (Exception) when (ct.IsCancellationRequested) { return false; }
        catch (Exception e) { if (version == Version) Fail(e); }
        return true;
    }

    /// <summary>Drops everything that depended on the authorization. The selection itself stays, so reloading asks for it again.</summary>
    public void Clear()
    {
        Rows = []; Cards = []; portalCards = []; Observation = new(); QueueSamples = []; InboundError = null; ObservationError = null;
        Connection = null; Supervisor = null; Portfolio = null; OwnRepresentative = null;
        Permissions = CurrentAuthorization.None;
        view.Cleared();
    }

    private void Fail(Exception e)
    {
        Clear();
        Failure = diagnostics.Report(e, "live-observation");
        Error = text[PanelDiagnostics.UserMessage(e)];
        // A refused access or an invalid configuration needs a person; an unavailable service does not.
        retryAt = e is HttpRequestException or OperationCanceledException or TimeoutException or IOException or System.Text.Json.JsonException ? clock.GetUtcNow() + RetryInterval : null;
    }

    private async Task Refresh(int version)
    {
        var context = Context;
        try
        {
            var connection = await source.Connection(ct);
            if (version != Version) return;
            Connection = connection;
            if (!connection.Connected)
            {
                try { await connection.Connect(ct); }
                catch (Exception e) when ((RepresentativeId.HasValue || context.HasValue) && !ct.IsCancellationRequested
                    && e is HttpRequestException or OperationCanceledException or InvalidOperationException or TimeoutException)
                {
                    // Registrations and queues have their own authenticated sources.
                    if (ObservationError is null) diagnostics.Report(e, "live-stream-connect");
                }
            }
            if (version != Version) return;
            await Read();
            if (version == Version) ObservationError = null;
        }
        catch (Exception e) when ((context.HasValue || Portfolio is not null) && e is not UnauthorizedAccessException && !ct.IsCancellationRequested)
        {
            if (version != Version) return;
            var permissions = await source.Permissions(ct);
            if (version != Version) return;
            if (RepresentativeId is { } id)
            {
                // Resolve authorization again before keeping even idle catalogue data.
                var portfolio = await source.Portfolio(id, Portfolio, ct);
                if (version != Version) return;
                var catalogues = await source.PortfolioCatalogues(portfolio.Companies.Keys, ct);
                if (version != Version) return;
                portfolio.Check(permissions);
                Portfolio = portfolio;
                Observation = AuthorizedObservation.ForPortfolio(catalogues, [], permissions);
                view.PortfolioChanged();
            }
            else
            {
                if (context is not { } company || !permissions.CanRead(company)) throw new UnauthorizedAccessException();
                Observation = AuthorizedObservation.ForCustomer(portalCards, [], permissions, company);
            }
            if (ObservationError is null) diagnostics.Report(e, "live-observation");
            ObservationError = text["Live status unavailable. Showing the customer's configured resources."];
            Permissions = permissions;
            Cards = Observation.Cards;
            Rows = Observation.Rows;
            QueueSamples = [];
            QueueError = null;
            InboundError = null;
            view.EvidenceLost();
        }
    }

    private async Task Read()
    {
        var version = Version;
        var context = Context;
        var portfolio = RepresentativeId is { } id ? await source.Portfolio(id, Portfolio, ct) : null;
        if (version != Version) return;
        var observation = await source.Observation(context, portalCards, ct, portfolio);
        if (version != Version) return;
        if (portfolio is not null && QueueLoading)
        {
            // Paint phone evidence as soon as it is authorized, independently of slow queue nodes.
            Portfolio = portfolio;
            Observation = observation;
            Cards = observation.Cards;
            Rows = observation.Rows;
            view.Changed();
        }
        var samples = await source.Queues(context, ct, portfolio);
        if (version != Version) return;
        var permissions = await source.Permissions(ct);
        if (version != Version) return;
        portfolio?.Check(permissions);
        if (portfolio is not null && Portfolio is { } prior && !prior.Companies.Keys.ToHashSet().SetEquals(portfolio.Companies.Keys))
            view.PortfolioChanged();
        Portfolio = portfolio;
        QueueSamples = samples;
        QueueError = !source.QueuesConfigured ? text["QUEUE monitoring is not configured on this panel."]
            : samples.Any(s => QueueSourceHealth.Problem(s, clock.GetUtcNow()) is not null)
                ? text["Some QUEUE sources are unavailable. Queue activity is shown only with current controller data."] : null;
        Permissions = permissions;
        Observation = observation;
        InboundError = source.RegistrationUnavailable ? text["Some registration sources are unavailable. Extension totals may be incomplete."]
            : source.InboundUnavailable ? text["Some call sources are unavailable. Call totals may be incomplete."] : null;
        Observation.AddQueue(QueueBoardProjection.Create(samples, Observation.Rows, context, clock.GetUtcNow()));
        Cards = Observation.Cards;
        Rows = Observation.Rows;
        await view.Observed();
    }
}
