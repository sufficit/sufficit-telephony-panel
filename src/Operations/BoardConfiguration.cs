namespace Sufficit.Telephony.Panel.Operations;

public sealed record BoardConfiguration
{
    public int Schema { get; init; } = 1;
    public string Revision { get; init; } = "";
    public bool ShowUnmatched { get; init; } = true;
    public bool RetainSeenResources { get; init; } = true;
    public DateTimeOffset? UpdatedAt { get; init; }
    public BoardRule[] Rules { get; init; } = [];

    public void Validate()
    {
        if (Schema != 1 || Rules is null || Rules.Length > 100)
            throw new InvalidOperationException("Up to 100 rules are allowed in this version.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (Rules.Sum(r => r?.Patterns?.Length ?? 0) > 512)
            throw new InvalidOperationException("Use up to 512 identifiers across all rules.");
        foreach (var rule in Rules)
        {
            if (rule is null || !Guid.TryParseExact(rule.Id, "N", out _) || rule.Id[12] != '7' || !ids.Add(rule.Id))
                throw new InvalidOperationException("Each rule must have a unique UUIDv7 identifier without hyphens.");
            if (string.IsNullOrWhiteSpace(rule.Label) || rule.Label.Length > 80 || rule.Label.Any(char.IsControl))
                throw new InvalidOperationException("Enter a name of up to 80 characters for each rule.");
            if (rule.Kind is not ("trunk" or "peer" or "hidden"))
                throw new InvalidOperationException("Choose Trunk, Extension or Hide from board.");
            if (rule.Node is null || rule.Node.Length > 100 || rule.Node.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)))
                throw new InvalidOperationException("The server must be its exact identifier, without spaces.");
            if (rule.Patterns is null || rule.Patterns.Length is < 1 or > 64)
                throw new InvalidOperationException("Enter 1 to 64 identifiers per rule, one per line.");
            foreach (var pattern in rule.Patterns)
            {
                if (string.IsNullOrWhiteSpace(pattern) || pattern.Length > 160 || pattern.Any(char.IsWhiteSpace)
                    || pattern.Any(char.IsControl) || !pattern.Contains('/') || pattern.EndsWith('/')
                    || pattern.Contains('?') || pattern.Contains('[') || pattern.Contains(']')
                    || (pattern.Contains('*') && (pattern.IndexOf('*') != pattern.Length - 1 || pattern.Length < 7 || pattern[^2] == '/')))
                    throw new InvalidOperationException("Use identifiers such as PJSIP/extension or explicit prefixes such as SIP/in-dtr-*. Only a trailing * is allowed.");
            }
        }
    }
}
