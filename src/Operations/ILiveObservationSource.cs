using Sufficit.Identity.Authorization;

namespace Sufficit.Telephony.Panel.Operations;

/// <summary>Everything <see cref="LiveObservationSession"/> reads upstream, always as the signed-in user.</summary>
public interface ILiveObservationSource
{
    Task<CurrentAuthorization> Permissions(CancellationToken ct);
    Task<Guid?> OwnRepresentative(CurrentAuthorization access, CancellationToken ct);
    Task<RepresentativePortfolio> Portfolio(Guid id, RepresentativePortfolio? previous, CancellationToken ct);
    Task<Dictionary<Guid, EventsPanelCardInfo[]>> PortfolioCatalogues(IReadOnlyCollection<Guid> ids, CancellationToken ct);
    Task<EventsPanelCardInfo[]> Cards(Guid? context, CancellationToken ct);
    Task<(Guid Id, string Title)?> Supervisor(CancellationToken ct);
    Task<OperationsConnection> Connection(CancellationToken ct);
    Task<AuthorizedObservation> Observation(Guid? context, EventsPanelCardInfo[] cards, CancellationToken ct, RepresentativePortfolio? portfolio);
    /// <summary>Whether the last <see cref="Observation"/> lacked a registration source.</summary>
    bool RegistrationUnavailable { get; }
    /// <summary>Whether the last <see cref="Observation"/> lacked a call source.</summary>
    bool InboundUnavailable { get; }
    bool QueuesConfigured { get; }
    Task<QueueBoardSample[]> Queues(Guid? context, CancellationToken ct, RepresentativePortfolio? portfolio);
}
