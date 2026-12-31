using Sufficit.Telephony.Panel;
using Sufficit.Telephony.Panel.Operations;

/// <summary>The queue page tells a quiet moment from a stopped reading, and finds extensions by name.</summary>
internal static class QueueFreshnessChecks
{
    public static void Run(Action<bool, string> check)
    {
        var now = DateTimeOffset.UtcNow; var context = Guid.NewGuid(); var endpoint = Guid.NewGuid();
        QueueBoardSample Sample(string node, int age, bool available = true, params QueueAgentPresence[] agents) =>
            new(node, context, new(context.ToString("N"), Guid.NewGuid().ToString("N"), now.AddSeconds(-age), true, false, [], [], agents), available, Guid.NewGuid());
        QueueFreshness? Of(params QueueBoardSample[] samples) => QueueFreshness.Build(samples, now);

        check(Of() is null, "Nothing is claimed before the first reading");
        var live = Of(Sample("a", 2), Sample("b", 6))!;
        check(live is { State: QueueFreshness.Live, Missing.Length: 0 } && live.Age(now) == 6, "The age is the one of the server furthest behind");
        check(live.Age(now.AddSeconds(9)) == 15 && live.Age(now.AddSeconds(-60)) == 0, "The age grows without a new reading and is never negative");
        check(Of(Sample("a", 2), Sample("b", 40)) is { State: QueueFreshness.Partial } partial && partial.Missing.SequenceEqual(["b"]) && partial.Age(now) == 2, "A server that stopped is named and does not age the others");
        check(Of(Sample("a", 2), new("b", Guid.Empty, null, false)) is { State: QueueFreshness.Partial }, "A server that never answered is missing");
        check(Of(Sample("a", 2), Sample("a", 2, available: false)) is { State: QueueFreshness.Stopped }, "One failed company is not hidden by the others of the same server");
        check(Of(Sample("a", 30), Sample("b", 50)) is { State: QueueFreshness.Stopped } stopped && stopped.OldestReading == now.AddSeconds(-30), "Stopped shows the most recent reading known");
        check(Of(new QueueBoardSample("a", Guid.Empty, null, false)) is { State: QueueFreshness.Stopped, OldestReading: null }, "Without any reading no time is invented");

        var names = new ExtensionNames([new() { Kind = EventsPanelCardKind.PEER, Label = "Recepção", Channels = ["^SIP/0000006001", "^PJSIP/" + endpoint.ToString("N")] }]);
        var agent = new QueueAgentPresence(context.ToString("N"), endpoint.ToString("N"), default, null, null, null, Monitored: false);
        int Found(string search, ExtensionNames? known) => QueueMonitorOverview.Build([Sample("a", 1, true, agent)], now, search, names: known).Agents.Length;
        check(Found("Recepção", names) == 1 && Found("recepcao", names) == 1 && Found("6001", names) == 1, "An extension without a device is found by name, with or without accents, and by number");
        check(Found("Vendas", names) == 0 && Found("Recepção", null) == 0 && Found(endpoint.ToString("N"), null) == 1, "Other names do not match; the identifier always does");
    }
}
