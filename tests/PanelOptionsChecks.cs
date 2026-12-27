using Microsoft.Extensions.Configuration;
using Sufficit.Telephony.Panel;

static class PanelOptionsChecks
{
    private static PanelOptions From(params (string Key, string? Value)[] values) => PanelOptions.From(new ConfigurationBuilder()
        .AddInMemoryCollection(values.ToDictionary(v => "Panel:" + v.Key, v => v.Value)).Build());

    private static bool Refused(Func<PanelOptions> options)
    {
        try { options().Validate(); return false; }
        catch (InvalidOperationException) { return true; }
    }

    public static void Run(Action<bool, string> check)
    {
        var defaults = PanelOptions.From(null).Validate();
        check(defaults.Endpoints("telephony/panel/contexts").AbsoluteUri == "https://endpoints.sufficit.com.br/telephony/panel/contexts",
            "Default Endpoints address is the production API");
        check(defaults.Identity("/connect/token") == "https://identity.sufficit.com.br/connect/token", "Identity paths join without a double slash");
        check(defaults.Blazor("pages/telephony/queue") == "https://blazor.sufficit.com.br/pages/telephony/queue", "Blazor links join without a double slash");
        check(defaults.FramePolicy.StartsWith("frame-ancestors https://", StringComparison.Ordinal) && !defaults.FramePolicy.Contains('*'),
            "Default frame policy lists explicit origins only");

        var lab = From(("EndpointsBaseAddress", "https://lab.example/api"), ("BlazorBaseAddress", "https://lab.example/"),
            ("MetricsConnectAddress", ""), ("PathBase", "/telephony-panel")).Validate();
        check(lab.Endpoints("telephony/x").AbsoluteUri == "https://lab.example/api/telephony/x", "A base address with a path keeps its path");
        check(lab.Blazor("/pages") == "https://lab.example/pages", "Trailing and leading slashes are normalized");
        check(lab.MetricsConnectAddress.Length == 0, "An empty metrics address selects normal name resolution");
        check(lab.IdentityAuthority == defaults.IdentityAuthority, "Unrelated Panel keys do not disturb the defaults");
        check(From(("IdentityAuthority", "")).Validate().IdentityAuthority == defaults.IdentityAuthority, "An empty address keeps the default");

        check(Refused(() => From(("EndpointsBaseAddress", "http://endpoints.example/"))), "Plain http upstream is refused at start");
        check(Refused(() => From(("IdentityAuthority", "identity.example"))), "A relative authority is refused at start");
        check(Refused(() => From(("MetricsConnectAddress", "metrics.example"))), "The metrics connect address must be an IP");
        check(Refused(() => From(("FrameAncestors", "*"))), "A wildcard frame ancestor is refused");
        check(Refused(() => From(("FrameAncestors", "https://chat.example/path"))), "A frame ancestor with a path is refused");
        check(Refused(() => From(("FrameAncestors", "http://chat.example"))), "A plain http frame ancestor is refused");
        check(Refused(() => From(("FrameAncestors", " "))), "An empty frame ancestor list is refused");
    }
}
