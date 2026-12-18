using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.JSInterop;
using Microsoft.AspNetCore.Components.Authorization;
using Sufficit.Blazor.UI.Components;
using Sufficit.Identity.Authorization;
using Sufficit.Telephony.Panel;
using Sufficit.Telephony.Monitor;
using Sufficit.Telephony.Panel.Localization;
using Sufficit.Telephony.Panel.Monitoring;
using Sufficit.Telephony.Panel.Operations;
using Sufficit.Telephony.Panel.Security;

namespace Sufficit.Telephony.Panel.Pages;

// State, URL sync, data loading and supervision logic. Markup and render fragments live in LiveOperations.razor.
public partial class LiveOperations
{
    private LiveFormat Format => new(Text);
    [Parameter] public bool BoardPage { get; set; }
    // Start in the requested area so the board is never mounted and torn down before the URL is applied.
    protected override void OnInitialized()
    {
        if (BoardPage) return;
        var tab = BoardViewQuery.Parse(Navigation.Uri).Tab;
        Tab = tab == "trunks" ? "extensions" : tab;
    }
    // The operator board always takes the whole viewport below the header; it is never one tab among lists.
    private bool Fill => BoardPage || Tab == "board";
    private bool fitted;
    private string[] TextKinds = BoardViewQuery.Kinds.ToArray();
    private bool UrlReady;
    private bool urlPending, replaceUrl;
    private string lastWrittenUrl = "";
    private string BoardUrl => Navigation.GetUriWithQueryParameters(new Uri(new Uri(Navigation.BaseUri), "board").ToString(), new Dictionary<string, object?>(CurrentQuery.Parameters()) { ["preview"] = Demo ? "true" : null, ["tab"] = null });
    private BoardViewQuery CurrentQuery => new() { ContextId = Context, RepresentativeId = RepresentativeId, Text = Filter, Node = Node, State = StatusFilter, TextKinds = TextKinds, Channels = OnlyObservedChannels, Tab = Tab, Page = Page };
    private void WriteUrl(bool replace = false)
    {
        if (!UrlReady) return;
        urlPending = true; replaceUrl = replace;
    }
    private void FlushUrl()
    {
        if (!urlPending || !UrlReady) return;
        urlPending = false;
        var uri = Navigation.GetUriWithQueryParameters(CurrentQuery.Parameters());
        if (uri == Navigation.Uri) return;
        lastWrittenUrl = uri;
        Navigation.NavigateTo(uri, replace: replaceUrl);
    }
    private async void LocationChanged(object? sender, Microsoft.AspNetCore.Components.Routing.LocationChangedEventArgs args)
    {
        if (!UrlReady || args.Location == lastWrittenUrl) { lastWrittenUrl = ""; return; }
        try { await InvokeAsync(async () => { await ApplyUrl(); if (UrlReady) StateHasChanged(); }); }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (!UrlReady) { }
    }
    private async Task ApplyUrl(bool selectContext = true)
    {
        var query = BoardViewQuery.Parse(Navigation.Uri);
        if (selectContext && (query.ContextId != Context || query.RepresentativeId != RepresentativeId))
            await SelectClient(query.ContextId, query.ContextId?.ToString("N") ?? Text["Entire exchange"], false, query.RepresentativeId);
        Filter = query.Text; Node = query.Node; StatusFilter = query.State; TextKinds = query.TextKinds;
        OnlyObservedChannels = query.Channels; Page = query.Page;
        Tab = BoardPage ? "board" : query.Tab;
        if (Tab == "trunks" && !Context.HasValue && !RepresentativeId.HasValue) Tab = "extensions";
        SettingsOpened |= Tab == "settings";
        SelectedTileId = null; Pending = null; HangupPending = null;
        WriteUrl(true);
    }
    private bool FullscreenError;
    private async Task ToggleFullscreen() { FullscreenError = !await JS.InvokeAsync<bool>("telephonyPanel.fullscreen", "board-focus"); }
    private void SetTextKind(string kind, bool value)
    {
        TextKinds = value ? TextKinds.Append(kind).Distinct().ToArray() : TextKinds.Where(k => k != kind).ToArray();
        Page = 0; WriteUrl();
    }
    private void SetBoardPage(int value) { Page = value; WriteUrl(); }
    private async Task ResetFilters() { Filter = ""; Node = "all"; StatusFilter = "all"; OnlyObservedChannels = false; TextKinds = BoardViewQuery.Kinds.ToArray(); Page = 0; if (Context.HasValue || RepresentativeId.HasValue) await ClearCompany(); WriteUrl(); }
    private bool Demo => Preview && Environment.IsDevelopment();
    private Guid? Context;
    /// <summary>Context requested in the URL that the current permissions do not cover (shown instead of an empty board).</summary>
    private Guid? DeniedContext;
    private CurrentAuthorization DeniedGrants = CurrentAuthorization.None;
    private CurrentAuthorization Permissions = CurrentAuthorization.None;
    private string ClientName = "", SearchText = "", Filter = "", Node = "all", Tab = "board";
    private string? SelectedTileId;
    private OperatorTile[] demoTiles = [];
    private EventsPanelCardInfo[]? boardCards;
    private AuthorizedObservation? boardObservation;
    private OperatorTile[] cachedTiles = [];
    private BoardConfiguration BoardConfiguration = new();
    private OperatorTile[]? inventoryTiles;
    private bool InventoryBusy, ConfirmClearInventory;
    private string? InventoryError, InventoryMessage;
    private string? BoardError;
    private bool SettingsOpened;
    private OperatorTile[]? classifiedSource;
    private string? classifiedRevision;
    private OperatorTile[] classifiedTiles = [];
    private ObservedResource[]? classifiedRows;
    private OperatorTile[] BoardTiles
    {
        get
        {
            var source = BoardConfiguration.RetainSeenResources ? inventoryTiles ?? RawBoardTiles : RawBoardTiles;
            if (!ReferenceEquals(source, classifiedSource) || classifiedRevision != BoardConfiguration.Revision || !ReferenceEquals(classifiedRows, Rows))
            {
                classifiedSource = source; classifiedRevision = BoardConfiguration.Revision;
                classifiedRows = Rows;
                classifiedTiles = BoardCallFlow.Attach(RepresentativeId.HasValue ? source : BoardRuleEngine.Apply(source, BoardConfiguration), Rows);
            }
            return classifiedTiles;
        }
    }
    private void SetBoardConfiguration(BoardConfiguration value) { BoardConfiguration = value; BoardError = null; }
    private async Task SetRetention(bool value)
    {
        if (InventoryBusy || RepresentativeId.HasValue) return;
        InventoryBusy = true; InventoryError = null; InventoryMessage = null;
        try
        {
            var draft = BoardConfiguration with { RetainSeenResources = value };
            SetBoardConfiguration(Demo ? draft with { Revision = Guid.CreateVersion7().ToString("N") }
                : await BoardAccess.Save(draft, lifetime.Token));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        { InventoryFailure = Diagnostics.Report(e, "retention-save"); InventoryError = Text["Could not save retention. Reload configuration and try again. "] + Text["Check your session and panel storage."]; }
        finally { InventoryBusy = false; }
    }
    private async Task RefreshInventory()
    {
        if (Demo || RepresentativeId.HasValue) return;
        var version = selectionVersion;
        try
        {
            var updated = await InventoryAccess.Observe(Context, RawBoardTiles, Cards, true, lifetime.Token);
            if (version == selectionVersion) { inventoryTiles = updated; InventoryError = null; }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.Text.Json.JsonException)
        {
            if (version == selectionVersion) { InventoryFailure = Diagnostics.Report(e, "inventory-read"); inventoryTiles = null; InventoryError = Text["Could not retain resources. The board shows only current observations; inventory was not deleted. Check panel storage."]; }
        }
    }
    private async Task ClearInventory()
    {
        if (InventoryBusy || RepresentativeId.HasValue) return;
        InventoryBusy = true; InventoryError = null;
        try
        {
            if (!Demo) await InventoryAccess.Clear(Context, lifetime.Token);
            inventoryTiles = null; ConfirmClearInventory = false;
            await RefreshInventory();
            InventoryMessage = Text["Remembered resources cleared. Current resources remain and new events will be remembered."];
        }
        catch (Exception e) when (e is not OperationCanceledException)
        { InventoryFailure = Diagnostics.Report(e, "inventory-clear"); InventoryError = Text["Cleanup did not complete. Check your session and panel storage, then retry."]; }
        finally { InventoryBusy = false; }
    }
    private EventCallback SimulateCallback => Demo ? EventCallback.Factory.Create(this, SimulateMissingEvents) : default;
    private void SimulateMissingEvents()
    {
        if (!Demo) return;
        inventoryTiles = (inventoryTiles ?? demoTiles).Select(t => t with { LastSeen = t.Updated ?? DateTimeOffset.UtcNow, Rows = [] }).ToArray();
        demoTiles = []; Rows = []; Observation = new(); Cards = [];
    }
    private async Task ReadBoardConfiguration()
    {
        if (Demo) return;
        try { SetBoardConfiguration(await BoardAccess.Read(lifetime.Token)); }
        catch (Exception e) when (e is not OperationCanceledException)
        { BoardFailure = Diagnostics.Report(e, "board-rules-read"); BoardError = Text["Could not load board rules. This session's last configuration was kept; use Reload configuration to try again."]; }
    }
    private OperatorTile[] RawBoardTiles
    {
        get
        {
            if (Demo && !RepresentativeId.HasValue) return demoTiles;
            if (!ReferenceEquals(boardCards, Cards) || !ReferenceEquals(boardObservation, Observation))
            {
                boardCards = Cards; boardObservation = Observation;
                cachedTiles = OperatorTile.Create(Cards, Observation.ByCard, (!Permissions.Manager || RepresentativeId.HasValue) && !Context.HasValue, Observation.CardContexts);
            }
            return cachedTiles;
        }
    }
    private OperatorTile[]? queueGroupingSource;
    private string? queueGroupingNode;
    private OperatorTile[] groupedQueueTiles = [];
    private OperatorTile[] GroupedBoardTiles
    {
        get
        {
            var source = BoardTiles;
            if (!ReferenceEquals(source, queueGroupingSource) || Node != queueGroupingNode)
            {
                queueGroupingSource = source; queueGroupingNode = Node;
                groupedQueueTiles = TrunkCardGrouping.Merge(QueueCardGrouping.Merge(source.Where(t => Node == "all" || t.SeenOn(Node))));
            }
            return groupedQueueTiles;
        }
    }
    private OperatorTile[] VisibleTiles => GroupedBoardTiles
        .Where(t => (!OnlyObservedChannels || t.HasObservedActivity) && (StatusFilter == "all" || StatusFilter == "unknown" && (t.Rows.Length == 0 || t.Queue is { State: "stale" }) || StatusFilter == "busy" && t.HasObservedActivity || t.Rows.Any(MatchStatus))
            && (!TextKinds.Contains(t.Kind == EventsPanelCardKind.TRUNK ? "trunks" : t.Kind == EventsPanelCardKind.QUEUE ? "queues" : "peers") || MatchText(Company(t.ContextId) + " " + t.Title + " " + t.Node + " " + string.Join(" ", t.Keys) + " " + string.Join(" ", t.Rows.Select(r => r.Key + " " + r.Caller + " " + r.Destination)))))
        .OrderBy(t => t.ContextId == RepresentativeId ? 0 : 1)
        .ThenBy(t => Company(t.ContextId), StringComparer.OrdinalIgnoreCase).ThenBy(t => t.ContextId)
        .ToArray();
    // Removing the last contact can remove the live tile. Keep its contacts tab open for the result.
    private OperatorTile? ContactTile;
    private int ResourceTab;
    private OperatorTile? SelectedTile => VisibleTiles.FirstOrDefault(t => t.Id == SelectedTileId)
        ?? (ResourceTab == 1 && ContactTile?.Id == SelectedTileId
            && ContactTile is { } tile && EndpointContactTarget.From(tile, Context) is { } target
            && Permissions.CanRead(target.ContextId) ? tile : null);
    private void SetResourceTab(int index)
    {
        ContactTile = index == 1 ? SelectedTile : null;
        ResourceTab = index;
        CancelAction();
    }
    private void SelectTile(OperatorTile tile) { SelectedTileId = tile.Id; SetResourceTab(0); }
    private void CloseTile() { SelectedTileId = null; SetResourceTab(0); }
    private bool Busy, Searched, ActionBusy, FocusConfirmation;
    private string? Error, SearchError, ActionMessage;
    private string StatusFilter = "all";
    private bool OnlyObservedChannels;
    private void ToggleObservedChannels() { OnlyObservedChannels = !OnlyObservedChannels; Page = 0; SelectedTileId = null; Pending = null; HangupPending = null; WriteUrl(); }
    private (Guid Id, string Title)[] Clients = [];
    private (Guid Id, string Title)? Supervisor;
    private EventsPanelCardInfo[] Cards = [];
    private EventsPanelCardInfo[] PortalCards = [];
    private bool DiagnosticPreview => Demo && Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(Navigation.Uri).Query).ContainsKey("diagnosticpreview");
    private string? InboundError;
    private PanelDiagnostic? Failure, SearchFailure, ActionFailure, BoardFailure, InventoryFailure, SupervisorFailure;
    private static string PhaseLabel(string phase) => LiveFormat.PhaseLabel(phase);
    private ObservedResource[] rows = [];
    private ObservedCallGroup[] callGroups = [];
    private ObservedResource[] Rows
    {
        get => rows;
        set { rows = value; callGroups = ObservedCallGroup.Create(value); }
    }
    private OperationsConnection? Connection;
    private AuthorizedObservation Observation = new();
    private int selectionVersion;
    private ObservedResource? Pending;
    private TelephonyMonitorActionMode Mode;
    private ElementReference Confirmation;
    private readonly CancellationTokenSource lifetime = new();
    private Task? loop;
    private DateTimeOffset AuthorizationChecked;
    private const int PageSize = 30;
    private int Page;
    private (string Key, string Label)[] Tabs => [("board", Text["Operation board"]), ("extensions", Text["Extensions"]), ("calls", Text["Calls"]), ("channels", Text["Channels"]), ("trunks", Text["Trunks"]), ("queues", Text["Call queues"]), ("settings", Text["Configure board"]), ("events", Text["Events"])];
    private ObservedCallGroup[] CallGroups => callGroups;
    private ObservedCallGroup[] VisibleGroups => ObservedCallGroup.Filter(CallGroups, MatchesChannel);
    private bool Connected => Demo || Connection?.Connected == true;
    private DateTimeOffset? Since => Demo ? DateTimeOffset.UtcNow.AddMinutes(-8) : Connection?.ConnectedAt;
    private DateTimeOffset? LastEvent => Demo ? DateTimeOffset.UtcNow : Connection?.Projection.LastEvent;
    private bool Overflow => Connection?.Projection.Overflow == true;
    private static string Display(string? value) => LiveFormat.Display(value);
    private bool MatchText(string text) => string.IsNullOrWhiteSpace(Filter) || text.Contains(Filter, StringComparison.OrdinalIgnoreCase);
    private bool MatchNode(ObservedResource row) => Node == "all" || row.Node == Node;
    private bool MatchesCard(EventsPanelCardInfo card)
    {
        if (card.Kind != TabKind(Tab)) return false;
        if ((Node != "all" || StatusFilter != "all") && !Related(card).Any(MatchStatus)) return false;
        if (string.IsNullOrWhiteSpace(Filter)) return true;
        var company = Company(Observation.CardContexts.GetValueOrDefault(card));
        return MatchText(company + " " + card.Label + " " + string.Join(" ", card.Channels))
            || card.Kind == EventsPanelCardKind.PEER && Related(card).Any(r => r.Kind == "peer" && MatchText(r.Key));
    }
    private EventsPanelCardInfo[] VisibleCards => Cards.Where(MatchesCard).OrderBy(c => c.Order).ThenBy(c => c.Label).ToArray();
    private bool MatchesChannel(ObservedResource r) => MatchNode(r) && MatchStatus(r) && MatchText(r.Key + " " + r.Caller + " " + r.Destination + " " + r.Account + " " + LabelFor(r) + " " + r.Details.GetValueOrDefault("linkedid"));
    private ObservedResource[] VisibleChannels => Rows.Where(r => r.Kind == "call" && MatchesChannel(r)).OrderByDescending(r => r.FirstSeen).ToArray();
    private bool MatchStatus(ObservedResource row) => StatusFilter switch { "all" => true, "online" or "offline" => row.Peer?.Reachability == StatusFilter, "registered" or "unregistered" => row.Peer?.Registration == StatusFilter, "unqualified" => row.Peer is { Registration: "registered", Reachability: not ("online" or "offline") }, "unknown" => row.Kind == "peer" && (row.Peer is null || row.Peer.Registration == "unknown"), "busy" => row.Kind == "call" || row.Peer?.DeviceLabel is "Em uso" or "Ocupado" or "Tocando" or "Tocando em uso", _ => false };
    private string CardKey(EventsPanelCardInfo card) => Observation.CardContexts.GetValueOrDefault(card) + "|" + card.Kind + "|" + card.Label + "|" + string.Join(";", card.Channels);
    private string Timestamp(DateTimeOffset? value) => Format.Timestamp(value);
    private ObservedResource[] VisibleEvents => Observation.Rows.Where(r => MatchNode(r) && MatchStatus(r) && MatchText(r.Key + " " + r.Caller + " " + r.State)).OrderByDescending(r => r.Updated).ToArray();
    private int TotalVisible => Tab == "events" ? VisibleEvents.Length : Tab == "calls" ? VisibleGroups.Length : Tab == "channels" ? VisibleChannels.Length : VisibleCards.Length;
    private int Pages => Math.Max(1, (TotalVisible + PageSize - 1) / PageSize);
    private ObservedResource[] Related(EventsPanelCardInfo card) => Observation.ByCard.TryGetValue(card, out var values) ? values.Where(MatchNode).ToArray() : [];
    private string LabelFor(ObservedResource row) => Observation.Labels.GetValueOrDefault(row.Id, row.Key);
    private int Count(string tab) => tab == "events" ? VisibleEvents.Length : tab == "settings" ? BoardConfiguration.Rules.Length : tab == "board" ? VisibleTiles.Length : tab == "calls" ? VisibleGroups.Count(g => g.Correlated) : tab == "channels" ? VisibleChannels.Length : Cards.Count(c => c.Kind == TabKind(tab));
    private static EventsPanelCardKind TabKind(string tab) => tab switch { "trunks" => EventsPanelCardKind.TRUNK, "queues" => EventsPanelCardKind.QUEUE, _ => EventsPanelCardKind.PEER };
    private string KindLabel(EventsPanelCardKind kind) => Format.KindLabel(kind);
    private static string Duration(DateTimeOffset from) => LiveFormat.Duration(from);
    private string ResourceSummary(ObservedResource[] related)
    {
        if (related.Length == 0) return Text["No observed state"];
        if (Tab == "queues") return Text.Format("Waiting: {0} · Agents: {1} (observed)", related.Count(r => r.Kind == "waiting"), related.Count(r => r.Kind == "agent"));
        var peer = related.Where(r => r.Kind == "peer").OrderByDescending(r => r.Updated).FirstOrDefault();
        var calls = related.Count(r => r.Kind == "call");
        return (peer is null ? Text["Registration not reported"] + " · " : peer.Node + ": " + Text.Observed(peer.Peer?.RegistrationLabel ?? Text["Registration not reported"]) + " · " + ResourceState(peer) + " · ") + Text.Format("Observed channels: {0}", calls);
    }
    private string DetailValue(string value) => Format.DetailValue(value);
    private string ResourceState(ObservedResource row) => Format.ResourceState(row);
    private string State(string value) => Format.State(value);
    private string DetailLabel(string key) => Format.DetailLabel(key);
    protected override async Task OnAfterRenderAsync(bool first)
    {
        FlushUrl();
        if (FocusConfirmation) { FocusConfirmation = false; await Confirmation.FocusAsync(); }
        if (Fill != fitted) { fitted = Fill; await JS.InvokeVoidAsync(fitted ? "telephonyPanel.fitBoard" : "telephonyPanel.stopFitBoard"); }
        if (!first) return;
        Navigation.LocationChanged += LocationChanged;
        var initial = BoardViewQuery.Parse(Navigation.Uri);
        var embeddedContext = BoardPage ? HermesBoard.Context(Navigation.Uri) : null;
        var initialContext = embeddedContext ?? (Demo ? initial.ContextId : await Access.InitialContext(initial.ContextId, lifetime.Token));
        await SelectClient(initialContext, initialContext?.ToString("N") ?? Text["Entire exchange"], false,
            embeddedContext.HasValue ? null : initial.RepresentativeId, initialLoad: true);
        await ApplyUrl(false);
        UrlReady = true;
        WriteUrl(true);
        await ReadBoardConfiguration();
        StateHasChanged();
        loop = Poll();
        await Task.CompletedTask;
    }
    private async Task Search()
    {
        Busy = true; SearchError = null; Clients = []; Searched = false;
        try
        {
            if (Guid.TryParse(SearchText, out var id) && id != Guid.Empty) { await SelectClient(id, SearchText); return; }
            Clients = Demo ? [(Guid.Parse("11111111-1111-7111-8111-111111111111"), "Cliente demonstração")] : await Access.Search(SearchText, lifetime.Token);
            Searched = true;
        }
        catch (Exception e) { SearchFailure = Diagnostics.Report(e, "company-search"); SearchError = ErrorText(e); }
        finally { Busy = false; }
    }
    private async Task SelectClient(Guid? id, string title, bool writeUrl = true, Guid? representative = null, bool initialLoad = false)
    {
        if (ActionBusy || InventoryBusy) return;
        var version = ++selectionVersion;
        inventoryTiles = null; ConfirmClearInventory = false; InventoryMessage = null; InventoryError = null;
        DeniedContext = null;
        RepresentativeId = representative; Portfolio = null; OwnRepresentative = null; ContactTile = null;
        RepresentativeResults = []; RepresentativeSearched = false; demoTiles = []; Page = 0;
        QueueLoading = true;
        Busy = true; Error = null; Failure = null; SupervisorFailure = null; QueueSamples = []; QueueError = null; InboundError = null; ObservationError = null; SearchError = null; Pending = null; HangupPending = null; ActionMessage = null; Rows = []; Cards = []; PortalCards = []; Supervisor = null; Clients = []; Searched = false;
        Context = id; ClientName = title; SelectedTileId = null; BoardAction = null;
        Observation = new(); Connection = null;
        if (writeUrl) WriteUrl();
        if (!id.HasValue && !representative.HasValue && Tab == "trunks") Tab = "extensions";
        StateHasChanged();
        try
        {
            if (Demo)
            {
                Permissions = CustomerAccessPreview.Read(Navigation.Uri);
                if (!Permissions.GlobalPanel && Permissions.PanelContexts.Count > 1) OwnRepresentative = CustomerAccessPreview.First;
                if (representative.HasValue) { LoadPortfolioPreview(representative.Value); return; }
                Context = Permissions.SelectContext(id);
                if (Permissions.SingleContext.HasValue) { ClientName = Context!.Value.ToString("D"); WriteUrl(); }
                if (!Permissions.Manager && Tab == "settings") Tab = "board";
                LoadDemo(); return;
            }
            var permissions = await Access.Permissions(lifetime.Token);
            if (version != selectionVersion) return;
            var own = await Access.OwnRepresentative(permissions, lifetime.Token);
            if (version != selectionVersion) return;
            Permissions = permissions;
            OwnRepresentative = own;
            if (initialLoad && !id.HasValue) RepresentativeId ??= own;
            if (RepresentativeId is { } selectedRepresentative)
            {
                var portfolio = await Access.Portfolio(selectedRepresentative, null, lifetime.Token);
                if (version != selectionVersion) return;
                Portfolio = portfolio;
                StateHasChanged();
                var catalogues = await Access.PortfolioCatalogues(portfolio.Companies.Keys, lifetime.Token);
                if (version != selectionVersion) return;
                Observation = AuthorizedObservation.ForPortfolio(catalogues, [], permissions);
                Cards = Observation.Cards;
                StateHasChanged();
            }
            else id = Permissions.SelectContext(id);
            Context = id;
            if (Permissions.SingleContext.HasValue) { ClientName = id!.Value.ToString("D"); WriteUrl(); }
            if (!Permissions.Manager && Tab == "settings") Tab = "board";
            var cards = id.HasValue ? await Access.Cards(id, lifetime.Token) : [];
            if (version != selectionVersion) return;
            PortalCards = cards; if (!RepresentativeId.HasValue) Cards = cards;
            AuthorizationChecked = DateTimeOffset.UtcNow;
            if (id is { } selected)
            {
                Observation = AuthorizedObservation.ForCustomer(cards, [], Permissions, selected);
                StateHasChanged();
            }
            try
            {
                var supervisor = Permissions.Manager || Permissions.MonitorContexts.Count > 0 ? await Access.Supervisor(lifetime.Token) : null;
                if (version != selectionVersion) return;
                Supervisor = supervisor;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            { SupervisorFailure = Diagnostics.Report(e, "supervisor-extension-read"); }
            if (version == selectionVersion) await RefreshObservation(version);
        }
        catch (Exception e)
        {
            if (version == selectionVersion)
            {
                // Read the permissions before they are cleared: a valid session asking for a foreign company.
                var granted = Permissions;
                ClearAuthorizedState(); Failure = Diagnostics.Report(e, "live-observation"); Error = ErrorText(e);
                if (e is UnauthorizedAccessException && id is { } requested && requested != Guid.Empty && granted.PanelAllowed && !granted.CanRead(requested))
                { DeniedContext = requested; DeniedGrants = granted; }
            }
        }
        finally { if (version == selectionVersion) Busy = QueueLoading = false; }
    }
    private Task Reload() => SelectClient(Context, ClientName, representative: RepresentativeId);
    private Task ClearCompany() { SearchText = ""; return SelectClient(null, Text["Entire exchange"]); }
    private async Task Poll()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        try
        {
            while (await timer.WaitForNextTickAsync(lifetime.Token)) await InvokeAsync(async () =>
            {
                if (Busy || Demo || Error is not null) return;
                var version = selectionVersion;
                try
                {
                    var context = Context;
                    if (context.HasValue && DateTimeOffset.UtcNow - AuthorizationChecked > TimeSpan.FromSeconds(60))
                    {
                        var cards = await Access.Cards(context, lifetime.Token);
                        if (version != selectionVersion) return;
                        PortalCards = cards; Cards = cards;
                        AuthorizationChecked = DateTimeOffset.UtcNow;
                    }
                    await RefreshObservation(version);
                    await ReadBoardConfiguration();
                }
                catch (Exception e) { if (version == selectionVersion) { ClearAuthorizedState(); Failure = Diagnostics.Report(e, "live-observation"); Error = ErrorText(e); } }
                if (!Fill) Page = Math.Min(Page, Pages - 1); StateHasChanged();
            });
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
    }
    /// <summary>Opens the Hermes chat with what support needs to unblock supervision of this channel.</summary>
    private Task OpenSupport((ObservedResource Channel, string Reason) blocked) => OpenSupport(
        blocked.Reason.StartsWith("Your account", StringComparison.Ordinal) ? "monitor-missing" : "preferred-extension-missing",
        TargetContext(blocked.Channel), $"{blocked.Channel.Node} {BoardRuleEngine.EndpointKey(blocked.Channel.Key, true)}");

    /// <summary>Supervision dialog on the board: the only permission block there is the missing preferred extension.</summary>
    private Task OpenContextSupport() => DeniedContext is { } denied
        ? OpenSupport("context-not-authorized", denied, "contextid=" + denied.ToString("N")) : Task.CompletedTask;
    private bool ReauthenticationSuggested => !DeniedContext.HasValue && Failure?.Category == nameof(UnauthorizedAccessException);
    private string SignInUrl => new Uri(new Uri(Navigation.BaseUri), "login") + "?returnUrl="
        + Uri.EscapeDataString(new Uri(Navigation.Uri).PathAndQuery);
    private string OwnContextsUrl => Navigation.GetUriWithQueryParameters(Navigation.BaseUri, new Dictionary<string, object?> { ["preview"] = Demo ? "true" : null, ["previewaccess"] = Demo ? Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(Navigation.Uri).Query).GetValueOrDefault("previewaccess").ToString() is { Length: > 0 } access ? access : null : null, ["tab"] = BoardPage ? null : (Tab == "board" ? null : Tab) });
    private Task OpenBoardSupport(OperatorTile tile) => OpenSupport("preferred-extension-missing",
        Context ?? tile.ContextId ?? (Guid.TryParse(tile.Rows.FirstOrDefault()?.Account, out var id) ? id : Guid.Empty), $"{tile.Node} {tile.Title}");

    private async Task OpenSupport(string reason, Guid context, string resource)
    {
        var user = (await Authentication.GetAuthenticationStateAsync()).User;
        var contextId = context == Guid.Empty ? "unknown" : context.ToString("N");
        var missing = new List<string>();
        if (reason == "context-not-authorized") missing.Add("telephony.panel:" + contextId);
        if (reason == "monitor-missing" && !Permissions.CanRead(context)) missing.Add("telephony.panel:" + contextId);
        if (reason == "monitor-missing" && !Permissions.CanMonitor(context)) missing.Add("telephony.monitor:" + contextId);
        var request = new SupportRequest(reason, user.FindFirst("sub")?.Value ?? "", SupportChat.DisplayName(user), user.FindFirst("email")?.Value ?? "",
            Context.HasValue && ClientName.Length > 0 && !Guid.TryParse(ClientName, out _) ? $"{contextId} ({ClientName})" : contextId,
            SupportChat.Describe(reason == "context-not-authorized" ? DeniedGrants : Permissions),
            reason is "monitor-missing" or "context-not-authorized" ? string.Join(", ", missing) : "Register the user's preferred supervision extension in the portal",
            SupportChat.Reference(new Uri(Navigation.Uri).AbsolutePath) + " · " + resource);
        if (!await JS.InvokeAsync<bool>("telephonyPanel.openSupport", Support.Payload(request, Text.Language, Dark)))
            Toast.Add(Text["The support chat could not be opened. Sign in again to refresh your request, or contact support on WhatsApp."], SUITone.Warning, 10000);
    }
    private Guid TargetContext(ObservedResource row) => Context ?? (Guid.TryParse(row.Account, out var id) ? id : Guid.Empty);
    private void ClearAuthorizedState()
    {
        inventoryTiles = null; Rows = []; Cards = []; PortalCards = []; Observation = new(); QueueSamples = []; InboundError = null; ObservationError = null;
        Pending = null; HangupPending = null; BoardAction = null; SelectedTileId = null; Connection = null; Supervisor = null;
        Portfolio = null; OwnRepresentative = null; ContactTile = null; RepresentativeResults = []; demoTiles = [];
        Permissions = CurrentAuthorization.None; BoardConfiguration = new(); SettingsOpened = false;
    }
    private bool CanSuperviseTile(OperatorTile tile) => (Demo && Permissions.Manager) || tile.Rows.Any(row =>
        Permissions.CanRead(TargetContext(row)) && Permissions.CanMonitor(TargetContext(row)));
    // Continuous (prefix) supervision follows future calls, so it is offered only where an exclusive
    // prefix exists: a configured rule or the card's own endpoint. Trunks and queues carry several
    // companies' calls and never qualify; their current call stays available as a single channel.
    private bool CanSuperviseContinuously(OperatorTile tile) => Demo && Permissions.Manager
        || PrefixPolicy.For(tile, Context).Length > 0
        || EndpointSupervisionTarget.For(tile, Context, Connected, DateTimeOffset.UtcNow).Length > 0
        || SharedSupervisionPrefix.TargetsFor(tile, Permissions.Manager, Connected).Length > 0;
    private BoardSupervisionAction? BoardAction;
    private bool DemoEndpointResolution => Demo && Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(Navigation.Uri).Query)
        .TryGetValue("supervisionpreview", out var scenario) && scenario == "idle";
    private void PrepareBoardSupervision(BoardSupervisionAction action)
    { CloseTile(); Pending = null; HangupPending = null; BoardAction = action; }
    private string? SupervisionBlockReason(ObservedResource row)
    {
        if (ActionBusy) return "A supervision request is already in progress.";
        if (!Supervisor.HasValue) return SupervisorFailure is not null
            ? "Could not load your supervision extension. Reconnect and refresh to try again."
            : "Set your preferred extension in the portal to enable supervision.";
        if (Demo && !DiagnosticPreview) return null;
        var reason = MonitorActionGuard.BlockReason(row, TargetContext(row), Connected, DateTimeOffset.UtcNow);
        if (reason is not null) return reason;
        return Permissions.CanRead(TargetContext(row)) && Permissions.CanMonitor(TargetContext(row)) ? null
            : "Your account does not have supervision permission for this company.";
    }
    private void Prepare(ObservedResource row, TelephonyMonitorActionMode mode)
    {
        HangupPending = null; Pending = row; Mode = mode; ActionMessage = null; FocusConfirmation = true;
    }
    private void CancelAction() { Pending = null; HangupPending = null; }
    private async Task Confirm()
    {
        if (ActionBusy || Pending is null) return;
        ActionBusy = true; ActionMessage = null; ActionFailure = null;
        var target = Pending; Pending = null; HangupPending = null;
        try
        {
            if (Demo) { ActionMessage = Text["Demonstration: confirmation validated. No call was sent."]; Toast.Add(ActionMessage, SUITone.Info, 8000); return; }
            await Access.Monitor(TargetContext(target), target.Id, Mode, lifetime.Token);
            ActionMessage = Text["Request accepted by the exchange. Answer your extension. This does not confirm audio is connected yet."];
            Toast.Add(ActionMessage, SUITone.Success, 10000);
        }
        catch (Exception e)
        {
            ActionFailure = Diagnostics.Report(e, "channel-supervision");
            ActionMessage = Text[PanelDiagnostics.SupervisionMessage(e)] + Text[" No automatic retry. If the response was lost, check your extension before retrying."];
            Toast.Add(ActionMessage, SUITone.Warning, 12000);
        }
        finally { ActionBusy = false; }
    }
    private string ErrorText(Exception e) => Text[PanelDiagnostics.UserMessage(e)];
    private void SetFilter(string? value) { Filter = value ?? ""; Page = 0; WriteUrl(true); }
    private void SetNode(string value) { Node = value; Page = 0; WriteUrl(); }
    private void SetStatus(string value) { StatusFilter = value; Page = 0; Pending = null; HangupPending = null; WriteUrl(); }
    private void SetTab(string value) { Tab = value; Page = 0; Pending = null; HangupPending = null; SettingsOpened |= value == "settings"; WriteUrl(); }
    private void Previous() { Page = Math.Max(0, Page - 1); WriteUrl(); }
    private void Next() { Page = Math.Min(Pages - 1, Page + 1); WriteUrl(); }
    private bool DemoQueueCoverageIncomplete;
    private void LoadDemo()
    {
        Cards = [new() { Label = "Hugo · atendimento", Kind = EventsPanelCardKind.PEER, Channels = ["PJSIP/6007"] }, new() { Label = "Recepção", Kind = EventsPanelCardKind.PEER, Channels = ["PJSIP/1001"] }, new() { Label = "Comercial", Kind = EventsPanelCardKind.PEER, Channels = ["PJSIP/1002"] }, new() { Label = "Operadora · saída", Kind = EventsPanelCardKind.TRUNK, Channels = ["PJSIP/trunk-demo"] }, new() { Label = "Atendimento geral", Kind = EventsPanelCardKind.QUEUE, Channels = ["fila-demo"] }];
        Cards[0].Channels.Add("^PJSIP/22222222222272228222222222222222");
        var now = DateTimeOffset.UtcNow;
        var tenant = Guid.Parse("11111111-1111-7111-8111-111111111111");
        Rows = [new("demo-call", "eveo-voip", "call", "PJSIP/6007-000000ab", "Up", "Cliente demonstração", "6007", tenant.ToString("N"), now.AddMinutes(-3), now, new Dictionary<string,string> { ["linkedid"] = "demo-linked-1" }),
            new("demo-local-1", "eveo-voip", "call", "Local/6007@from-queue-0001;1", "Down", "Cliente demonstração", "6007", tenant.ToString("N"), now.AddMinutes(-3), now, new Dictionary<string,string> { ["linkedid"] = "demo-linked-1" }),
            new("demo-local-2", "eveo-voip", "call", "Local/6007@from-queue-0001;2", "Ring", "Cliente demonstração", "6007", tenant.ToString("N"), now.AddMinutes(-3), now, new Dictionary<string,string> { ["linkedid"] = "demo-linked-1" }),
            new("demo-uncorrelated", "google-voip", "call", "SIP/exemplo-sem-correlacao-000000cd", "Down", "Origem não informada", "", null, now.AddMinutes(-1), now, new Dictionary<string,string>()),
            new("demo-peer", "apoint-voip", "peer", "PJSIP/1001", "Registered", "", "", null, now, now, new Dictionary<string,string>()) { Peer = new() { Registration = "registered", RegistrationObservedAt = now, LastRegisteredObservedAt = now, LastEventType = "PeerStatusEvent" } },
            new("demo-trunk", "google-voip", "peer", "PJSIP/trunk-demo", "Reachable", "", "", null, now, now, new Dictionary<string,string>()) { Peer = new() { Reachability = "online", ReachabilityObservedAt = now, LastEventType = "ContactStatusEvent", LastReachabilityIsContact = true } },
            new("demo-agent", "eveo-voip", "agent", "fila-demo/PJSIP/6007", Text["In conversation"], "", "", null, now, now, new Dictionary<string,string> { ["queue"] = "fila-demo", ["paused"] = "false", ["membername"] = "Hugo" }),
            new("demo-wait", "eveo-voip", "waiting", "PJSIP/6007-000000ab", "waiting", "Cliente demonstração", "", tenant.ToString("N"), now.AddSeconds(-43), now, new Dictionary<string,string> { ["queue"] = "fila-demo", ["linkedid"] = "demo-linked-1" }),
            new("demo-hugo", "eveo-voip", "peer", "PJSIP/6007", "Reachable", "", "", null, now.AddMinutes(-8), now, new Dictionary<string,string>()) { Peer = new() { Registration = "registered", Reachability = "online", Device = "2", RegistrationObservedAt = now.AddMinutes(-7), LastRegisteredObservedAt = now.AddMinutes(-7), ReachabilityObservedAt = now, DeviceObservedAt = now, RoundTripMilliseconds = 12.5m, LastEventType = "ContactStatusEvent", LastReachabilityIsContact = true } },
            new("demo-other", "google-voip", "peer", "PJSIP/2003", "Unregistered", "", "", null, now, now, new Dictionary<string,string>()) { Peer = new() { Registration = "unregistered", Reachability = "offline", RegistrationObservedAt = now, LastRegisteredObservedAt = now.AddMinutes(-6), ReachabilityObservedAt = now, LastEventType = "PeerStatusEvent" } }];
        var demoQuery = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(Navigation.Uri).Query);
        // Development-only state fixture; the production path never calls LoadDemo.
        if (demoQuery.TryGetValue("callmotionpreview", out var motionState))
        {
            var state = motionState.ToString() switch { "dialing" => "Ring", "ringing" => "Ringing", "answered" => "Up", "idle" => null, _ => "Up" };
            // Keep a trunk in the same state to prove that only extensions animate.
            if (state is not null)
                Rows = Rows.Append(new ObservedResource("demo-trunk-call", "google-voip", "call", "PJSIP/trunk-demo-000000aa", state,
                    "", "", tenant.ToString("N"), now, now, new Dictionary<string, string>())).ToArray();
            Rows = Rows.Where(row => row.Id != "demo-call" || state is not null)
                .Select(row => row.Id == "demo-call" ? row with { State = state! } : row).ToArray();
        }
        if (demoQuery.TryGetValue("ringbackpreview", out var ringbackState))
        {
            // Card patterns are regular expressions. Do not match the originating PJSIP/6007 leg.
            Cards = Cards.Append(new EventsPanelCardInfo { Label = "6007 · destino", Kind = EventsPanelCardKind.PEER, Channels = ["^SIP/6007"] }).ToArray();
            Rows = Rows.Select(row => row.Id == "demo-call" ? row with { State = ringbackState == "answered" ? "Up" : "Ring" } : row).ToArray();
            if (ringbackState != "removed")
                Rows = Rows.Append(new ObservedResource("demo-ringback-destination", "eveo-voip", "call", "SIP/6007-000000aa",
                    ringbackState == "ringing" ? "Ringing" : ringbackState == "answered" ? "Up" : "Down",
                    "Cliente demonstração", "6007", tenant.ToString("N"), now, now,
                    new Dictionary<string, string> { ["linkedid"] = "demo-linked-1" })).ToArray();
        }
        if (demoQuery.TryGetValue("dialfailurepreview", out var failureState))
        {
            Rows = Rows.Where(row => row.Id != "demo-call" || failureState == "new-attempt")
                .Select(row => row.Id == "demo-hugo" ? row with { Peer = row.Peer! with { Device = "1" } } : row).ToArray();
            if (failureState != "normal")
            {
                var occurred = failureState == "expired" ? now.AddSeconds(-11) : now;
                Rows = Rows.Append(new ObservedResource("demo-failure", "eveo-voip", "call-result", "PJSIP/6007",
                    failureState == "no-route" ? "3" : failureState == "immediate" ? "attempt-ended" : "28", null,
                    failureState == "missing-data" ? "" : "001234", tenant.ToString("N"), occurred, occurred,
                    failureState == "missing-data" ? new Dictionary<string, string>()
                        : new Dictionary<string, string> { ["cause"] = failureState == "immediate" ? "16" : failureState == "no-route" ? "3" : "28" })).ToArray();
            }
        }
        if (demoQuery.TryGetValue("presencepreview", out var presenceValue) && presenceValue.ToString() is { } presenceState)
            Rows = Rows.Where(row => row.Id != "demo-call" && !(row.Kind == "call" && RecentDialFailure.Endpoint(row.Key) == "PJSIP/6007")).Append(
                new ObservedResource("demo-presence", "eveo-voip", ExtensionPresenceState.Kind, "6007", presenceState == "busy" ? "away" : presenceState, null, null, null,
                    now.AddMinutes(-5), now.AddMinutes(-5), presenceState is "away" or "busy"
                        ? new Dictionary<string, string> { ["message"] = "Almoço, volto 14h", ["subtype"] = presenceState == "busy" ? "busy" : "" }
                        : new Dictionary<string, string>())).ToArray();
        if (demoQuery.TryGetValue("refusalpreview", out var refusalLevel) && refusalLevel == "confirmed")
            Rows = Rows.Append(new ObservedResource("demo-dnd", "eveo-voip", ConfirmedDoNotDisturb.Kind, "6007", "on", null, null, null,
                now.AddMinutes(-30), now.AddMinutes(-30), new Dictionary<string, string> { ["source"] = "devstate" })).ToArray();
        if (demoQuery.ContainsKey("refusalpreview"))
        {
            // Extension refusing calls while free (Do not disturb on the phone).
            Rows = Rows.Where(row => row.Id != "demo-call" && !(row.Kind == "call" && RecentDialFailure.Endpoint(row.Key) == "PJSIP/6007")).Append(
                new ObservedResource("demo-refusal", "eveo-voip", RecentCallRefusal.Kind, "PJSIP/6007", RecentCallRefusal.State, null, null,
                    tenant.ToString("N"), now.AddMinutes(-3), now.AddSeconds(-4),
                    new Dictionary<string, string> { ["cause"] = "17", ["count"] = "42" })).ToArray();
        }
        if (demoQuery.ContainsKey("numberpreview"))
            Rows = Rows.Select(row => row.Kind is "call" or "waiting"
                ? row with { Caller = demoQuery["numberpreview"] == "e164" ? "552140627711" : "5508000000697", Destination = demoQuery["numberpreview"] == "e164" ? "5511999999999" : "+5508000000697" } : row).ToArray();
        if (demoQuery.TryGetValue("supervisionpreview", out var supervisionScenario) && supervisionScenario == "multiple")
            Rows = Rows.Append(Rows[0] with { Id = "demo-second-call", Key = "PJSIP/6007-000000ef" }).ToArray();
        if (DemoEndpointResolution) Rows = Rows.Where(row => row.Kind is not ("call" or "waiting")).ToArray();
        Cards = Cards.Concat(new EventsPanelCardInfo[] {
            new() { Label = "DID · 551140001234 · Recepção", Kind = EventsPanelCardKind.TRUNK, Channels = [$"entry:did:{tenant:N}:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa:configured"] },
            new() { Label = "DID · 551140005678 · Linha antiga", Kind = EventsPanelCardKind.TRUNK, Channels = [$"entry:did:{tenant:N}:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb:expired"] },
            new() { Label = "WhatsApp · +5511999991234 · Comercial", Kind = EventsPanelCardKind.TRUNK, Channels = [$"entry:whatsapp:{tenant:N}:{new string('c', 64)}:disabled"] }
        }).ToArray();
        if (Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(Navigation.Uri).Query).ContainsKey("queueidentitypreview"))
        {
            var legacyCard = Cards.Single(c => c.Kind == EventsPanelCardKind.QUEUE);
            legacyCard.Label = "0000006500"; legacyCard.Channels = ["0000006500"];
            Rows = Rows.Select(row => row.Details.GetValueOrDefault("queue") == "fila-demo"
                ? row with { Details = new Dictionary<string, string>(row.Details) { ["queue"] = "0000006500" } } : row).ToArray();
        }
        if (demoQuery.ContainsKey("contactlimitpreview"))
        {
            var expiry = now.AddMinutes(5);
            EndpointRegistration[] registrations =
            [
                new(tenant, Guid.Parse("33333333-3333-7333-8333-333333333333"), "6001", "6001 · Recepção", "eveo-alpha", now, expiry, null, null) { Capacity = new(5, 5, expiry) },
                new(tenant, Guid.Parse("44444444-4444-7444-8444-444444444444"), "6002", "6002 · Comercial", "eveo-alpha", now, expiry, null, null) { Capacity = new(4, 5, expiry) },
                new(tenant, Guid.Parse("55555555-5555-7555-8555-555555555555"), "6003", "6003 · Atendimento", "eveo", now, expiry, null, null) { Capacity = new(1, 1, expiry, ReplacesExisting: true), WebRtc = true }
            ];
            Cards = EndpointRegistration.Attach(Cards, registrations);
            Rows = EndpointRegistration.Merge(Rows, registrations, now);
        }
        var demoObservation = AuthorizedObservation.Create(Cards, Rows, tenant);
        demoTiles = OperatorTile.Create(Cards, demoObservation.ByCard);
        // Dense operator-board fixture only: never mixed into production observations
        // or the call/channel counting fixture above.
        demoTiles = demoTiles.Concat(Enumerable.Range(1, 72).Select(i =>
        {
            var node = i % 3 == 0 ? "google-voip" : i % 3 == 1 ? "eveo-voip" : "apoint-voip";
            var number = (6100 + i).ToString();
            var resource = new ObservedResource("board-demo-" + i, node, "peer", "PJSIP/" + number,
                "unknown", "", "", null, now, now, new Dictionary<string, string>())
            { Peer = new PeerEvidence { Registration = i % 9 == 0 ? "unregistered" : i % 5 == 0 ? "unknown" : "registered",
                Reachability = i % 9 == 0 ? "offline" : i % 5 == 0 ? "unknown" : "online",
                Device = i % 11 == 0 ? "6" : i % 7 == 0 ? "2" : "unknown",
                RegistrationObservedAt = now, ReachabilityObservedAt = now } };
            return new OperatorTile(resource.Id, $"{number} · {new[] { "Atendimento", "Comercial", "Suporte", "Recepção" }[i % 4]}", node, EventsPanelCardKind.PEER, [resource]);
        })).ToArray();
        Supervisor = (Guid.Parse("22222222-2222-7222-8222-222222222222"), "Hugo · demonstração");
        Observation = Context is { } context ? AuthorizedObservation.Create(Cards, Rows, context) : AuthorizedObservation.ForManager(Rows);
        if (!Context.HasValue) Cards = Observation.Cards;
        Rows = Observation.Rows;
        if (DiagnosticPreview)
        {
            var seed = Rows.First(r => r.Kind == "call");
            Rows = [seed, seed with { Id = "missing-context", Account = null },
                seed with { Id = "local-channel", Key = "Local/6007@demo-000000ab;1" },
                // Answered 20 minutes ago with no further events: must stay supervisable.
                seed with { Id = "answered-channel", Key = "PJSIP/6008-000000ac", Updated = now.AddMinutes(-20) }];
            Error = Text["Could not query the telephony service. Try refreshing; if it persists, check the connection and permissions."];
            Failure = new("demo-error-reference", now, "FileNotFoundException");
            QueueError = Text["Some QUEUE sources are unavailable. Queue activity is shown only with current controller data."];
            var scope = Guid.Parse("11111111-1111-7111-8111-111111111111");
            QueueSamples = [new("google-voip", scope, new(scope.ToString("N"), Guid.NewGuid().ToString("N"), default, false, false, []), true),
                new("eveo-voip", scope, new(scope.ToString("N"), Guid.NewGuid().ToString("N"), now, true, false, []), true)];
        }
        if (demoQuery.GetValueOrDefault("sessionpreview") == "expired")
        {
            ClearAuthorizedState();
            Error = ErrorText(new UnauthorizedAccessException());
            Failure = new("demo-session-expired", now, nameof(UnauthorizedAccessException));
        }
        LoadQueueDemo();
        if (demoQuery.ContainsKey("trunkpreview") && (Context is null || Context == tenant))
        {
            var replicas=new[] {"google-voip","eveo-voip","apoint-voip"}.Select((node,index)=> {
                var row=new ObservedResource(node+"|trunk-demo-call",node,"call","SIP/provider-000000ef","Up","600"+index,"700"+index,
                    tenant.ToString("N"),now.AddSeconds(-40),now,new Dictionary<string,string>{["uniqueid"]="1234567890."+(100+index),["linkedid"]="trunk-demo-"+node});
                return new OperatorTile("trunk-demo|"+node,"Fornecedor demonstração",node,EventsPanelCardKind.TRUNK,[row]){Keys=["SIP/provider"]};
            }).ToArray();
            demoTiles=demoTiles.Concat(replicas).ToArray();Rows=Rows.Concat(replicas.SelectMany(t=>t.Rows)).ToArray();
        }
        Rows=Rows.Select((r,index)=>r.Kind=="call" && string.IsNullOrWhiteSpace(r.Details.GetValueOrDefault("uniqueid"))
            ? r with {Details=new Dictionary<string,string>(r.Details){["uniqueid"]="1234567890."+index}} : r).ToArray();
        DemoQueueCoverageIncomplete = demoQuery.GetValueOrDefault("queuesummarypreview") == "partial";
        if (DemoQueueCoverageIncomplete && demoTiles.FirstOrDefault(t => t.Queue is not null) is { } nativeQueue)
        {
            var replicaRows = nativeQueue.Rows.Select(r => r with {
                Id = r.Id + "-replica", Node = "apoint-voip",
                Caller = r.Kind == "waiting" ? "6008" : r.Caller,
                Key = r.Kind == "waiting" ? "SIP/0000006008-000000ee" : r.Key,
                Details = r.Kind == "waiting" ? new Dictionary<string, string>(r.Details) {
                    ["uniqueid"] = "queue-demo-replica", ["linkedid"] = "queue-demo-replica"
                } : r.Details
            }).ToArray();
            Rows = Rows.Concat(Rows.Where(r => r.Kind == "call" && r.Node == nativeQueue.Node
                && r.Details.GetValueOrDefault("uniqueid") == "queue-demo-1").Select(r => r with {
                    Id = r.Id + "-replica", Node = "apoint-voip", Caller = "6008", Key = "SIP/0000006008-000000ee",
                    Details = new Dictionary<string,string>(r.Details) { ["uniqueid"] = "queue-demo-replica", ["linkedid"] = "queue-demo-replica" }
                })).ToArray();
            demoTiles = demoTiles.Concat(new[] {
                nativeQueue with { Id = nativeQueue.Id + "-replica", Node = "apoint-voip", Rows = replicaRows },
                new OperatorTile("historical-queue", "0000006500", "google-voip", EventsPanelCardKind.QUEUE, [])
                    { Keys = ["0000006500"], LastSeen = now.AddDays(-1) }
            }).ToArray();
        }
    }
    private void LoadQueueDemo()
    {
        // Development-only fixture: exercise the real merge, filters and renderer without PBX access.
        if (!Demo) return;
        var values = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(Navigation.Uri).Query);
        if (!values.TryGetValue("acdpreview", out var scenario)) return;
        var now = DateTimeOffset.UtcNow;
        var tenant = Guid.Parse("11111111-1111-7111-8111-111111111111");
        var queueId = "11111111111171118111111111116599";
        var channel = new ObservedResource("queue-demo-call", "google-voip", "call", "SIP/0000006007-000000ef", "Up", "6007", "6599", tenant.ToString("N"),
            now.AddSeconds(-10), now, new Dictionary<string, string> { ["uniqueid"] = "queue-demo-1", ["linkedid"] = "queue-demo-1" });
        var phase = scenario.ToString() is "greeting" or "offering" or "connected" ? scenario.ToString() : "waiting";
        var ended = scenario == "empty";
        var snapshot = new QueueBoardSnapshot(tenant.ToString("N"), "22222222222272228222222222222222", now, true, false,
            [new(queueId, "Homologação Sufficit — 6599", ended || phase == "connected" ? 0 : 1, 2, ended ? null : now.AddSeconds(-10),
                Offering: phase == "offering" ? 1 : 0, Connected: phase == "connected" ? 1 : 0, Greeting: phase == "greeting" ? 1 : 0)],
            ended ? [] : [new("33333333333373338333333333333333", queueId, phase, now.AddSeconds(-10), channel.Details["uniqueid"], channel.Key, "6007")]);
        if (scenario == "legacy") snapshot = snapshot with { Visits = null };
        var sample = new QueueBoardSample("google-voip", tenant, snapshot, scenario != "stale");
        var native = new EventsPanelCardInfo { Label = "Hugo · piloto 6599", Kind = EventsPanelCardKind.PEER, Channels = ["SIP/0000006007"] };
        var projection = QueueBoardProjection.Create([sample], ended ? [] : [channel], Context, now);
        var fixture = Context is { } context ? AuthorizedObservation.Create([native], ended ? [] : [channel], context)
            : AuthorizedObservation.ForManager(ended ? [] : [channel]);
        fixture.AddQueue(projection);
        demoTiles = demoTiles.Concat(OperatorTile.Create(fixture.Cards, fixture.ByCard)).ToArray();
        Cards = Cards.Concat(fixture.Cards).ToArray();
        Rows = Rows.Concat(fixture.Rows).ToArray();
    }
    public async ValueTask DisposeAsync()
    {
        UrlReady = false; Navigation.LocationChanged -= LocationChanged; lifetime.Cancel();
        if (loop is not null) await loop;
        if (fitted) { try { await JS.InvokeVoidAsync("telephonyPanel.stopFitBoard"); } catch (JSDisconnectedException) { } catch (TaskCanceledException) { } }
        lifetime.Dispose();
    }
}
