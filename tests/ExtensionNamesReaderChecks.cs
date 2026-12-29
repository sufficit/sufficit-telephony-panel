using Sufficit.Telephony.Panel;
using Sufficit.Telephony.Panel.Operations;

static class ExtensionNamesReaderChecks
{
    public static async Task Run(Action<bool, string> check)
    {
        var clock = new FakeClock(); var id = Guid.NewGuid(); var company = Guid.NewGuid();
        var reads = 0; var label = "Reception"; Exception? failure = null;
        using var reader = new ExtensionNamesReader((_, _) =>
        {
            reads++;
            return failure is null ? Task.FromResult<EventsPanelCardInfo[]>([new() { Kind = EventsPanelCardKind.PEER, Label = label, Channels = ["^SIP/0000006001", $"^PJSIP/{id:N}"] }])
                : Task.FromException<EventsPanelCardInfo[]>(failure);
        }, clock);
        async Task<string> Name() => (await reader.Read(company, default))[id.ToString("N")];

        check(await Name() == "6001 · Reception" && await Name() == "6001 · Reception" && reads == 1, "Parts of a page share one read");
        clock.Now += TimeSpan.FromSeconds(61); label = "Front desk";
        check(await Name() == "6001 · Front desk" && reads == 2, "A renamed extension appears after the interval");
        clock.Now += TimeSpan.FromSeconds(61); failure = new HttpRequestException();
        check(await Name() == "6001 · Front desk" && await Name() == "6001 · Front desk" && reads == 3, "A failure keeps the names and is not repeated at once");
        clock.Now += TimeSpan.FromSeconds(61); failure = new UnauthorizedAccessException();
        check(await Name() == id.ToString("N"), "Lost access drops the names");
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        try { await reader.Read(Guid.NewGuid(), cancelled.Token); check(false, "Cancelled read answered"); }
        catch (OperationCanceledException) { check(true, "A closed page stops waiting"); }
    }
}
