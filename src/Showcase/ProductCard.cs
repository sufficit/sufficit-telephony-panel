namespace Sufficit.Telephony.Panel.Showcase;

/// <summary>One Sufficit product advertised on the sign-in page, as listed by the landing pages service.</summary>
public sealed record ProductCard(string Key, string Title, string Summary, string Url);
