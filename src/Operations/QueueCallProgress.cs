namespace Sufficit.Telephony.Panel.Operations;

public sealed record QueueCallProgress(string[] DialedExtensions, int DialedCount, string? ConnectedExtension,
    bool OfferObserved, bool Incomplete)
{
    public bool Valid() => DialedExtensions is { Length: <= 5 } &&
        DialedExtensions.Length == Math.Min(5, DialedCount) &&
        DialedExtensions.All(extension => extension is { Length: > 0 and <= 128 }) &&
        ConnectedExtension is null or { Length: > 0 and <= 128 };
}
