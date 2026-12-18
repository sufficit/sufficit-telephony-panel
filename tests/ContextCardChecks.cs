using System.Text.Json;
using Sufficit.Identity.Authorization;
using Sufficit.Telephony.Panel;
using Sufficit.Telephony.Panel.Operations;

internal static class ContextCardChecks
{
    public static async Task Run(Action<bool, string> check)
    {
        var owner = Guid.NewGuid();
        var context = BoardViewQuery.Parse($"https://panel.example/?contextid={owner:N}").ContextId;
        var now = DateTimeOffset.UtcNow;
        var extensions = Enumerable.Range(6001, 8).ToDictionary(n => n, _ => Guid.NewGuid());
        using var http = new FakeHttp { Body = JsonSerializer.Serialize(extensions.Select(pair =>
            new EventsPanelCardInfo { Label = pair.Key.ToString(), Kind = EventsPanelCardKind.PEER,
                Channels = [$"^PJSIP/{pair.Value:N}", $"^PJSIP/wss-{pair.Value:N}"] })) };
        var api = new OperationsApi(http);
        var cards = await api.Cards("test", context, default);
        check(http.LastUri?.PathAndQuery == $"/telephony/panel/cards?contextid={owner:D}", "URL context requests its own catalogue");
        EndpointRegistration Contact(int n) => new(owner, extensions[n], n.ToString(), n.ToString(), "eveo-alpha",
            now, now.AddMinutes(5), null, null);
        var registered = new[] { Contact(6001), Contact(6004), Contact(6005), Contact(6008) };
        var ami = registered[0].Row(now) with { Id = "ami", Account = null };
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(new { sub = "reader", authorization = new { schemaVersion = 1, grants = new[] { "telephony.panel:" + owner } } }));
        var permissions = CurrentAuthorization.Parse(json.RootElement, "reader");

        OperatorTile[] Project(EndpointRegistration[] contacts)
        {
            var catalogue = EndpointRegistration.Attach(cards, contacts);
            var observed = AuthorizedObservation.ForCustomer(catalogue, EndpointRegistration.Merge([ami], contacts, now), permissions, context);
            var tiles = OperatorTile.Create(observed.Cards, observed.ByCard);
            return BoardRuleEngine.Apply(tiles, new BoardConfiguration());
        }

        var board = Project(registered);
        check(board.Select(t => t.DisplayTitle).SequenceEqual(extensions.Keys.Select(n => n.ToString())),
            "All eight configured extensions appear with just four registrations");
        check(BoardTotals.Reachable(board) == 4 && board.Count(t => t.Rows.Length == 0 && t.Status.Tone == "unknown") == 4,
            "Unobserved catalogue cards carry no invented presence");
        check(EndpointContactTarget.From(board.Single(t => t.DisplayTitle == "6006"), context) == new EndpointContactTarget(owner, extensions[6006]),
            "An idle extension can open its own contacts before the first event");
        var historyPath = Path.Combine(Path.GetTempPath(), $"panel-context-{Guid.NewGuid():N}.json");
        try
        {
            var inventory = new BoardInventoryStore(historyPath);
            var retained = await inventory.Observe(context, board, cards, true);
            check(retained.Length == 8 && BoardTotals.Reachable(retained) == 4, "Retention preserves idle catalogue cards");
        }
        finally { File.Delete(historyPath); }
        var arrived = Project([.. registered, Contact(6006), Contact(6006) with { Node = "google" }]);
        check(arrived.Length == 8 && BoardTotals.Reachable(arrived) == 5 && arrived.Single(t => t.DisplayTitle == "6006").Nodes.Length == 2,
            "Discoveries enrich the configured card across nodes without duplicating it");
        check(Project(registered).Length == 8 && cards.All(card => card.Channels.Count == 2), "Expiry keeps the original catalogue intact");

        var extra = Contact(6006) with { EndpointId = Guid.NewGuid(), Title = "6010", Label = "6010" };
        var beforeRefresh = Project([.. registered, extra]);
        check(beforeRefresh.Length == 9 && beforeRefresh.Count(t => t.Title == "6010") == 1,
            "A newly discovered, owned registration is kept before catalogue refresh");
        var collision = new EventsPanelCardInfo { Label = "6006", Kind = EventsPanelCardKind.PEER, Channels = ["^PJSIP/6006"] };
        var separate = EndpointRegistration.Attach([collision], [Contact(6006)]);
        check(separate.Length == 2 && separate[0].Channels.Count == 1, "A short number alone cannot link an unrelated device");
    }
}
