using System.Collections.Immutable;
using System.Security.Claims;
using Microsoft.Extensions.Logging.Abstractions;
using Sufficit.Identity.Authorization;
using Sufficit.Telephony.Panel;
using Sufficit.Telephony.Panel.Localization;
using Sufficit.Telephony.Panel.Operations;
using Sufficit.Telephony.Panel.Security;

/// <summary>Selecting and polling a company: late answers are discarded and no data outlives its authorization.</summary>
static class LiveObservationSessionChecks
{
    private static readonly Guid First = Guid.NewGuid(), Second = Guid.NewGuid();

    public static async Task Run(Action<bool, string> check)
    {
        using var sessions = new PanelSessions(new FakeHttp(), TimeProvider.System);
        // Nothing listens there: the stream fails at once, as when the exchange's events are down.
        await using var offline = new OperationsConnection(new ClaimsPrincipal(), sessions, null, new PanelOptions { EventsHubUrl = "http://127.0.0.1:1/" });
        var clock = new FakeClock();
        var text = new PanelText(); text.SetLanguage("en");
        (LiveObservationSession Session, Source Source, View View) Create()
        {
            var source = new Source(offline); var view = new View();
            return (new(source, view, new PanelDiagnostics(NullLogger<PanelDiagnostics>.Instance, clock), text, clock, default), source, view);
        }
        static Task Settings() => Task.CompletedTask;

        // A complete selection.
        var (session, source, view) = Create();
        await session.Select(First, "Company", null, false, null);
        check(session.Error is null && session.Context == First && session.ClientName == "Company", "A readable company is selected");
        check(session.Cards.Single().Label == "6001" && session.Supervisor is not null, "The catalogue and the supervision extension are read");
        check(!session.Busy && !session.QueueLoading && session.ObservationError is null, "A stream that is down does not fail the selection");
        check(view.Log == "changed resolved changed observed", "The page paints the empty selection, then the catalogue, then the observation");

        // Polling.
        source.CardReads = 0;
        check(await session.Poll(Settings) && source.CardReads == 0, "Polling keeps a recent catalogue");
        clock.Now += LiveObservationSession.CatalogueLifetime + TimeSpan.FromSeconds(1);
        check(await session.Poll(Settings) && source.CardReads == 1, "Polling reads the catalogue again once it is old");
        session.Clear();
        check(session.Context == First && session.Cards.Length == 0 && !session.Permissions.PanelAllowed && view.Log.EndsWith("cleared"), "Clearing drops the data and keeps the selection");

        // Live evidence lost, configured resources kept.
        (session, source, view) = Create();
        await session.Select(First, "Company", null, false, null);
        source.OnObservation = () => throw new HttpRequestException();
        check(await session.Poll(Settings) && session.Error is null && session.ObservationError is not null && session.Cards.Length == 1, "A failed observation keeps the configured resources");
        check(view.Log.EndsWith("lost"), "The page drops what was prepared on the lost evidence");
        source.OnObservation = null;
        await session.Poll(Settings);
        check(session.ObservationError is null, "The next complete observation clears the warning");

        // Permission revoked while polling.
        source.OnObservation = () => throw new UnauthorizedAccessException();
        check(await session.Poll(Settings) && session.Error is not null && session.Failure is not null && session.Cards.Length == 0, "A revoked permission leaves nothing on screen");
        check(!await session.Poll(Settings), "Polling stops after a failure");
        source.OnObservation = null;
        await session.Select(First, "Company", null, false, null);
        check(await session.Poll(() => throw new OperationCanceledException()) && session.Error is not null, "A failure of the settings read is handled like a read failure");

        // A passing failure that leaves nothing on screen.
        (session, source, view) = Create();
        source.OnCards = _ => throw new HttpRequestException();
        await session.Select(First, "Company", null, false, null);
        check(session.Error is not null && !await session.Poll(Settings) && source.CardReads == 1, "An unavailable service is not asked again at every tick");
        source.OnCards = null; clock.Now += LiveObservationSession.RetryInterval;
        var settings = 0;
        check(await session.Poll(() => { settings++; return Task.CompletedTask; }) && session.Error is null && session.Cards.Length == 1
            && session.Context == First && session.ClientName == "Company" && settings == 1, "The same selection comes back by itself");
        await session.Poll(() => throw new TimeoutException());
        check(session.Error is not null, "A failure while polling stops the view");
        clock.Now += LiveObservationSession.RetryInterval;
        check(await session.Poll(Settings) && session.Error is null, "And polling resumes");
        source.OnObservation = () => throw new UnauthorizedAccessException();
        await session.Poll(Settings); source.OnObservation = null; clock.Now += TimeSpan.FromHours(1);
        check(!await session.Poll(Settings) && session.Error is not null, "A refused access is never retried by itself");

        // The page is closed in the middle of a reading.
        using var closing = new CancellationTokenSource();
        source = new Source(offline); view = new View();
        session = new(source, view, new PanelDiagnostics(NullLogger<PanelDiagnostics>.Instance, clock), text, clock, closing.Token);
        await session.Select(First, "Company", null, false, null);
        source.OnObservation = () => { closing.Cancel(); throw new OperationCanceledException(); };
        check(!await session.Poll(Settings) && session.Error is null && session.Failure is null, "Closing the page is not a failure");

        // A company the account cannot read.
        (session, source, view) = Create();
        source.Granted = new(false, ImmutableHashSet.Create(First), []);
        await session.Select(Second, "Other", null, false, null);
        check(session.DeniedContext == Second && session.DeniedGrants.CanRead(First) && session.Cards.Length == 0, "A foreign company is named together with what the account does have");
        await session.Select(null, "All", null, false, null);
        check(session.DeniedContext is null && session.Context == First && session.ClientName == First.ToString("D"), "An account of one company always lands on it");
        check(session.Supervisor is null && source.SupervisorReads == 0, "The supervision extension is read only for who may supervise");

        // Another selection while the first one is still reading.
        (session, source, view) = Create();
        var gate = new TaskCompletionSource();
        source.OnCards = id => id == First ? gate.Task : Task.CompletedTask;
        var late = session.Select(First, "First", null, false, null);
        check(session.Busy && !await session.Poll(Settings), "Polling waits for a running selection");
        await session.Select(Second, "Second", null, false, null);
        var painted = view.Log;
        gate.SetResult(); await late;
        check(session.Context == Second && session.ClientName == "Second" && !session.Busy && view.Log == painted, "A late answer changes nothing of the new selection");
        gate = new TaskCompletionSource(); source.OnCards = null; source.OnObservation = () => gate.Task;
        late = session.Select(First, "First", null, false, null);
        source.OnObservation = null;
        await session.Select(Second, "Second", null, false, null);
        gate.SetException(new UnauthorizedAccessException()); await late;
        check(session.Context == Second && session.Error is null && session.Cards.Length == 1, "A late failure does not clear the new selection");

        // Portfolio of a representative.
        (session, source, view) = Create();
        source.Granted = new(false, ImmutableHashSet.Create(First, Second), []);
        source.Own = First;
        await session.Select(null, "All", null, true, null);
        check(session.RepresentativeId == First && session.Portfolio!.Companies.Count == 2 && session.Cards.Length == 2, "A representative starts on the own portfolio");
        await session.Select(null, "All", null, false, null);
        check(session.RepresentativeId is null && session.Portfolio is null, "Leaving the portfolio is respected after the first load");
        check(session.Error is not null && session.Cards.Length == 0, "Without a company or portfolio there is no catalogue to fall back to when the stream is down");

        // Preview.
        (session, source, view) = Create();
        await session.Select(First, "Preview", null, false, () => throw new UnauthorizedAccessException());
        check(source.PermissionReads == 0 && session.Error is not null && !session.Busy, "The preview reads nothing and fails like a real selection");
    }

    private sealed class View : ILiveObservationView
    {
        private readonly List<string> log = [];
        public string Log => string.Join(' ', log);
        public void Changed() => log.Add("changed");
        public void AccessResolved() => log.Add("resolved");
        public void PortfolioChanged() => log.Add("portfolio");
        public void EvidenceLost() => log.Add("lost");
        public void Cleared() => log.Add("cleared");
        public Task Observed() { log.Add("observed"); return Task.CompletedTask; }
    }

    private sealed class Source(OperationsConnection connection) : ILiveObservationSource
    {
        public CurrentAuthorization Granted = new(true, [], []);
        public Guid? Own;
        public int CardReads, SupervisorReads, PermissionReads;
        public Func<Guid, Task>? OnCards;
        public Func<Task>? OnObservation;
        private static EventsPanelCardInfo[] Catalogue() => [new() { Label = "6001", Kind = EventsPanelCardKind.PEER, Channels = ["^PJSIP/6001"] }];

        public Task<CurrentAuthorization> Permissions(CancellationToken ct) { PermissionReads++; return Task.FromResult(Granted); }
        public Task<Guid?> OwnRepresentative(CurrentAuthorization access, CancellationToken ct) => Task.FromResult(Own);
        public Task<RepresentativePortfolio> Portfolio(Guid id, RepresentativePortfolio? previous, CancellationToken ct) =>
            Task.FromResult(new RepresentativePortfolio(id, new() { [First] = "First", [Second] = "Second" }, Granted.Manager));
        public Task<Dictionary<Guid, EventsPanelCardInfo[]>> PortfolioCatalogues(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
            Task.FromResult(ids.ToDictionary(id => id, _ => Catalogue()));
        public async Task<EventsPanelCardInfo[]> Cards(Guid? context, CancellationToken ct)
        {
            CardReads++;
            if (OnCards is not null) await OnCards(context!.Value);
            return Catalogue();
        }
        public Task<(Guid Id, string Title)?> Supervisor(CancellationToken ct) { SupervisorReads++; return Task.FromResult<(Guid, string)?>((Guid.NewGuid(), "6007")); }
        public Task<OperationsConnection> Connection(CancellationToken ct) => Task.FromResult(connection);
        public async Task<AuthorizedObservation> Observation(Guid? context, EventsPanelCardInfo[] cards, CancellationToken ct, RepresentativePortfolio? portfolio)
        {
            if (OnObservation is not null) await OnObservation();
            return portfolio is not null ? AuthorizedObservation.ForPortfolio(await PortfolioCatalogues(portfolio.Companies.Keys, ct), [], Granted)
                : AuthorizedObservation.ForCustomer(cards, [], Granted, context);
        }
        public bool RegistrationUnavailable => false;
        public bool InboundUnavailable => false;
        public bool QueuesConfigured => true;
        public Task<QueueBoardSample[]> Queues(Guid? context, CancellationToken ct, RepresentativePortfolio? portfolio) => Task.FromResult(Array.Empty<QueueBoardSample>());
    }
}
