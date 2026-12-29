using Sufficit.Telephony.Streaming;

namespace Sufficit.Telephony.Panel.Operations;

/// <summary>What <see cref="QueueDistributionSession"/> reads, always limited to the user's companies by the implementation.</summary>
public interface IQueueDistributionSource
{
    Task<DistributionReply> Read(Guid? context, string node, string queue, bool summary, CancellationToken ct, string search = "");
    Task<QueueConfigurationItem?> Configuration(Guid context, string node, string queueId, CancellationToken ct);
    Task<QueueShiftView[]> Shifts(Guid context, string node, string queueId, IReadOnlyList<QueueConfigShift> shifts, CancellationToken ct);
}
