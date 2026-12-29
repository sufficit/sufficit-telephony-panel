namespace Sufficit.Telephony.Panel.Operations;

/// <summary>Page filters the distribution follows. An empty node or search does not filter.</summary>
/// <param name="QueueId">Queue controller id from the page address; it focuses that queue.</param>
public sealed record QueueDistributionFilter(Guid? Context, string Node, string Search, string QueueId);
