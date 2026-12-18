namespace Sufficit.Telephony.Panel.Operations;

public sealed record EndpointContact(string Revision, string? Login, string? Node, string? Address, string? ViaAddress,
    int? ViaPort, string? Line, string? UserAgent, DateTimeOffset UpdatedAt, DateTimeOffset ExpiresAt)
{
    public string? Via => ViaAddress is not { Length: > 0 } host ? null
        : ViaPort is not > 0 ? host : host.Contains(':') ? $"[{host}]:{ViaPort}" : $"{host}:{ViaPort}";
}
