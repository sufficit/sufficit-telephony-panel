namespace Sufficit.Telephony.Panel.Operations;

/// <summary>One extension across all PBX nodes and devices. Never derive ownership from a display number.</summary>
public sealed record EndpointContactTarget(Guid ContextId, Guid EndpointId)
{
    public static EndpointContactTarget? From(OperatorTile tile, Guid? context)
    {
        if (tile.Kind != EventsPanelCardKind.PEER) return null;
        var ids = tile.Keys.Select(CanonicalId).Where(id => id != Guid.Empty).Distinct().ToArray();
        if (ids.Length != 1 || tile.Rows.Where(r => r.Kind == "peer").Select(r => CanonicalId(r.Key))
            .Any(id => id != Guid.Empty && id != ids[0])) return null;
        var owners = tile.Rows.Select(r => Guid.TryParse(r.Account, out var id) ? id : Guid.Empty)
            .Append(context ?? Guid.Empty).Append(tile.ContextId ?? Guid.Empty).Where(id => id != Guid.Empty).Distinct().ToArray();
        return owners.Length == 1 ? new(owners[0], ids[0]) : null;
    }

    internal static Guid CanonicalId(string pattern)
    {
        var key = pattern.TrimStart('^').TrimEnd('$');
        if (!key.StartsWith("PJSIP/", StringComparison.Ordinal)) return Guid.Empty;
        var id = key[6..];
        if (id.StartsWith("wss-", StringComparison.OrdinalIgnoreCase)) id = id[4..];
        else if (id.EndsWith("-wss", StringComparison.OrdinalIgnoreCase)) id = id[..^4];
        return Guid.TryParseExact(id, "N", out var guid) ? guid : Guid.Empty;
    }
}
