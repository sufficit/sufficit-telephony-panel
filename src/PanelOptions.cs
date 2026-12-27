namespace Sufficit.Telephony.Panel;

/// <summary>
/// Addresses of the services the panel depends on, bound from the <c>Panel</c> configuration section.
/// Defaults are the production values, so an empty configuration behaves exactly as before.
/// </summary>
public sealed class PanelOptions
{
    public const string Section = "Panel";

    /// <summary>OpenID Connect authority; also the default for display pairing and impersonation.</summary>
    public string IdentityAuthority { get; set => field = Filled(value, field); } = "https://identity.sufficit.com.br/";

    /// <summary>Base address of the Endpoints API. Requests are sent as the signed-in user.</summary>
    public string EndpointsBaseAddress { get; set => field = Filled(value, field); } = "https://endpoints.sufficit.com.br/";

    /// <summary>Legacy SignalR hub, used only when <c>Telemetry:Socket</c> is not configured.</summary>
    public string EventsHubUrl { get; set => field = Filled(value, field); } = "https://eveo-apps.sufficit.com.br:26507/amihub";

    /// <summary>Management application the panel links to; the panel itself never configures a PBX.</summary>
    public string BlazorBaseAddress { get; set => field = Filled(value, field); } = "https://blazor.sufficit.com.br";

    /// <summary>
    /// Private address used to reach the metrics host while keeping its public hostname for TLS validation.
    /// Empty resolves the hostname normally.
    /// </summary>
    public string MetricsConnectAddress { get; set; } = "172.19.2.136";

    /// <summary>Space-separated origins allowed to embed <c>/board?embed=hermes</c>.</summary>
    public string FrameAncestors { get; set; } =
        "https://chatwoot.sufficit.com.br https://chat.sufficit.com.br https://hermes.sufficit.com.br https://eveo-chatwoot.sufficit.com.br";

    public static PanelOptions From(IConfiguration? configuration) =>
        configuration?.GetSection(Section).Get<PanelOptions>() ?? new();

    public Uri Endpoints(string path) => new(new Uri(Slash(EndpointsBaseAddress)), path);
    public string Identity(string path) => Slash(IdentityAuthority) + path.TrimStart('/');
    public string Blazor(string path) => BlazorBaseAddress.TrimEnd('/') + "/" + path.TrimStart('/');
    public string FramePolicy => "frame-ancestors " + FrameAncestors.Trim();

    // An empty configuration value keeps the default instead of failing validation.
    private static string Filled(string? value, string current) => string.IsNullOrWhiteSpace(value) ? current : value;
    private static string Slash(string value) => value.TrimEnd('/') + "/";

    /// <summary>Fails the start with a readable message instead of a broken request at first use.</summary>
    public PanelOptions Validate()
    {
        Absolute(IdentityAuthority, nameof(IdentityAuthority));
        Absolute(EndpointsBaseAddress, nameof(EndpointsBaseAddress));
        Absolute(EventsHubUrl, nameof(EventsHubUrl));
        Absolute(BlazorBaseAddress, nameof(BlazorBaseAddress));
        if (MetricsConnectAddress.Length > 0 && !System.Net.IPAddress.TryParse(MetricsConnectAddress, out _))
            throw new InvalidOperationException($"{Section}:{nameof(MetricsConnectAddress)} must be an IP address or empty.");
        var origins = FrameAncestors.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (origins.Length == 0) throw new InvalidOperationException($"{Section}:{nameof(FrameAncestors)} must list at least one origin.");
        foreach (var origin in origins)
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.AbsolutePath != "/" || origin.EndsWith('/'))
                throw new InvalidOperationException($"{Section}:{nameof(FrameAncestors)} accepts only https origins without a path.");
        return this;
    }

    private static void Absolute(string value, string name)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException($"{Section}:{name} must be an absolute https address.");
    }
}
