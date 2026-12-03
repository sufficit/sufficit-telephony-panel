using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sufficit.Telephony.Panel.Operations;

public sealed partial class OperationsApi
{
    private static bool ChannelStart(string? id, out DateTimeOffset start)
    {
        start = default;
        if (id is null || !Regex.IsMatch(id, @"\A[0-9]{9,10}\.[0-9]{1,20}\z")) return false;
        start = DateTimeOffset.FromUnixTimeSeconds(long.Parse(id.Split('.')[0]));
        return true;
    }

    public async Task<AnnouncementPass[]> Announcements(string token, Guid context, string node, string channel, DateTimeOffset entered, CancellationToken ct)
    {
        if (context == Guid.Empty || !ChannelStart(channel,out var start) || start > entered)
            throw new InvalidDataException("No scoped channel identity.");
        var channels = new HashSet<string>(StringComparer.Ordinal) { channel };
        string Iso(DateTimeOffset at) => Uri.EscapeDataString(at.UtcDateTime.ToString("O"));
        async Task<AnnouncementPass[]> ReadAudit()
        {
            var rows = await Send(token,"logging/events",ct,new { contextId=context,
                className=new { text=AnnouncementHistory.AuditClass, exactmatch=true },
                timestamp=new { start=start.UtcDateTime, end=entered.UtcDateTime, inclusive=true }, limit=AnnouncementHistory.Limit });
            return AnnouncementHistory.Read(rows,context,node,channels,start,entered);
        }
        var direct = await ReadAudit();
        if (direct.Length > 0) return await WithTitles(direct);
        // A transferred leg can have a different uniqueid. Only trust its parent when a scoped CDR on this PBX proves the link.
        var history = await Send(token,$"telephony/calls?contextid={context:D}&uniqueid={channel}&start={Iso(start.AddDays(-1))}&end={Iso(entered.AddSeconds(1))}&limit=2",ct);
        if (history.ValueKind == JsonValueKind.Array && history.GetArrayLength() == 1)
        {
            var parent = AnnouncementHistory.Field(history[0],"protocol");
            if (parent != channel && ChannelStart(parent,out var original) && original <= start)
            {
                var records = await Send(token,$"telephony/calls/records?contextid={context:D}&linkedid={parent}",ct);
                if (records.ValueKind == JsonValueKind.Array && records.EnumerateArray().Any(r =>
                    Guid.TryParse(AnnouncementHistory.Field(r,"accountcode"),out var owner) && owner==context &&
                    AnnouncementHistory.SameNode(AnnouncementHistory.Field(r,"server"),node) &&
                    AnnouncementHistory.Field(r,"linkedid")==parent && AnnouncementHistory.Field(r,"uniqueid")==channel))
                {
                    channels.Add(parent!);
                    start = original;
                    return await WithTitles(await ReadAudit());
                }
            }
        }
        return direct;

        async Task<AnnouncementPass[]> WithTitles(AnnouncementPass[] passes)
        {
            if (passes.Length == 0) return passes;
            // Titles are optional. A retired announcement can still have valid execution evidence.
            try
            {
                var catalogue = await Send(token,$"telephony/announcement?contextid={context:D}",ct);
                if (catalogue.ValueKind != JsonValueKind.Array) return passes;
                var titles = new Dictionary<Guid,string>();
                foreach (var row in catalogue.EnumerateArray())
                    if (Guid.TryParse(AnnouncementHistory.Field(row,"contextId"),out var owner) && owner == context &&
                        Guid.TryParse(AnnouncementHistory.Field(row,"id"),out var id) &&
                        AnnouncementHistory.Field(row,"title") is { Length: > 0 and <= 256 } title) titles[id] = title;
                return passes.Select(pass => pass with { Title=titles.GetValueOrDefault(pass.AnnouncementId) }).ToArray();
            }
            catch (Exception e) when (e is HttpRequestException or UnauthorizedAccessException or JsonException ||
                e is OperationCanceledException && !ct.IsCancellationRequested) { return passes; }
        }
    }
}
