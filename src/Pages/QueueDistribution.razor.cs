using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Sufficit.Telephony.Panel.Operations;

namespace Sufficit.Telephony.Panel.Pages;

/// <summary>
/// Queue distribution card: address, polling and view state. <see cref="QueueDistributionSession"/> reads and selects,
/// <see cref="DistributionFormat"/> writes the values.
/// </summary>
public partial class QueueDistribution : IAsyncDisposable
{
    [Inject] private QueueDistributionAccess Access { get; set; } = null!;
    [Inject] private ExtensionNamesReader ExtensionNamesReader { get; set; } = null!;
    [Inject] private IWebHostEnvironment Environment { get; set; } = null!;
    [Inject] private NavigationManager Navigation { get; set; } = null!;

    [Parameter] public string Context { get; set; } = "";
    [Parameter] public bool Preview { get; set; }
    /// <summary>Page search (queue number, extension or member name) and server filter, shared with the rest of the page.</summary>
    [Parameter] public string Search { get; set; } = "";
    [Parameter] public string Node { get; set; } = "all";
    /// <summary>Queue controller id from the URL (?queueid=, e.g. the "Monitorar" link of the entry plan).</summary>
    [Parameter] public string QueueId { get; set; } = "";
    /// <summary>False when the page already shows "waiting now" for this queue (avoids a duplicate card).</summary>
    [Parameter] public bool ShowWaiting { get; set; } = true;
    /// <summary>Live waiting count and capacity of the focused queue when the queue controller reports them (null for native queues).</summary>
    [Parameter] public int? LiveWaiting { get; set; }
    [Parameter] public int? LiveCapacity { get; set; }
    /// <summary>Extensions that rang in the focused queue or are configured in it, so the page can filter presence to them.</summary>
    [Parameter] public EventCallback<string[]> MembersChanged { get; set; }

    private readonly CancellationTokenSource Lifetime = new();
    private QueueDistributionSession Session = null!;
    private DistributionFormat Format = null!;
    private string? Error;
    private string LoadedKey = "", ReportedMembers = "\0";
    private int RankLimit = 20, CallLimit = 30;
    private bool Busy, Pending, Disposed;
    private Task? Loop;

    private string NodeFilter => Node is "" or "all" ? "" : Node;
    private string FilterKey => Context + "|" + NodeFilter + "|" + Search.Trim() + "|" + QueueId;
    private QueueDistributionFilter Filter => new(Guid.TryParse(Context, out var id) ? id : null, NodeFilter, Search.Trim(), QueueId);
    private bool Demo => Preview && Environment.IsDevelopment();

    private string Started => Session.Reply is { } reply ? DateTimeOffset.FromUnixTimeMilliseconds(reply.StartedAtMs).ToLocalTime().ToString("g", Text.Culture) : "";
    private string QueueLabel(DistributionQueue queue) => queue.Label + (Session.Queues.Select(q => q.Node).Distinct().Count() > 1 ? " · " + queue.Node : "");
    private QueueConfigurationMember? ConfigMember(string extension) => Session.Config?.Members?.FirstOrDefault(m => m.Extension == extension);

    protected override async Task OnInitializedAsync()
    {
        Session = new(Access, Lifetime.Token); Format = new(Text);
        ReadUrl(); Navigation.LocationChanged += LocationChanged;
        await Refresh(); Loop = Poll();
    }

    protected override async Task OnParametersSetAsync()
    {
        if (LoadedKey == FilterKey || Session.Reply is null && LoadedKey.Length == 0) return;
        Session.Clear();
        await Refresh();
    }

    /// <summary>Queue and period live in the URL (dqueue, dperiod) like the page filters.</summary>
    private void ReadUrl()
    {
        var query = QueryHelpers.ParseQuery(new Uri(Navigation.Uri).Query);
        Session.SelectedKey = query.TryGetValue("dqueue", out var queue) && queue.Count == 1 && queue[0] is { Length: > 2 and <= 260 } key && key.Contains('|') ? key : "";
        Session.Window = query.TryGetValue("dperiod", out var period) && int.TryParse(period, out var hours) && QueueDistributionView.Windows.Contains(hours) ? hours : 24;
    }

    // A queue chosen here becomes the page's queue filter; going back to the ranking clears both forms of it.
    private void WriteUrl(bool queueChanged = false)
    {
        var values = new Dictionary<string, object?>
        {
            ["dqueue"] = Session.SelectedKey.Length == 0 ? null : Session.SelectedKey, ["dperiod"] = Session.Window == 24 ? null : Session.Window
        };
        if (queueChanged) values["queueid"] = null;
        Navigation.NavigateTo(Navigation.GetUriWithQueryParameters(values), replace: true);
    }

    private void LocationChanged(object? sender, LocationChangedEventArgs args)
    {
        var (key, window) = (Session.SelectedKey, Session.Window);
        ReadUrl();
        if (key != Session.SelectedKey || window != Session.Window) _ = InvokeAsync(async () => { CallLimit = 30; await Refresh(); });
    }

    private Task SelectQueue(string key) { Session.SelectedKey = key; CallLimit = 30; WriteUrl(queueChanged: true); return Refresh(); }
    private void SetWindow(int hours) { Session.Window = hours; Rebuild(); WriteUrl(); }

    private async Task Refresh()
    {
        if (Disposed) return;
        // A selection made while a poll is in flight must not be dropped: run again right after it.
        if (Busy) { Pending = true; return; }
        Busy = true; Pending = false;
        try
        {
            if (Demo) Session.LoadPreview(Filter, DateTimeOffset.UtcNow);
            else if (!Access.Enabled) { Error = "Queue distribution is not configured on this server."; return; }
            else await Session.Load(Filter);
            LoadedKey = FilterKey;
            Error = null;
            Rebuild();
        }
        catch (UnauthorizedAccessException) { Error = "Your access expired. Sign in again."; }
        catch (OperationCanceledException) when (Lifetime.IsCancellationRequested || Disposed) { }
        // The component can be replaced while a read is in flight (queue filter switches the page layout):
        // nothing that happens after disposal may reach the circuit.
        catch (Exception) when (Disposed) { }
        catch (InvalidOperationException e) { Error = e.Message; }
        finally
        {
            Busy = false;
            if (!Disposed) StateHasChanged();
            if (Pending && !Disposed) _ = InvokeAsync(Refresh);
        }
        await ReadNames();
    }

    /// <summary>After the numbers are on screen, so that a slow catalogue never delays them.</summary>
    private async Task ReadNames()
    {
        if (Disposed || Demo || Session.NamesOwner is not { } owner) return;
        try
        {
            var names = await ExtensionNamesReader.Read(owner, Lifetime.Token);
            if (Disposed || ReferenceEquals(names, Session.Names) || Session.NamesOwner != owner) return;
            Session.Names = names; StateHasChanged();
        }
        catch (Exception) when (Disposed) { }
    }

    private void Rebuild()
    {
        if (Session.Reply is null) return;
        Session.Rebuild(Filter);
        var extensions = Session.Members;
        if (string.Join(",", extensions) is var joined && joined != ReportedMembers && MembersChanged.HasDelegate)
        { ReportedMembers = joined; _ = InvokeAsync(() => MembersChanged.InvokeAsync(extensions)); }
    }

    private async Task Poll()
    {
        // A focused queue shows calls ringing now: refresh every 3 s; the ranking every 10 s.
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        var tick = 0;
        try { while (await timer.WaitForNextTickAsync(Lifetime.Token)) if (++tick % (Session.ActiveKey.Length > 0 ? 3 : 10) == 0) await InvokeAsync(Refresh); }
        catch (OperationCanceledException) when (Lifetime.IsCancellationRequested) { }
    }

    public async ValueTask DisposeAsync()
    {
        Disposed = true; Navigation.LocationChanged -= LocationChanged;
        Lifetime.Cancel(); if (Loop is not null) await Loop; Lifetime.Dispose();
    }
}
