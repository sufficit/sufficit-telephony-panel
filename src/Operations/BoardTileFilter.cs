namespace Sufficit.Telephony.Panel.Operations;

/// <summary>What the operator chose to see on the board: state, activity, kinds searched by text and the text itself.</summary>
public sealed record BoardTileFilter(string Status, bool OnlyObserved, IReadOnlyCollection<string> TextKinds, string Text,
    Guid? RepresentativeId, Func<Guid?, string> Company)
{
    public static bool MatchStatus(string status, ObservedResource row) => status switch
    {
        "all" => true,
        "online" or "offline" => row.Peer?.Reachability == status,
        "registered" or "unregistered" => row.Peer?.Registration == status,
        "unqualified" => row.Peer is { Registration: "registered", Reachability: not ("online" or "offline") },
        "unknown" => row.Kind == "peer" && (row.Peer is null || row.Peer.Registration == "unknown"),
        "busy" => row.Kind == "call" || row.Peer?.DeviceLabel is "Em uso" or "Ocupado" or "Tocando" or "Tocando em uso",
        _ => false
    };

    public static bool MatchText(string filter, string text) =>
        string.IsNullOrWhiteSpace(filter) || text.Contains(filter, StringComparison.OrdinalIgnoreCase);

    private static string Kind(OperatorTile tile) =>
        tile.Kind == EventsPanelCardKind.TRUNK ? "trunks" : tile.Kind == EventsPanelCardKind.QUEUE ? "queues" : "peers";

    public bool Matches(OperatorTile tile) =>
        (!OnlyObserved || tile.HasObservedActivity)
        && (Status == "all" || Status == "unknown" && (tile.Rows.Length == 0 || tile.Queue is { State: "stale" })
            || Status == "busy" && tile.HasObservedActivity || tile.Rows.Any(row => MatchStatus(Status, row)))
        // The text only narrows the kinds it was asked to search; the other kinds stay on the board.
        && (!TextKinds.Contains(Kind(tile)) || MatchText(Text, Company(tile.ContextId) + " " + tile.Title + " " + tile.Node + " "
            + string.Join(" ", tile.Keys) + " " + string.Join(" ", tile.Rows.Select(r => r.Key + " " + r.Caller + " " + r.Destination))));

    /// <summary>Matching tiles, the representative's own company first, then by company name.</summary>
    public OperatorTile[] Apply(IEnumerable<OperatorTile> tiles) => tiles.Where(Matches)
        .OrderBy(t => t.ContextId == RepresentativeId ? 0 : 1)
        .ThenBy(t => Company(t.ContextId), StringComparer.OrdinalIgnoreCase).ThenBy(t => t.ContextId)
        .ToArray();
}
