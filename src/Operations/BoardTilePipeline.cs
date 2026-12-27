namespace Sufficit.Telephony.Panel.Operations;

/// <summary>
/// The steps from the authorized catalogue and observation to the tiles of the operator board. Each step keeps
/// its last result and recomputes only when one of its inputs is a different instance, so a render that changes
/// nothing costs three reference comparisons. One instance per circuit; not thread-safe.
/// </summary>
public sealed class BoardTilePipeline
{
    private (EventsPanelCardInfo[]? Cards, AuthorizedObservation? Observation, bool ShowContext) rawKey;
    private OperatorTile[] raw = [];
    private (OperatorTile[]? Source, string? Revision, ObservedResource[]? Rows, bool Portfolio) classifiedKey;
    private OperatorTile[] classified = [];
    private (OperatorTile[]? Source, string? Node) groupedKey;
    private OperatorTile[] grouped = [];

    /// <summary>One tile per catalogue card with its current observations.</summary>
    public OperatorTile[] Raw(EventsPanelCardInfo[] cards, AuthorizedObservation observation, bool showContext)
    {
        if (ReferenceEquals(rawKey.Cards, cards) && ReferenceEquals(rawKey.Observation, observation) && rawKey.ShowContext == showContext) return raw;
        rawKey = (cards, observation, showContext);
        return raw = OperatorTile.Create(cards, observation.ByCard, showContext, observation.CardContexts);
    }

    /// <summary>Shared board rules (never applied to a portfolio, which spans companies) and call flow between tiles.</summary>
    public OperatorTile[] Classified(OperatorTile[] source, BoardConfiguration configuration, ObservedResource[] rows, bool portfolio)
    {
        if (ReferenceEquals(classifiedKey.Source, source) && classifiedKey.Revision == configuration.Revision
            && ReferenceEquals(classifiedKey.Rows, rows) && classifiedKey.Portfolio == portfolio) return classified;
        classifiedKey = (source, configuration.Revision, rows, portfolio);
        return classified = BoardCallFlow.Attach(portfolio ? source : BoardRuleEngine.Apply(source, configuration), rows);
    }

    /// <summary>Tiles seen on the chosen server, with queue and trunk aliases merged into one card each.</summary>
    public OperatorTile[] Grouped(OperatorTile[] source, string node)
    {
        if (ReferenceEquals(groupedKey.Source, source) && groupedKey.Node == node) return grouped;
        groupedKey = (source, node);
        return grouped = TrunkCardGrouping.Merge(QueueCardGrouping.Merge(source.Where(t => node == "all" || t.SeenOn(node))));
    }
}
