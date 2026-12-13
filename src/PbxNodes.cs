namespace Sufficit.Telephony.Panel;

internal static class PbxNodes
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["apoint-voip"] = "Apoint",
        ["eveo-voip"] = "Eveo",
        ["google-voip"] = "Google",
        ["eveo-alpha-voip"] = "Eveo Alpha"
    };

    internal static IEnumerable<string> Ids => Names.Keys;
    internal static string DisplayName(string id) => Names[id];
    internal static bool Contains(string id) => Names.ContainsKey(id);

    internal static string NormalizeId(string node)
    {
        const string suffix = ".sufficit.com.br";
        var id = node.EndsWith(suffix, StringComparison.Ordinal) ? node[..^suffix.Length] : node;
        var candidate = id + "-voip";
        return Names.ContainsKey(candidate) ? candidate : id;
    }
}
