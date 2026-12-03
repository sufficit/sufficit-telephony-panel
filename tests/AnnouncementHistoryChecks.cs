using System.Text.Json;
using Sufficit.Telephony.Panel.Operations;

internal static class AnnouncementHistoryChecks
{
    public static void Run(Action<bool,string> check)
    {
        var context = Guid.NewGuid();
        var id = Guid.NewGuid();
        var at = DateTimeOffset.UtcNow;
        var pass = Guid.NewGuid().ToString("N");
        const string channel = "1796221893.12206379";
        object Row(string outcome, int seconds, string node = "google-voip", string call = channel) => new
        {
            contextid=context, classname="Sufficit.FastAGI.Service.Announcements.AnnouncementCallAudit",
            reference=pass+"-"+Guid.NewGuid().ToString("N")[..12], timestamp=at.AddSeconds(seconds),
            message="announcement-play-"+outcome, content=JsonSerializer.Serialize(new
            { AnnouncementId=id, NodeId=node, CallId=call, Outcome="announcement-play-"+outcome })
        };
        AnnouncementPass[] Read(params object[] rows) => AnnouncementHistory.Read(JsonSerializer.SerializeToElement(rows),
            context,"google-voip",[channel],at,at.AddSeconds(10));
        check(Read(Row("completed",8),Row("requested",0)) is [{Label:"Announcement playback completed",ElapsedSeconds:8}],
            "Announcement duration correlates request and completion within one pass");
        check(Read(Row("requested",0),Row("completed",1,"apoint-voip"),Row("completed",2,call:"foreign"),Row("completed",11))
            is [{Label:"Announcement requested, completion unconfirmed",ElapsedSeconds:null}],
            "Foreign channels, nodes and post-entry events cannot confirm playback");
        check(Read(Row("requested",0),Row("skipped",4),Row("completed",4)) is [{Label:"Announcement skipped by caller",ElapsedSeconds:null}],
            "A skipped announcement remains skipped when the script subsequently records completion");
    }
}
