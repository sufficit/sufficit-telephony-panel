using System.Globalization;
using System.Text;

namespace Sufficit.Telephony.Panel.Monitoring;

/// <summary>Geometry of the history chart in its 1000 × 180 view box. Missing samples leave a gap instead of a line.</summary>
public sealed record HistoryChart(HistorySeries Series, string Metric, int Hours)
{
    public IReadOnlyList<HistoryPoint> Points => Series.Points;
    /// <summary>Memory is read in bytes and shown in MiB.</summary>
    public double Scale(double value) => Metric == "memory" ? value / 1048576 : value;
    public double Max => Points.Count > 0 ? Points.Max(p => Scale(p.Value)) : 0;
    public double Min => Points.Count > 0 ? Points.Min(p => Scale(p.Value)) : 0;
    public string X(HistoryPoint point) => X(point, Math.Max((Series.End - Series.Start).TotalSeconds, 1));
    public string Y(HistoryPoint point) => Y(point, Math.Max(Max, 1));
    private string X(HistoryPoint point, double seconds) => ((point.At - Series.Start).TotalSeconds / seconds * 1000).ToString("F1", CultureInfo.InvariantCulture);
    private string Y(HistoryPoint point, double max) => (175 - Scale(point.Value) / max * 165).ToString("F1", CultureInfo.InvariantCulture);

    public string Path
    {
        get
        {
            var (seconds, max) = (Math.Max((Series.End - Series.Start).TotalSeconds, 1), Math.Max(Max, 1));
            var path = new StringBuilder();
            DateTimeOffset? previous = null;
            foreach (var point in Points)
            {
                var gap = previous is null || (point.At - previous.Value).TotalSeconds > Math.Max(140, Hours * 15);
                path.Append(gap ? 'M' : 'L').Append(X(point, seconds)).Append(',').Append(Y(point, max)).Append(' ');
                previous = point.At;
            }
            return path.ToString();
        }
    }
}
