using Sufficit.Telephony.Panel.Monitoring;

static class InfrastructureMonitorChecks
{
    private sealed class Source : IPbxMetricsSource
    {
        public PanelAlert[] Alerts = [];
        public readonly List<(string Node, string Metric, int Hours, TaskCompletionSource<HistorySeries> Reply)> Requests = [];
        public bool Hold;
        public Exception? Failure;
        public Task<PbxNodesSnapshot> ReadAsync(CancellationToken ct) => Task.FromResult(new PbxNodesSnapshot(DateTimeOffset.UtcNow,
            [new("apoint-voip", "Apoint", true, true, 1, 1, 1, 1, 1, 0, 0, 0, null, null)], Alerts, null));
        public Task<HistorySeries> HistoryAsync(string node, string metric, int hours, CancellationToken ct)
        {
            if (Failure is not null) return Task.FromException<HistorySeries>(Failure);
            var reply = new TaskCompletionSource<HistorySeries>();
            Requests.Add((node, metric, hours, reply));
            if (!Hold) reply.SetResult(Series(hours));
            return reply.Task;
        }
    }

    private static HistorySeries Series(double value) => new(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddHours(1), [new(DateTimeOffset.UnixEpoch, value)]);

    public static async Task Run(Action<bool, string> check)
    {
        var source = new Source(); var (allowed, sounds) = (true, 0);
        var monitor = new InfrastructureMonitor(source, () => Task.FromResult(allowed), () => { sounds++; return Task.CompletedTask; }, CancellationToken.None);

        await monitor.Refresh();
        check(monitor.Current?.Name == "Apoint" && monitor.History.Points.Count == 1 && !monitor.HistoryBusy, "Reading and history of the default server");

        PanelAlert Firing(string node) => new("PbxAmiNodeDisconnected", node, "firing");
        source.Alerts = [Firing("a")]; await monitor.Refresh();
        check(sounds == 0, "Silent until the sound is enabled");
        monitor.Sound = true; await monitor.Refresh();
        check(sounds == 0, "An alert already seen is not announced");
        source.Alerts = [Firing("a"), Firing("b"), new("PbxAmiNodeMissing", "c", "pending")]; await monitor.Refresh(); await monitor.Refresh();
        check(sounds == 1, "A new alert is announced once");
        source.Alerts = []; await monitor.Refresh(); source.Alerts = [Firing("a")]; await monitor.Refresh();
        check(sounds == 2, "An alert that returns is announced again");

        source.Hold = true; source.Requests.Clear();
        var late = monitor.ChangeHours(6); var last = monitor.ChangeMetric("memory");
        check(monitor.HistoryBusy && monitor.History.Points.Count == 0, "The previous history leaves the screen while loading");
        source.Requests[1].Reply.SetResult(Series(2)); await last;
        source.Requests[0].Reply.SetResult(Series(1)); await late;
        check(monitor.History.Points[0].Value == 2 && source.Requests[1] is { Metric: "memory", Hours: 6 }, "A late answer does not replace the last choice");

        source.Hold = false; source.Failure = new HttpRequestException();
        await monitor.Select("eveo-voip");
        check(monitor is { Selected: "eveo-voip", HistoryFailed: true, HistoryBusy: false, Snapshot: not null }, "A history failure keeps the reading");
        source.Failure = null; await monitor.Select("eveo-voip");
        check(!monitor.HistoryFailed && monitor.History.Points.Count == 1, "The next history clears the failure");

        source.Requests.Clear(); allowed = false; await monitor.ChangeHours(1);
        check(monitor.Snapshot is null && monitor.History.Points.Count == 0 && !monitor.HistoryBusy && source.Requests.Count == 0, "Lost access clears everything without reading");
    }
}
