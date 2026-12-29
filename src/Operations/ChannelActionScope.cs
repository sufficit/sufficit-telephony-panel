using Sufficit.Identity.Authorization;

namespace Sufficit.Telephony.Panel.Operations;

/// <summary>What the page currently shows and may do, read at the moment an action is offered or confirmed.</summary>
/// <param name="Demo">Development preview: confirmations are validated and nothing is sent.</param>
/// <param name="Unrestricted">Development preview without the diagnostic scenario: every channel may be supervised.</param>
public sealed record ChannelActionScope(bool Demo, bool Unrestricted, bool Connected, CurrentAuthorization Permissions, Guid? Context,
    bool HasSupervisor, bool SupervisorFailed, ObservedResource[] Rows)
{
    /// <summary>The selected company, or the one the channel itself reports when none is selected.</summary>
    public Guid ContextOf(ObservedResource row) => Context ?? (Guid.TryParse(row.Account, out var id) ? id : Guid.Empty);
    public bool MaySupervise(ObservedResource row) => Permissions.CanRead(ContextOf(row)) && Permissions.CanMonitor(ContextOf(row));
}
