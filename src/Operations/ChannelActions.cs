using Sufficit.Blazor.UI.Components;
using Sufficit.Telephony.Monitor;
using Sufficit.Telephony.Panel.Localization;

namespace Sufficit.Telephony.Panel.Operations;

/// <summary>
/// Supervision and hang-up of one page: which action waits for confirmation, whether one is being sent and how it ended.
/// At most one confirmation is open, and a request is never repeated automatically. The block reasons here only decide
/// what the page offers; <see cref="OperationsAccess"/> authorizes every request again.
/// </summary>
public sealed class ChannelActions(PanelText text, PanelDiagnostics diagnostics, Func<ChannelActionScope> scope,
    Action<string, SUITone, int> notify, Func<Guid, string, TelephonyMonitorActionMode, Task> monitor, Func<ObservedResource, Task> hangup)
{
    private bool focusRequested;

    /// <summary>Channel whose supervision waits for confirmation.</summary>
    public ObservedResource? Pending { get; private set; }
    public TelephonyMonitorActionMode Mode { get; private set; }
    /// <summary>Channel whose termination waits for confirmation.</summary>
    public ObservedResource? HangupPending { get; private set; }
    /// <summary>Supervision requested on a board tile; its own dialog confirms and sends it.</summary>
    public BoardSupervisionAction? Board { get; private set; }
    public bool Busy { get; private set; }
    public string? Message { get; private set; }
    public PanelDiagnostic? Failure { get; private set; }

    public string? SupervisionBlockReason(ObservedResource row)
    {
        if (Busy) return "A supervision request is already in progress.";
        var current = scope();
        if (!current.HasSupervisor) return current.SupervisorFailed
            ? "Could not load your supervision extension. Reconnect and refresh to try again."
            : "Set your preferred extension in the portal to enable supervision.";
        if (current.Unrestricted) return null;
        return MonitorActionGuard.BlockReason(row, current.ContextOf(row), current.Connected, DateTimeOffset.UtcNow)
            ?? (current.MaySupervise(row) ? null : "Your account does not have supervision permission for this company.");
    }

    public string? HangupBlockReason(ObservedResource row)
    {
        if (Busy) return "A request is already in progress.";
        var current = scope();
        return ChannelHangupGuard.BlockReason(row, current.Permissions.Manager, current.Connected)
            ?? (current.Rows.Any(r => r.Id == row.Id && r.Node == row.Node && r.Key == row.Key
                && r.Details.GetValueOrDefault("uniqueid") == row.Details.GetValueOrDefault("uniqueid"))
                ? null : "The selected channel ended or changed. Refresh before trying again.");
    }

    public void Prepare(ObservedResource row, TelephonyMonitorActionMode mode)
    {
        HangupPending = null; Pending = row; Mode = mode; Message = null; focusRequested = true;
    }

    public void PrepareHangup(ObservedResource row)
    {
        if (HangupBlockReason(row) is not null) return;
        Pending = null; HangupPending = row; Message = null; focusRequested = true;
    }

    public void PrepareBoard(BoardSupervisionAction action) { Cancel(); Board = action; }
    public void CloseBoard() => Board = null;

    /// <summary>Closes the open confirmation. The board dialog stays: it does not depend on the page's filters.</summary>
    public void Cancel() { Pending = null; HangupPending = null; }

    /// <summary>The observation the actions were prepared on is gone: closes every confirmation and dialog.</summary>
    public void CancelAll() { Cancel(); Board = null; }

    /// <summary>Another company was selected: nothing of the previous one stays, including the last result.</summary>
    public void Reset() { CancelAll(); Message = null; }

    /// <summary>True once after a confirmation opened, so the page moves the focus to it a single time.</summary>
    public bool TakeFocusRequest()
    {
        var requested = focusRequested;
        focusRequested = false;
        return requested;
    }

    public async Task Confirm()
    {
        if (Busy || Pending is not { } target) return;
        Begin();
        try
        {
            var current = scope();
            if (current.Demo) { Notify("Demonstration: confirmation validated. No call was sent.", SUITone.Info, 8000); return; }
            await monitor(current.ContextOf(target), target.Id, Mode);
            Notify("Request accepted by the exchange. Answer your extension. This does not confirm audio is connected yet.", SUITone.Success, 10000);
        }
        catch (Exception e)
        {
            Failure = diagnostics.Report(e, "channel-supervision");
            Message = text[PanelDiagnostics.SupervisionMessage(e)] + text[" No automatic retry. If the response was lost, check your extension before retrying."];
            notify(Message, SUITone.Warning, 12000);
        }
        finally { Busy = false; }
    }

    public async Task ConfirmHangup()
    {
        if (HangupPending is not { } row || HangupBlockReason(row) is not null) return;
        Begin();
        try
        {
            if (scope().Demo) { notify(text["Demonstration: termination confirmed. No channel was ended."], SUITone.Info, 8000); return; }
            await hangup(row);
            notify(text["Channel termination accepted. Wait for the channel to disappear from the event stream."], SUITone.Success, 10000);
        }
        catch (Exception e)
        {
            Failure = diagnostics.Report(e, "channel-hangup");
            Notify("Channel termination was not confirmed. Refresh the channel status before trying again. No automatic retry.", SUITone.Warning, 12000);
        }
        finally { Busy = false; }
    }

    private void Begin() { Busy = true; Message = null; Failure = null; Cancel(); }
    private void Notify(string key, SUITone tone, int duration) { Message = text[key]; notify(Message, tone, duration); }
}
