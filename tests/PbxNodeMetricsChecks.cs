using System.Text.Json;
using Sufficit.Telephony.Panel.Monitoring;

/// <summary>PBX node metrics: a missing, stale, failed or ambiguous sample is never shown as a value.</summary>
static class PbxNodeMetricsChecks
{
    public static void Run(Action<bool, string> Check)
    {
        var now = DateTimeOffset.UtcNow;
        object Row(string name, string value, string node = "apoint-voip") => new { metric = new Dictionary<string,string> { ["__name__"] = name, ["node"] = node }, value = new object[] { now.ToUnixTimeSeconds(), value } };
        PbxNodesSnapshot Snapshot(params object[] rows)
        {
            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new { data = new { result = rows } }));
            return PbxNodeMetrics.Parse(doc.RootElement, now);
        }
        var healthy = Row("sufficit_pbx_collection_healthy", "1");
        var fresh = Row("sufficit_pbx_sample_timestamp_seconds", (now.ToUnixTimeSeconds() - 30).ToString());
        var calls = Row("sufficit_pbx_active_calls", "0");
        var valid = Snapshot(healthy, fresh, calls);
        Check(valid.Nodes.Count == 4, "Expected nodes present even when series missing");
        const string alpha = "eveo-alpha-voip";
        var alphaSnapshot = Snapshot(Row("sufficit_pbx_collection_healthy", "1", alpha),
            Row("sufficit_pbx_sample_timestamp_seconds", now.ToUnixTimeSeconds().ToString(), alpha),
            Row("sufficit_pbx_active_calls", "2", alpha), Row("sufficit_ami_observation_up", "1", alpha),
            Row("sufficit_pbx_active_calls", "5", "unlisted-voip"));
        Check(alphaSnapshot.Nodes.Single(n => n.Id == alpha) is { Name: "Eveo Alpha", Fresh: true, Calls: 2, AmiUp: true },
            "Alpha has independent AMI and operational readings");
        Check(alphaSnapshot.Nodes.Single(n => n.Id == "eveo-voip") is { Name: "Eveo", Calls: null }
            && alphaSnapshot.Nodes.All(n => n.Id != "unlisted-voip"), "Alpha stays distinct from Eveo and unknown nodes stay excluded");
        Check(valid.Nodes[0].Fresh && valid.Nodes[0].Calls == 0, "Observed zero remains zero");
        Check(!valid.Nodes[1].Fresh && valid.Nodes[1].Calls is null, "Missing node not fabricated as zero");
        Check(Snapshot(healthy, calls).Nodes[0].Calls is null, "No timestamp means no operational values");
        Check(Snapshot(healthy, Row("sufficit_pbx_sample_timestamp_seconds", (now.ToUnixTimeSeconds()-141).ToString()), calls).Nodes[0].Calls is null, "Stale sample hidden");
        Check(Snapshot(Row("sufficit_pbx_collection_healthy", "0"), fresh, calls).Nodes[0].Calls is null, "Failed collection hidden");
        Check(Snapshot(healthy, fresh, Row("sufficit_pbx_active_calls", "NaN")).Nodes[0].Calls is null, "NaN hidden");
        Check(Snapshot(healthy, fresh, calls, calls).Nodes[0].Calls is null, "Ambiguous duplicate series fail closed");
        Check(Snapshot(healthy, fresh).Nodes[0].AmiUp is null, "AMI missing is not a disconnected assertion");
    }
}
