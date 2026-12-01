namespace Sufficit.Telephony.Panel.Showcase;

/// <summary>Body of <c>GET /api/public/showcase</c> on the landing pages service.</summary>
public sealed record ProductShowcaseResponse(IReadOnlyList<ProductCard>? Pages);
