using System.Text.Json;

namespace Sufficit.Telephony.Panel.Operations;

public static class AnnouncementHistory
{
    internal const string AuditClass = "Sufficit.FastAGI.Service.Announcements.AnnouncementCallAudit";
    internal const int Limit = 201;

    internal static string? Field(JsonElement row, string name)
    {
        if (row.ValueKind == JsonValueKind.Object)
            foreach (var property in row.EnumerateObject())
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind == JsonValueKind.String)
                    return property.Value.GetString();
        return null;
    }

    internal static bool SameNode(string? recorded, string node) =>
        string.Equals(recorded, node, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(recorded, node + ".sufficit.com.br", StringComparison.OrdinalIgnoreCase);

    public static AnnouncementPass[] Read(JsonElement rows, Guid context, string node, HashSet<string> channels,
        DateTimeOffset from, DateTimeOffset entered)
    {
        if (rows.ValueKind == JsonValueKind.Undefined) return [];
        if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() >= Limit)
            throw new InvalidDataException("Incomplete announcement audit window.");
        var events = new List<(Guid Pass, Guid Announcement, string Channel, DateTimeOffset At, string Outcome)>();
        foreach (var row in rows.EnumerateArray())
        {
            if (!Guid.TryParse(Field(row,"contextid"), out var owner) || owner != context || Field(row,"classname") != AuditClass ||
                !DateTimeOffset.TryParse(Field(row,"timestamp"), null, System.Globalization.DateTimeStyles.AssumeUniversal, out var at) ||
                at < from || at > entered || Field(row,"content") is not string content) continue;
            using var doc = JsonDocument.Parse(content);
            var audit = doc.RootElement;
            if (!SameNode(Field(audit,"NodeId"),node) || Field(audit,"CallId") is not string channel || !channels.Contains(channel) ||
                !Guid.TryParse(Field(audit,"AnnouncementId"),out var id) || id == Guid.Empty ||
                Field(audit,"Outcome") is not string outcome || outcome != Field(row,"message")) continue;
            var reference = Field(row,"reference")?.Split('-');
            if (reference is not { Length: 2 } || !Guid.TryParseExact(reference[0],"N",out var pass)) continue;
            events.Add((pass,id,channel,at,outcome));
        }
        var result = new List<AnnouncementPass>();
        foreach (var group in events.GroupBy(e => (e.Pass,e.Announcement,e.Channel)))
        {
            var start = group.Where(e => e.Outcome == "announcement-play-requested").Select(e => (DateTimeOffset?)e.At).Min();
            var end = group.Where(e => e.Outcome == "announcement-play-completed").Select(e => (DateTimeOffset?)e.At).Max();
            bool Has(string outcome) => group.Any(e => e.Outcome == outcome);
            var label = Has("announcement-play-skipped") ? "Announcement skipped by caller" :
                Has("announcement-play-failed") || Has("announcement-play-exception") ? "Announcement playback failed" :
                Has("announcement-play-cancelled") ? "Announcement playback cancelled" :
                Has("announcement-forwarded-without-playback") ? "Forwarded without announcement playback" :
                end.HasValue ? "Announcement playback completed" : start.HasValue ? "Announcement requested, completion unconfirmed" : null;
            if (label == null) continue;
            int? elapsed = label == "Announcement playback completed" && start.HasValue && end >= start
                ? (int)(end.Value-start.Value).TotalSeconds : null;
            result.Add(new(group.Key.Announcement,start ?? group.Min(e => e.At),label,elapsed));
        }
        return result.OrderBy(e => e.At).ToArray();
    }
}
