using System.Text.Json;

namespace Sufficit.Telephony.Panel.Monitoring;

/// <summary>
/// Server readings, history and alerts for managers. It belongs to the panel page, not to the infrastructure area: with
/// the sound on, a new alert is announced in every area. The page decides when to read and checks the access before it.
/// </summary>
/// <param name="allowed">Asked again before every history read, which the user can trigger between two access checks.</param>
/// <param name="announce">Plays the alert sound.</param>
public sealed class InfrastructureMonitor(IPbxMetricsSource source, Func<Task<bool>> allowed, Func<Task> announce, CancellationToken ct)
{
    private HashSet<string> knownAlerts = [];
    private int historyRequest;

    /// <summary>A refresh is running, access check included; another server cannot be selected meanwhile.</summary>
    public bool Busy { get; internal set; }
    public bool Sound { get; set; }
    public string Selected { get; private set; } = "apoint-voip";
    public string Metric { get; private set; } = "calls";
    public int Hours { get; private set; } = 1;
    public PbxNodesSnapshot? Snapshot { get; private set; }
    public NodeSnapshot? Current => Snapshot?.Nodes.FirstOrDefault(n => n.Id == Selected);
    public HistorySeries History { get; private set; } = new(default, default, []);
    public bool HistoryBusy { get; private set; }
    public bool HistoryFailed { get; private set; }
    public HistoryChart Chart => new(History, Metric, Hours);

    public async Task Refresh()
    {
        Snapshot = await source.ReadAsync(ct);
        var active = Snapshot.Alerts.Where(a => a.State == "firing").Select(a => a.Name + a.Node).ToHashSet();
        if (Sound && active.Except(knownAlerts).Any()) await announce();
        knownAlerts = active;
        await ReadHistory();
    }

    /// <summary>The access ended: no reading may stay on screen.</summary>
    public void Clear() { Snapshot = null; History = History with { Points = [] }; }

    public Task Select(string node)
    {
        if (Busy) return Task.CompletedTask;
        Selected = node;
        return ReadHistory();
    }
    public Task ChangeMetric(string value) { Metric = value; return ReadHistory(); }
    public Task ChangeHours(int value) { Hours = value; return ReadHistory(); }

    private async Task ReadHistory()
    {
        // Only the last request counts: the user may switch server, indicator or period while one is running.
        var request = ++historyRequest;
        HistoryFailed = false; History = History with { Points = [] }; HistoryBusy = true;
        try
        {
            if (!await allowed()) { Clear(); return; }
            var series = await source.HistoryAsync(Selected, Metric, Hours, ct);
            if (request == historyRequest) History = series;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException or OperationCanceledException or IOException)
        { if (request == historyRequest) HistoryFailed = true; }
        finally { if (request == historyRequest) HistoryBusy = false; }
    }
}
