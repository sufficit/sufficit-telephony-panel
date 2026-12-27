using System.Net.Http.Json;

namespace Sufficit.Telephony.Panel.Showcase;

/// <summary>
/// Public list of Sufficit product pages, owned by the landing pages service. Read at most once
/// every five minutes for all visitors; a failure shows no cards and never blocks the sign-in page.
/// </summary>
public sealed class ProductShowcase(IHttpClientFactory clients, TimeProvider time, string? baseAddress = null)
{
    public const string ClientName = "showcase";
    public const string DefaultBaseAddress = "https://landing.sufficit.com.br";
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    private readonly Uri _address = new(new Uri(baseAddress is { Length: > 0 } ? baseAddress : DefaultBaseAddress), "/api/public/showcase");
    /// <summary>Scheme and host of the service, the only external origin product icons may come from.</summary>
    public string Origin => _address.GetLeftPart(UriPartial.Authority);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IReadOnlyList<ProductCard> _cards = [];
    private DateTimeOffset _readAt = DateTimeOffset.MinValue;

    public async Task<IReadOnlyList<ProductCard>> Cards(CancellationToken cancellationToken)
    {
        if (time.GetUtcNow() - _readAt < Lifetime) return _cards;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (time.GetUtcNow() - _readAt < Lifetime) return _cards;
            _cards = await Read(cancellationToken);
            _readAt = time.GetUtcNow();
            return _cards;
        }
        finally { _gate.Release(); }
    }

    private async Task<IReadOnlyList<ProductCard>> Read(CancellationToken cancellationToken)
    {
        try
        {
            using var client = clients.CreateClient(ClientName);
            var response = await client.GetFromJsonAsync<ProductShowcaseResponse>(_address, cancellationToken);
            return (response?.Pages ?? [])
                .Where(card => !string.IsNullOrWhiteSpace(card.Title) && IsHttps(card.Url))
                .Select(card => card with
                {
                    Url = card.Url + (card.Url.Contains('?') ? "&" : "?") + "utm_source=sufficit-telephony-panel&utm_medium=product-card",
                    Icon = IsHttps(card.Icon) ? card.Icon : null
                })
                .ToList();
        }
        catch (Exception error) when (error is HttpRequestException or System.Text.Json.JsonException or NotSupportedException
            || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return [];
        }
    }

    private static bool IsHttps(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps;
}
