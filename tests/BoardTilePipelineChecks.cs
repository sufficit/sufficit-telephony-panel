using Sufficit.Telephony.Panel;
using Sufficit.Telephony.Panel.Operations;

/// <summary>Board tile steps recompute only on a changed input; the filter narrows without hiding other kinds.</summary>
static class BoardTilePipelineChecks
{
    public static void Run(Action<bool, string> check)
    {
        var now = DateTimeOffset.UtcNow;
        ObservedResource Row(string key, string kind = "peer", PeerEvidence? peer = null) =>
            new(key, "eveo", kind, key, "unknown", "5511999990000", "6001", null, now, now, new Dictionary<string, string>()) { Peer = peer };
        var own = Guid.NewGuid(); var other = Guid.NewGuid();
        string Company(Guid? id) => id == own ? "Zeta" : id == other ? "Alfa" : "";
        var registered = new OperatorTile("a", "Reception 6001", "eveo", EventsPanelCardKind.PEER, [Row("PJSIP/6001", peer: new() { Registration = "registered", Reachability = "online" })])
            { ContextId = own, Keys = ["PJSIP/6001"] };
        var silent = new OperatorTile("b", "Warehouse 6002", "eveo", EventsPanelCardKind.PEER, []) { ContextId = other, Keys = ["PJSIP/6002"] };
        var talking = new OperatorTile("c", "Sales 6003", "apoint", EventsPanelCardKind.PEER, [Row("PJSIP/6003-0000001", "call")]) { ContextId = other, Keys = ["PJSIP/6003"] };
        var trunk = new OperatorTile("d", "Carrier", "eveo", EventsPanelCardKind.TRUNK, []) { ContextId = other, Keys = ["PJSIP/carrier"] };
        OperatorTile[] all = [registered, silent, talking, trunk];
        BoardTileFilter Filter(string status = "all", bool observed = false, string text = "", string[]? kinds = null, Guid? representative = null) =>
            new(status, observed, kinds ?? ["peers", "trunks", "queues"], text, representative, Company);
        string Ids(OperatorTile[] tiles) => string.Concat(tiles.Select(t => t.Id));

        check(Ids(Filter().Apply(all)) is "bcda", "Without a representative, tiles are ordered by company name");
        check(Ids(Filter(representative: own).Apply(all)) is "abcd", "The representative's own company comes first");
        check(Ids(Filter("registered").Apply(all)) == "a", "Registration filter keeps only tiles with a matching row");
        check(Ids(Filter("unknown").Apply(all)) == "bd", "Tiles without any observation are the unknown ones");
        check(Ids(Filter("busy").Apply(all)) == "c" && Ids(Filter(observed: true).Apply(all)) == "c", "Activity filters keep the tile with a channel");
        check(Ids(Filter(text: "6002").Apply(all)) == "b", "Text matches the title");
        check(Ids(Filter(text: "zeta").Apply(all)) == "a", "Text matches the company name, ignoring case");
        check(Ids(Filter(text: "5511999990000").Apply(all)) == "ca", "Text matches the numbers of the observed rows");
        check(Ids(Filter(text: "6002", kinds: ["peers"]).Apply(all)) == "bd", "Text narrows only the kinds it searches; trunks stay visible");
        check(Ids(Filter("nonsense").Apply(all)) == "", "An unknown state matches nothing instead of everything");
        check(BoardTileFilter.MatchStatus("unqualified", Row("x", peer: new() { Registration = "registered", Reachability = "unqualified" }))
            && !BoardTileFilter.MatchStatus("unqualified", Row("x", peer: new() { Registration = "registered", Reachability = "online" })),
            "Unqualified means registered without a reachability answer");
        check(BoardTileFilter.MatchText("  ", "anything") && !BoardTileFilter.MatchText("x", "abc"), "Blank text matches everything");

        var pipeline = new BoardTilePipeline();
        var configuration = new BoardConfiguration { Revision = "r1" };
        ObservedResource[] rows = [];
        var classified = pipeline.Classified(all, configuration, rows, portfolio: false);
        check(ReferenceEquals(classified, pipeline.Classified(all, configuration, rows, false)), "Unchanged inputs reuse the classified tiles");
        check(!ReferenceEquals(classified, pipeline.Classified(all, configuration with { Revision = "r2" }, rows, false)), "A new rules revision reclassifies");
        check(!ReferenceEquals(pipeline.Classified(all, configuration, rows, false), pipeline.Classified(all, configuration, [Row("PJSIP/6009")], false)), "New rows reattach call flow");
        check(!ReferenceEquals(pipeline.Classified(all, configuration, rows, false), pipeline.Classified(all, configuration, rows, true)), "Entering a portfolio reclassifies");
        var grouped = pipeline.Grouped(all, "all");
        check(ReferenceEquals(grouped, pipeline.Grouped(all, "all")) && grouped.Length == 4, "Unchanged inputs reuse the grouped tiles");
        check(Ids(pipeline.Grouped(all, "apoint")) == "c", "Choosing a server keeps only the tiles seen on it");
        check(pipeline.Grouped(all, "all").Length == 4, "Returning to all servers regroups");

        var observation = new AuthorizedObservation();
        EventsPanelCardInfo[] cards = [new() { Kind = EventsPanelCardKind.PEER, Label = "6001", Channels = ["PJSIP/6001"] }];
        var raw = pipeline.Raw(cards, observation, showContext: false);
        check(raw.Length == 1 && ReferenceEquals(raw, pipeline.Raw(cards, observation, false)), "Unchanged catalogue and observation reuse the raw tiles");
        check(!ReferenceEquals(raw, pipeline.Raw(cards, new AuthorizedObservation(), false)), "A new observation rebuilds the raw tiles");
        check(!ReferenceEquals(pipeline.Raw(cards, observation, false), pipeline.Raw(cards, observation, true)), "A change of scope rebuilds the raw tiles");
    }
}
