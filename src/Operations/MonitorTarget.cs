namespace Sufficit.Telephony.Panel.Operations;

/// <summary>
/// Server-side resolution of a channel-supervision target. It must judge the same rows the board
/// showed (inherited manager accounts, DID inbound rows, linked call legs); otherwise the button is
/// offered and the confirmation is rejected.
/// </summary>
public static class MonitorTarget
{
    /// <summary>Returns a non-sensitive block code, or null when <paramref name="targetId"/> may be supervised.</summary>
    public static string? BlockReason(ObservedResource[] rows, string targetId, Guid context, EventsPanelCardInfo[] cards,
        bool connected, DateTimeOffset now)
    {
        var row = rows.FirstOrDefault(x => x.Id == targetId);
        if (row is null) return "not-observed";
        if (MonitorActionGuard.BlockReason(row, context, connected, now) is not null) return "guard";
        if (Anchored(row, cards)) return null;
        // A leg without its own card (carrier trunk, internal leg) qualifies only when a leg of the same
        // call on the same server belongs to this company and matches one of its cards.
        var linked = row.Details.GetValueOrDefault("linkedid");
        if (!LiveProjection.Meaningful(linked)) return "no-card";
        return rows.Any(other => other.Id != row.Id && other.Kind == "call" && other.Node == row.Node
            && other.Details.GetValueOrDefault("linkedid") == linked
            && Guid.TryParse(other.Account, out var account) && account == context && Anchored(other, cards))
            ? null : "no-card";
    }

    private static bool Anchored(ObservedResource row, EventsPanelCardInfo[] cards) => cards.Any(card =>
        LiveProjection.Matches(card, row) || InboundCatalogueEntry.Matches(card, row) || InboundCallSnapshot.MatchesEndpoint(card, row));
}
