using Sufficit.Identity.Authorization;

namespace Sufficit.Telephony.Panel.Operations;

/// <summary>Production source: telephony through <see cref="OperationsAccess"/>, queues through <see cref="QueueBoardAccess"/>.</summary>
public sealed class LiveObservationSource(OperationsAccess access, QueueBoardAccess queues) : ILiveObservationSource
{
    public Task<CurrentAuthorization> Permissions(CancellationToken ct) => access.Permissions(ct);
    public Task<Guid?> OwnRepresentative(CurrentAuthorization current, CancellationToken ct) => access.OwnRepresentative(current, ct);
    public Task<RepresentativePortfolio> Portfolio(Guid id, RepresentativePortfolio? previous, CancellationToken ct) => access.Portfolio(id, previous, ct);
    public Task<Dictionary<Guid, EventsPanelCardInfo[]>> PortfolioCatalogues(IReadOnlyCollection<Guid> ids, CancellationToken ct) => access.PortfolioCatalogues(ids, ct);
    public Task<EventsPanelCardInfo[]> Cards(Guid? context, CancellationToken ct) => access.Cards(context, ct);
    public Task<(Guid Id, string Title)?> Supervisor(CancellationToken ct) => access.Supervisor(ct);
    public Task<OperationsConnection> Connection(CancellationToken ct) => access.Connection(ct);
    public Task<AuthorizedObservation> Observation(Guid? context, EventsPanelCardInfo[] cards, CancellationToken ct, RepresentativePortfolio? portfolio) =>
        access.Observation(context, cards, ct, portfolio);
    public bool RegistrationUnavailable => access.RegistrationUnavailable;
    public bool InboundUnavailable => access.InboundUnavailable;
    public bool QueuesConfigured => queues.Configured;
    public Task<QueueBoardSample[]> Queues(Guid? context, CancellationToken ct, RepresentativePortfolio? portfolio) => queues.Read(context, ct, portfolio);
}
