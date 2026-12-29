using System.Globalization;
using Sufficit.Telephony.Panel.Monitoring;

static class HistoryChartChecks
{
    public static void Run(Action<bool, string> check)
    {
        var start = DateTimeOffset.UnixEpoch;
        HistoryChart Chart(string metric, int hours, params (int Seconds, double Value)[] points) =>
            new(new(start, start.AddSeconds(1000), points.Select(p => new HistoryPoint(start.AddSeconds(p.Seconds), p.Value)).ToArray()), metric, hours);
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("pt-BR");
        try
        {
            check(Chart("calls", 1, (0, 0), (100, 10), (500, 5)).Path == "M0.0,175.0 L100.0,10.0 M500.0,92.5 ", "The line breaks where samples are missing, in any language");
            check(Chart("calls", 24, (0, 0), (100, 10), (460, 5)).Path == "M0.0,175.0 L100.0,10.0 L460.0,92.5 ", "Longer periods have samples further apart");
            check(Chart("calls", 1).Path == "" && Chart("calls", 1) is { Max: 0, Min: 0 }, "No samples");
            check(Chart("calls", 1, (0, 0)).Path == "M0.0,175.0 ", "An idle server is a line at the bottom");
        }
        finally { CultureInfo.CurrentCulture = culture; }
        var memory = Chart("memory", 1, (0, 1048576), (60, 3 * 1048576));
        check(memory is { Min: 1, Max: 3 } && memory.Y(memory.Points[1]) == "10.0" && memory.X(memory.Points[1]) == "60.0", "Memory is shown in MiB");
    }
}
