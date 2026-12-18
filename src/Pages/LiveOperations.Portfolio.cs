using Sufficit.Telephony.Panel.Operations;

namespace Sufficit.Telephony.Panel.Pages;

public partial class LiveOperations
{
    private Guid? RepresentativeId;
    private Guid? OwnRepresentative;
    private RepresentativePortfolio? Portfolio;
    private string RepresentativeSearch = "";
    private bool RepresentativeSearched;
    private (Guid Id, string Title, int Total)[] RepresentativeResults = [];

    private string Company(Guid? id) => id is { } owner ? Portfolio?.Companies.GetValueOrDefault(owner) ?? "" : "";
    private string PortfolioLink(Guid id) => new Uri(new Uri(Navigation.BaseUri), $"board?representativeid={id:N}").AbsoluteUri;

    private async Task SearchRepresentatives()
    {
        if (Busy || !Permissions.Manager) return;
        var version = selectionVersion;
        Busy = true; SearchError = null; RepresentativeSearched = false; RepresentativeResults = [];
        try
        {
            var results = Demo ? [(CustomerAccessPreview.First, "Rede demonstração", 1)]
                : await Access.Representatives(RepresentativeSearch, lifetime.Token);
            if (version != selectionVersion) return;
            RepresentativeResults = results;
            RepresentativeSearched = true;
        }
        catch (Exception e)
        {
            if (version != selectionVersion) return;
            SearchFailure = Diagnostics.Report(e, "representative-search"); SearchError = ErrorText(e);
        }
        finally { if (version == selectionVersion) Busy = false; }
    }

    private Task SelectRepresentative(Guid id)
    {
        SearchText = RepresentativeSearch = Filter = "";
        Node = StatusFilter = "all"; TextKinds = BoardViewQuery.Kinds.ToArray(); OnlyObservedChannels = false;
        return SelectClient(null, "", representative: id);
    }

    // Development preview uses the same tenant projection and card rendering as real portfolios.
    private void LoadPortfolioPreview(Guid id)
    {
        if (!Demo || id != CustomerAccessPreview.First || !Permissions.Manager && id != OwnRepresentative)
            throw new UnauthorizedAccessException();
        var child = CustomerAccessPreview.Second;
        Portfolio = new(id, new() { [id] = "Rede demonstração", [child] = "Empresa representada" }, Permissions.Manager);
        Portfolio.Check(Permissions);
        EventsPanelCardInfo Peer(int number) => new() { Label = $"Ramal {number}", Kind = EventsPanelCardKind.PEER, Channels = [$"^SIP/{number}"] };
        var endpoint = Guid.Parse("33333333-3333-7333-8333-333333333333");
        var catalogues = new Dictionary<Guid, EventsPanelCardInfo[]>
        {
            [id] = [new() { Kind = EventsPanelCardKind.PEER, Label = "6001 · Recepção", Channels = [$"^PJSIP/{endpoint:N}"] }],
            [child] = [Peer(6001), .. Enumerable.Range(101, 119).Select(Peer),
                .. Enumerable.Range(1, 41).Select(n => new EventsPanelCardInfo { Label = $"Entrada {n:D2}", Kind = EventsPanelCardKind.TRUNK, Channels = [$"^SIP/provider{n}"] }),
                .. Enumerable.Range(1, 41).Select(n => new EventsPanelCardInfo { Label = $"Fila {n:D2}", Kind = EventsPanelCardKind.QUEUE, Channels = [$"queue:{child:N}:{n:D32}"] })]
        };
        var now = DateTimeOffset.UtcNow;
        var discovered = new ObservedResource("found", "pbx", "peer", "SIP/999", "available", null, null, child.ToString("N"), now, now, new Dictionary<string,string>());
        Observation = AuthorizedObservation.ForPortfolio(catalogues, [discovered], Permissions);
        Observation.AddLegacySip(new(now.ToUnixTimeSeconds(), [new(id, endpoint, "0004756001", "Unmonitored")]), null, [], now);
        Cards = Observation.Cards; Rows = Observation.Rows;
    }
}
