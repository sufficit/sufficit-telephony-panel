using Sufficit.Telephony.Panel;

/// <summary>Addresses the panel answers to, including the legacy ones that must keep working.</summary>
static class PanelLocationChecks
{
    public static void Run(Action<bool, string> check)
    {
        PanelLocation At(string path) => new("https://panel.example/" + path);
        check(At("").Live && At("").LiveBoard && At("?tab=board").LiveBoard, "The root is the operation board");
        check(At("?tab=extensions") is { Live: true, LiveBoard: false }, "Another tab is live telephony");
        check(At("queues?tab=board") is { Queues: true, Live: false, LiveBoard: false }, "The queue area");
        check(At("queues/").Queues && At("board/").Board, "A trailing slash is ignored");
        check(At("infrastructure") is { Infrastructure: true, Live: false } && At("?area=infrastructure") is { Infrastructure: true, Live: false }, "The infrastructure area and its legacy link");
        var context = Guid.NewGuid();
        check(At($"board?contextid={context:D}") is { Board: true, Live: false, HermesEmbed: false }, "The dedicated board");
        check(At($"board?embed=hermes&contextid={context:D}").HermesEmbed && !At($"?embed=hermes&contextid={context:D}").HermesEmbed, "Only the board can be embedded");
        check(At($"?contextid={context:D}").Context == context && At("?contextid=x").Context is null && At($"?contextid={Guid.Empty:D}").Context is null, "Only a valid company is used");
        check(At("?login=denied") is { LoginDenied: true, LoginFailed: false }, "Denied sign-in");
        check(At("?login=failed").LoginFailed && At("?login=kept") is { LoginFailed: true, LoginDenied: false }, "Failed sign-in");
    }
}
