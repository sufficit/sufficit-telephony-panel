namespace Sufficit.Telephony.Panel.Operations;

/// <summary>Queue events identify an extension by its endpoint id; people know its number and description.</summary>
public sealed class ExtensionNames
{
    public static readonly ExtensionNames Empty = new([]);
    private readonly Dictionary<Guid, string> names = [];

    public ExtensionNames(IEnumerable<EventsPanelCardInfo> cards)
    {
        foreach (var card in cards.Where(c => c.Kind == EventsPanelCardKind.PEER))
        {
            var name = new OperatorTile("", card.Label ?? "", "", card.Kind, []) { Keys = [.. card.Channels] }.DisplayTitle;
            if (string.IsNullOrWhiteSpace(name)) continue;
            foreach (var id in card.Channels.Select(EndpointContactTarget.CanonicalId).Where(id => id != Guid.Empty)) names.TryAdd(id, name);
        }
    }

    /// <summary>Queue controller queues name an extension by its endpoint id, which nobody recognises.</summary>
    public static bool IsId(string extension) => Guid.TryParseExact(extension, "N", out _);

    /// <summary>The known name, or the value itself: an extension that left the catalogue keeps its identifier.</summary>
    public string this[string extension] => Guid.TryParseExact(extension, "N", out var id) && names.TryGetValue(id, out var name) ? name : extension;
}
