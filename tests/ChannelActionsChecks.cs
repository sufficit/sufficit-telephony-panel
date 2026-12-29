using System.Collections.Immutable;
using Microsoft.Extensions.Logging.Abstractions;
using Sufficit.Blazor.UI.Components;
using Sufficit.Identity.Authorization;
using Sufficit.Telephony.Monitor;
using Sufficit.Telephony.Panel;
using Sufficit.Telephony.Panel.Localization;
using Sufficit.Telephony.Panel.Operations;

/// <summary>Supervision and hang-up of the live page: one confirmation at a time, one request at a time, no retry.</summary>
static class ChannelActionsChecks
{
    public static async Task Run(Action<bool, string> check)
    {
        var now = DateTimeOffset.UtcNow;
        var own = Guid.NewGuid(); var other = Guid.NewGuid();
        ObservedResource Call(string id, Guid account) => new(id, "eveo", "call", "PJSIP/6001-000000ab", "Up", "", "", account.ToString("N"), now, now,
            new Dictionary<string, string> { ["uniqueid"] = "1.1" });
        var row = Call("a", own);
        var manager = new CurrentAuthorization(true, [], []);
        var monitor = new CurrentAuthorization(false, ImmutableHashSet.Create(own, other), ImmutableHashSet.Create(own));
        var scope = new ChannelActionScope(false, false, true, manager, null, true, false, [row]);
        var toasts = new List<(string Message, SUITone Tone, int Duration)>();
        var sent = new List<(Guid Context, string Channel, TelephonyMonitorActionMode Mode)>();
        var ended = new List<string>();
        var answer = Task.CompletedTask;
        var text = new PanelText(); text.SetLanguage("en");
        var actions = new ChannelActions(text, new PanelDiagnostics(NullLogger<PanelDiagnostics>.Instance, TimeProvider.System), () => scope,
            (message, tone, duration) => toasts.Add((message, tone, duration)),
            (context, channel, mode) => { sent.Add((context, channel, mode)); return answer; }, channel => { ended.Add(channel.Id); return answer; });

        // What the page offers.
        check(actions.SupervisionBlockReason(row) is null && actions.HangupBlockReason(row) is null, "A manager may supervise and end an observed call");
        var full = scope;
        scope = full with { HasSupervisor = false };
        check(actions.SupervisionBlockReason(row) is "Set your preferred extension in the portal to enable supervision.", "A missing extension asks to set one");
        scope = full with { HasSupervisor = false, SupervisorFailed = true };
        check(actions.SupervisionBlockReason(row)!.StartsWith("Could not load your supervision extension."), "A failed read is not reported as a missing extension");
        scope = full with { Permissions = monitor };
        check(actions.SupervisionBlockReason(row) is null, "A supervisor may supervise the granted company");
        check(actions.SupervisionBlockReason(Call("b", other)) is "Your account does not have supervision permission for this company.", "Reading a company does not grant supervision");
        check(actions.HangupBlockReason(row) is "Only managers can end a channel.", "Supervision does not grant hang-up");
        scope = full with { Context = other };
        check(actions.SupervisionBlockReason(row) is "The channel belongs to another company.", "The selected company wins over the one the channel reports");
        scope = full with { Unrestricted = true, Connected = false };
        check(actions.SupervisionBlockReason(row) is null, "The preview does not require a connection");
        scope = full with { Rows = [row with { Details = new Dictionary<string, string> { ["uniqueid"] = "2.2" } }] };
        check(actions.HangupBlockReason(row)!.StartsWith("The selected channel ended or changed."), "Another call on the same channel name is not the selected one");
        actions.PrepareHangup(row);
        check(actions.HangupPending is null && !actions.TakeFocusRequest(), "A blocked hang-up opens no confirmation");
        scope = full;

        // One confirmation at a time.
        actions.Prepare(row, TelephonyMonitorActionMode.Whisper);
        check(actions.Pending == row && actions.TakeFocusRequest() && !actions.TakeFocusRequest(), "Opening a confirmation asks for the focus once");
        actions.PrepareHangup(row);
        check(actions.Pending is null && actions.HangupPending == row, "Hang-up replaces the supervision confirmation");
        actions.Prepare(row, TelephonyMonitorActionMode.Whisper);
        check(actions.Pending == row && actions.HangupPending is null, "Supervision replaces the hang-up confirmation");
        var board = new BoardSupervisionAction(new OperatorTile("t", "6001", "eveo", EventsPanelCardKind.PEER, [row]), TelephonyMonitorActionMode.Listen, false);
        actions.PrepareBoard(board);
        check(actions.Pending is null && actions.Board == board, "The board dialog replaces the page's confirmation");
        actions.Prepare(row, TelephonyMonitorActionMode.Whisper); actions.Cancel();
        check(actions.Pending is null && actions.Board == board, "Cancelling a confirmation keeps the board dialog");
        actions.CancelAll();
        check(actions.Board is null, "Losing the observation closes the board dialog");

        // One request at a time.
        await actions.Confirm(); await actions.ConfirmHangup();
        check(sent.Count == 0 && ended.Count == 0, "Nothing is sent without a confirmation");
        var gate = new TaskCompletionSource(); answer = gate.Task;
        actions.Prepare(row, TelephonyMonitorActionMode.Whisper);
        var confirming = actions.Confirm();
        check(actions.Busy && actions.Pending is null && sent.SequenceEqual([(own, "a", TelephonyMonitorActionMode.Whisper)]), "The confirmed channel is sent once, for its own company");
        check(actions.SupervisionBlockReason(row) is not null && actions.HangupBlockReason(row) is not null, "Every action is blocked while one is being sent");
        actions.Prepare(row, TelephonyMonitorActionMode.Listen); await actions.Confirm();
        check(sent.Count == 1, "A second confirmation is not sent while the first one runs");
        actions.Cancel(); gate.SetResult(); await confirming;
        check(!actions.Busy && actions.Failure is null && toasts.Single() is { Tone: SUITone.Success, Duration: 10000 }, "An accepted request is confirmed by toast");

        // Failures.
        answer = Task.FromException(new InvalidOperationException("Wait 15 seconds before starting another monitoring session."));
        actions.Prepare(row, TelephonyMonitorActionMode.Listen); await actions.Confirm();
        check(!actions.Busy && actions.Pending is null && sent.Count == 2, "A refused request is not repeated");
        check(actions.Failure is { Category: nameof(InvalidOperationException) } && actions.Message!.StartsWith("Wait 15 seconds") && actions.Message.Contains("No automatic retry"),
            "A refusal of the panel keeps its reason and gets a reference");
        check(toasts.Last() is { Tone: SUITone.Warning, Duration: 12000 }, "A failure is also announced by toast");
        actions.PrepareHangup(row);
        check(actions.Message is null, "Preparing another action clears the previous result");
        await actions.ConfirmHangup();
        check(ended.Count == 1 && actions.Message!.StartsWith("Channel termination was not confirmed."), "An unconfirmed termination is reported as unconfirmed");
        actions.Reset();
        check(actions.Message is null, "Another selection drops the last result");
        answer = Task.CompletedTask;
        actions.PrepareHangup(row); scope = full with { Rows = [] }; await actions.ConfirmHangup();
        check(ended.Count == 1, "A channel that ended before the confirmation is not sent");
        scope = full; await actions.ConfirmHangup();
        check(ended.Count == 2 && actions.Message is null && toasts.Last() is { Tone: SUITone.Success }, "An accepted termination is confirmed only by toast");

        // Preview.
        scope = full with { Demo = true };
        actions.Prepare(row, TelephonyMonitorActionMode.Listen); await actions.Confirm();
        actions.PrepareHangup(row); await actions.ConfirmHangup();
        check(sent.Count == 2 && ended.Count == 2 && !actions.Busy && toasts.TakeLast(2).All(t => t is { Tone: SUITone.Info, Duration: 8000 }), "The preview never sends");
    }
}
