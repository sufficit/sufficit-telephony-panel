using Microsoft.AspNetCore.WebUtilities;
using Sufficit.Telephony.Panel.Security;

namespace Sufficit.Telephony.Panel;

/// <summary>Which area of the panel an address names, and the outcome of a sign-in it may carry.</summary>
public sealed class PanelLocation(string address)
{
    private readonly Uri uri = new(address);
    private bool Ends(string path) => uri.AbsolutePath.TrimEnd('/').EndsWith(path, StringComparison.Ordinal);
    private bool Has(string text) => address.Contains(text, StringComparison.Ordinal);
    private string? Query(string name) => QueryHelpers.ParseQuery(uri.Query).TryGetValue(name, out var value) ? value.ToString() : null;

    /// <summary>The dedicated board, without the panel's header and footer.</summary>
    public bool Board => Ends("/board");
    public bool HermesEmbed => Board && HermesBoard.Context(address).HasValue;
    public bool Queues => Ends("/queues");
    /// <summary>Legacy ?area=infrastructure links keep working; the canonical address is /infrastructure.</summary>
    public bool Infrastructure => Ends("/infrastructure") || Has("area=infrastructure");
    public bool Live => !Queues && !Infrastructure && !Board;
    /// <summary>The operation board inside the live area.</summary>
    public bool LiveBoard => Live && Query("tab") is null or "" or "board";
    public bool LoginDenied => Has("login=denied");
    public bool LoginFailed => Has("login=failed") || Has("login=kept");
    /// <summary>Company in the address, when it is a valid one.</summary>
    public Guid? Context => Guid.TryParse(Query("contextid"), out var id) && id != Guid.Empty ? id : null;
}
