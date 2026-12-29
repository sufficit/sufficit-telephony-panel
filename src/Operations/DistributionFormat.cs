using System.Globalization;
using Sufficit.Telephony.Panel.Localization;

namespace Sufficit.Telephony.Panel.Operations;

/// <summary>Localized, state-free formatting of the queue distribution. Static members return English keys or neutral text.</summary>
public sealed class DistributionFormat(PanelText Text)
{
    public static readonly string[] DayNames = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

    public string Window(int hours) => hours == 1 ? Text["This hour"] : Text.Format("Last {0} h", hours);
    public string Ago(DateTimeOffset? at)
    {
        if (at is not { } time) return Text["never"];
        var elapsed = DateTimeOffset.UtcNow - time;
        return elapsed.TotalMinutes < 1 ? Text["just now"] : elapsed.TotalHours < 1 ? Text.Format("{0} min ago", (int)elapsed.TotalMinutes)
            : time.ToLocalTime().ToString("HH:mm");
    }
    public string Summary(string label, DistributionMember m) => Text.Format("{0}: offered {1} calls, answered {2}, not answered {3}, busy {4}, unavailable {5}, others answered {6}",
        label, m.Offered, m.Answered, m.Missed, m.Busy, m.Unavailable, m.Cancelled);
    public string Flags(QueueConfigurationMember m) => string.Join(" · ", new[]
    {
        Text.Format("penalty {0}", m.Penalty),
        m.Paused ? Text["paused"] : null, !m.Enabled ? Text["disabled"] : null, m.Dynamic && !m.LoggedIn ? Text["logged out"] : null
    }.OfType<string>());

    /// <summary>Hourly series for a stat sparkline; hidden for one-bucket windows.</summary>
    public static IReadOnlyList<double>? Spark(long[] hours) => hours.Length >= 2 && hours.Any(h => h > 0) ? hours.Select(h => (double)h).ToArray() : null;
    /// <summary>Two letters for the member avatar: first letters of the first two words, digits otherwise.</summary>
    public static string Initials(string label)
    {
        var words = label.Split([' ', '-', '_'], StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsLetter(w[0])).ToArray();
        return words.Length >= 2 ? $"{char.ToUpperInvariant(words[0][0])}{char.ToUpperInvariant(words[1][0])}"
            : words.Length == 1 ? words[0][..Math.Min(2, words[0].Length)].ToUpperInvariant() : label[^Math.Min(2, label.Length)..];
    }
    /// <summary>A percentage for a style attribute, whatever the language.</summary>
    public static string Css(double value) => Math.Clamp(value, 0, 100).ToString("0.##", CultureInfo.InvariantCulture);
    public static string Percent(double? value) => value is { } v ? $"{v * 100:0}%" : "—";
    public static string Duration(long? seconds) => seconds switch { null => "—", < 60 => $"{seconds} s", _ => $"{seconds / 60} min {seconds % 60:00} s" };
    public static string MemberTone(DistributionMember m) =>
        m.Offered > 0 && m.Unavailable == m.Offered ? "bad" : m.Offered > 0 && m.Busy + m.Unavailable == m.Offered ? "busy" : m.AnswerRate is null ? "neutral"
        : m.AnswerRate >= .5 ? "good" : m.AnswerRate >= .2 ? "warn" : "bad";
    public static string OutcomeTone(string outcome) => outcome switch
    { "answered" => "good", "no-answer" => "warn", "busy" => "busy", "abandoned" or "unavailable" => "bad", _ => "neutral" };
    public static string CallOutcome(string outcome) => outcome switch
    { "answered" => "Answered call", "abandoned" => "Abandoned call", "left" => "Left the queue", _ => "Still in queue" };
    public static string AttemptOutcome(string outcome) => outcome switch
    {
        "answered" => "Took the call", "no-answer" => "Rang, not answered", "busy" => "Busy (another call or rejected)", "unavailable" => "Unavailable (offline)",
        "other-answered" => "Someone else answered", "caller-hangup" => "Caller hung up", "cancelled" => "Call left the queue", _ => "Ringing"
    };
}
