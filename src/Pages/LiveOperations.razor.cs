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

// View state, URL sync, inventory and event forwarding. Markup and render fragments live in LiveOperations.razor; the
// selected company and its data in LiveObservationSession; supervision and hang-up in ChannelActions.
public partial class LiveOperations
{
    private LiveFormat Format => new(Text);
    [Parameter] public bool BoardPage { get; set; }
    // Start in the requested area so the board is never mounted and torn down before the URL is applied.
    protected override void OnInitialized()
    {
        Session = new(new LiveObservationSource(Access, QueueAccess), this, Diagnostics, Text, Clock, lifetime.Token);
        Actions = new(Text, Diagnostics, () => ActionScope, (message, tone, duration) => Toast.Add(message, tone, duration),
            (context, channel, mode) => Access.Monitor(context, channel, mode, lifetime.Token), row => Access.Hangup(row, lifetime.Token));
        if (BoardPage) return;
        var tab = BoardViewQuery.Parse(Navigation.Uri).Tab;
        Tab = tab == "trunks" ? "extensions" : tab;
    }
    // The operator board always takes the whole viewport below the header; it is never one tab among lists.
    private bool Fill => BoardPage || Tab == "board";
    private bool fitted;
    private string[] TextKinds = BoardViewQuery.Kinds.ToArray();
    private readonly BoardUrlWriter url = new();
    private bool UrlReady { get => url.Ready; set => url.Ready = value; }
    private string BoardUrl => Navigation.GetUriWithQueryParameters(new Uri(new Uri(Navigation.BaseUri), "board").ToString(), new Dictionary<string, object?>(CurrentQuery.Parameters()) { ["preview"] = Demo ? "true" : null, ["tab"] = null });
    private BoardViewQuery CurrentQuery => new() { ContextId = Context, RepresentativeId = RepresentativeId, Text = Filter, Node = Node, State = StatusFilter, TextKinds = TextKinds, Channels = OnlyObservedChannels, Tab = Tab, Page = Page };
    private void WriteUrl(bool replace = false) => url.Request(replace);
    private void FlushUrl()
    {
        if (url.Take(Navigation.Uri, () => Navigation.GetUriWithQueryParameters(CurrentQuery.Parameters())) is { } next)
            Navigation.NavigateTo(next.Uri, replace: next.Replace);
    }
    private async void LocationChanged(object? sender, Microsoft.AspNetCore.Components.Routing.LocationChangedEventArgs args)
    {
        if (url.Ignore(args.Location)) return;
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
        SelectedTileId = null; Actions.Cancel();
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
    private string SearchText = "", Filter = "", Node = "all", Tab = "board";
    private string? SelectedTileId;
    private OperatorTile[] demoTiles = [];
    private BoardConfiguration BoardConfiguration = new();
    private OperatorTile[]? inventoryTiles;
    private bool InventoryBusy, ConfirmClearInventory;
    private string? InventoryError, InventoryMessage;
    private string? BoardError;
    private bool SettingsOpened;
    // Catalogue and observation to board tiles; each step is memoized on its inputs (see BoardTilePipeline).
    private readonly BoardTilePipeline tiles = new();
    private OperatorTile[] BoardTiles => tiles.Classified(BoardConfiguration.RetainSeenResources ? inventoryTiles ?? RawBoardTiles : RawBoardTiles,
        BoardConfiguration, Rows, RepresentativeId.HasValue);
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
        var version = Session.Version;
        try
        {
            var updated = await InventoryAccess.Observe(Context, RawBoardTiles, Cards, true, lifetime.Token);
            if (version == Session.Version) { inventoryTiles = updated; InventoryError = null; }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.Text.Json.JsonException)
        {
            if (version == Session.Version) { InventoryFailure = Diagnostics.Report(e, "inventory-read"); inventoryTiles = null; InventoryError = Text["Could not retain resources. The board shows only current observations; inventory was not deleted. Check panel storage."]; }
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
        demoTiles = []; Session.Rows = []; Session.Observation = new(); Session.Cards = [];
    }
    private async Task ReadBoardConfiguration()
    {
        if (Demo) return;
        try { SetBoardConfiguration(await BoardAccess.Read(lifetime.Token)); }
        catch (Exception e) when (e is not OperationCanceledException)
        { BoardFailure = Diagnostics.Report(e, "board-rules-read"); BoardError = Text["Could not load board rules. This session's last configuration was kept; use Reload configuration to try again."]; }
    }
    private OperatorTile[] RawBoardTiles => Demo && !RepresentativeId.HasValue ? demoTiles
        : tiles.Raw(Cards, Observation, (!Permissions.Manager || RepresentativeId.HasValue) && !Context.HasValue);
    private OperatorTile[] GroupedBoardTiles => tiles.Grouped(BoardTiles, Node);
    private OperatorTile[] VisibleTiles =>
        new BoardTileFilter(StatusFilter, OnlyObservedChannels, TextKinds, Filter, RepresentativeId, Company).Apply(GroupedBoardTiles);
    // Removing the last contact can remove the live tile. Keep its contacts or queues tab open.
    private OperatorTile? ContactTile;
    private int ResourceTab;
    private OperatorTile? SelectedTile => VisibleTiles.FirstOrDefault(t => t.Id == SelectedTileId)
        ?? (ResourceTab > 0 && ContactTile?.Id == SelectedTileId
            && ContactTile is { } tile && EndpointContactTarget.From(tile, Context) is { } target
            && Permissions.CanRead(target.ContextId) ? tile : null);
    private void SetResourceTab(int index)
    {
        ContactTile = index > 0 ? SelectedTile : null;
        ResourceTab = index;
        Actions.Cancel();
    }
    private void SelectTile(OperatorTile tile) { SelectedTileId = tile.Id; SetResourceTab(0); }
    private void CloseTile() { SelectedTileId = null; SetResourceTab(0); }
    private bool Searched;
    private string? SearchError;
    private string StatusFilter = "all";
    private bool OnlyObservedChannels;
    private void ToggleObservedChannels() { OnlyObservedChannels = !OnlyObservedChannels; Page = 0; SelectedTileId = null; Actions.Cancel(); WriteUrl(); }
    private (Guid Id, string Title)[] Clients = [];
    private bool DiagnosticPreview => Demo && Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(Navigation.Uri).Query).ContainsKey("diagnosticpreview");
    private PanelDiagnostic? SearchFailure, BoardFailure, InventoryFailure;
    private static string PhaseLabel(string phase) => LiveFormat.PhaseLabel(phase);
    private ElementReference Confirmation;
    private readonly CancellationTokenSource lifetime = new();
    private Task? loop;
    private const int PageSize = 30;
    private int Page;
    private (string Key, string Label)[] Tabs => [("board", Text["Operation board"]), ("extensions", Text["Extensions"]), ("calls", Text["Calls"]), ("channels", Text["Channels"]), ("trunks", Text["Trunks"]), ("queues", Text["Call queues"]), ("settings", Text["Configure board"]), ("events", Text["Events"])];
    private ObservedCallGroup[] VisibleGroups => ObservedCallGroup.Filter(CallGroups, MatchesChannel);
    private bool Connected => Demo || Connection?.Connected == true;
    private DateTimeOffset? Since => Demo ? DateTimeOffset.UtcNow.AddMinutes(-8) : Connection?.ConnectedAt;
    private DateTimeOffset? LastEvent => Demo ? DateTimeOffset.UtcNow : Connection?.Projection.LastEvent;
    private bool Overflow => Connection?.Projection.Overflow == true;
    private static string Display(string? value) => LiveFormat.Display(value);
    private bool MatchText(string text) => BoardTileFilter.MatchText(Filter, text);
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
    private bool MatchStatus(ObservedResource row) => BoardTileFilter.MatchStatus(StatusFilter, row);
    private string CardKey(EventsPanelCardInfo card) => Observation.CardContexts.GetValueOrDefault(card) + "|" + card.Kind + "|" + card.Label + "|" + string.Join(";", card.Channels);
    /// <summary>
    /// The cards of this page with a key each. Nodes serving the same queue give equal cards, and a repeated key ends the
    /// circuit on the next render: the node tells them apart, a counter covers any other repetition.
    /// </summary>
    private (string Key, EventsPanelCardInfo Card)[] PagedCards => VisibleCards.Skip(Page * PageSize).Take(PageSize)
        .GroupBy(card => CardKey(card) + "|" + (card.Kind == EventsPanelCardKind.QUEUE ? Observation.ByCard.GetValueOrDefault(card)?.FirstOrDefault()?.Node : ""))
        .SelectMany(same => same.Select((card, index) => (index == 0 ? same.Key : same.Key + "|" + index, card))).ToArray();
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
        if (Actions.TakeFocusRequest()) await Confirmation.FocusAsync();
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
        Session.Busy = true; SearchError = null; Clients = []; Searched = false;
        try
        {
            if (Guid.TryParse(SearchText, out var id) && id != Guid.Empty) { await SelectClient(id, SearchText); return; }
            Clients = Demo ? [(Guid.Parse("11111111-1111-7111-8111-111111111111"), "Cliente demonstração")] : await Access.Search(SearchText, lifetime.Token);
            Searched = true;
        }
        catch (Exception e) { SearchFailure = Diagnostics.Report(e, "company-search"); SearchError = ErrorText(e); }
        finally { Session.Busy = false; }
    }
    /// <summary>Resets what the page kept about the previous selection, then lets the session read the new one.</summary>
    private Task SelectClient(Guid? id, string title, bool writeUrl = true, Guid? representative = null, bool initialLoad = false)
    {
        if (Actions.Busy || InventoryBusy) return Task.CompletedTask;
        inventoryTiles = null; ConfirmClearInventory = false; InventoryMessage = null; InventoryError = null;
        ContactTile = null; SelectedTileId = null; demoTiles = []; Page = 0;
        RepresentativeResults = []; RepresentativeSearched = false; Clients = []; Searched = false; SearchError = null;
        Actions.Reset();
        if (writeUrl) WriteUrl();
        if (!id.HasValue && !representative.HasValue && Tab == "trunks") Tab = "extensions";
        return Session.Select(id, title, representative, initialLoad, Demo ? () => LoadPreview(id, representative) : null);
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
                if (Demo || !await Session.Poll(ReadBoardConfiguration)) return;
                if (!Fill) Page = Math.Min(Page, Pages - 1);
                StateHasChanged();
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
        var request = SupportChat.Blocked(reason, user, reason == "context-not-authorized" ? DeniedGrants : Permissions, context,
            Context.HasValue ? ClientName : "", new Uri(Navigation.Uri).AbsolutePath, resource);
        if (!await JS.InvokeAsync<bool>("telephonyPanel.openSupport", Support.Payload(request, Text.Language, Dark)))
            Toast.Add(Text["The support chat could not be opened. Sign in again to refresh your request, or contact support on WhatsApp."], SUITone.Warning, 10000);
    }
    private ChannelActionScope ActionScope => new(Demo, Demo && !DiagnosticPreview, Connected, Permissions, Context, Supervisor.HasValue, SupervisorFailure is not null, Rows);
    private Guid TargetContext(ObservedResource row) => ActionScope.ContextOf(row);
    private bool CanSuperviseTile(OperatorTile tile) => (Demo && Permissions.Manager) || tile.Rows.Any(ActionScope.MaySupervise);
    // Continuous (prefix) supervision follows future calls, so it is offered only where an exclusive
    // prefix exists: a configured rule or the card's own endpoint. Trunks and queues carry several
    // companies' calls and never qualify; their current call stays available as a single channel.
    private bool CanSuperviseContinuously(OperatorTile tile) => Demo && Permissions.Manager
        || PrefixPolicy.For(tile, Context).Length > 0
        || EndpointSupervisionTarget.For(tile, Context, Connected, DateTimeOffset.UtcNow).Length > 0
        || SharedSupervisionPrefix.TargetsFor(tile, Permissions.Manager, Connected).Length > 0;
    private bool DemoEndpointResolution => Demo && Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(Navigation.Uri).Query)
        .TryGetValue("supervisionpreview", out var scenario) && scenario == "idle";
    private void PrepareBoardSupervision(BoardSupervisionAction action) { CloseTile(); Actions.PrepareBoard(action); }
    private string ErrorText(Exception e) => Text[PanelDiagnostics.UserMessage(e)];
    private void SetFilter(string? value) { Filter = value ?? ""; Page = 0; WriteUrl(true); }
    private void SetNode(string value) { Node = value; Page = 0; WriteUrl(); }
    private void SetStatus(string value) { StatusFilter = value; Page = 0; Actions.Cancel(); WriteUrl(); }
    private void SetTab(string value) { Tab = value; Page = 0; Actions.Cancel(); SettingsOpened |= value == "settings"; WriteUrl(); }
    private void Previous() { Page = Math.Max(0, Page - 1); WriteUrl(); }
    private void Next() { Page = Math.Min(Pages - 1, Page + 1); WriteUrl(); }
    public async ValueTask DisposeAsync()
    {
        UrlReady = false; Navigation.LocationChanged -= LocationChanged; lifetime.Cancel();
        if (loop is not null) await loop;
        if (fitted) { try { await JS.InvokeVoidAsync("telephonyPanel.stopFitBoard"); } catch (JSDisconnectedException) { } catch (TaskCanceledException) { } }
        lifetime.Dispose();
    }
}
