namespace Sufficit.Telephony.Panel.Operations;

/// <summary>
/// Keeps the address bar in step with the board filters without reacting to its own navigations. Changes are only
/// requested during an event and written once after the render; a location change the writer itself caused is
/// recognized and ignored, any other one (back, forward, a pasted link) must be applied to the filters.
/// </summary>
public sealed class BoardUrlWriter
{
    private bool pending, replace;
    private string lastWritten = "";

    /// <summary>False until the initial address was applied and again after disposal; nothing is written meanwhile.</summary>
    public bool Ready { get; set; }

    /// <summary><paramref name="replaceEntry"/> keeps typing in a filter from filling the browser history.</summary>
    public void Request(bool replaceEntry = false)
    {
        if (!Ready) return;
        pending = true; replace = replaceEntry;
    }

    /// <summary>The navigation to perform now, or null when nothing was requested or the address is already right.</summary>
    public (string Uri, bool Replace)? Take(string current, Func<string> target)
    {
        if (!pending || !Ready) return null;
        pending = false;
        var uri = target();
        if (uri == current) return null;
        lastWritten = uri;
        return (uri, replace);
    }

    /// <summary>True when the location change must be ignored: the writer is not ready or it wrote that address itself.</summary>
    public bool Ignore(string location)
    {
        if (Ready && location != lastWritten) return false;
        lastWritten = "";
        return true;
    }
}
