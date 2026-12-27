using Sufficit.Telephony.Panel.Operations;

static class BoardUrlWriterChecks
{
    public static void Run(Action<bool, string> check)
    {
        var writer = new BoardUrlWriter();
        var computed = 0;
        string Target() { computed++; return "/board?q=6001"; }

        writer.Request();
        check(writer.Take("/board", Target) is null && computed == 0, "Nothing is written before the initial address was applied");
        check(writer.Ignore("/board?q=x"), "Location changes are ignored until the writer is ready");

        writer.Ready = true;
        check(writer.Take("/board", Target) is null && computed == 0, "A request made before readiness is not remembered");
        writer.Request();
        check(writer.Take("/board", Target) is ("/board?q=6001", false), "A requested change is written once, as a new history entry");
        check(writer.Take("/board", Target) is null && computed == 1, "Without a new request nothing is written or computed again");
        check(writer.Ignore("/board?q=6001"), "The writer's own navigation is not applied back to the filters");
        check(!writer.Ignore("/board?q=6001"), "The same address reached again by the user (back, forward) is applied");
        check(!writer.Ignore("/board?q=other"), "A foreign navigation is applied");

        writer.Request(replaceEntry: true);
        check(writer.Take("/board", Target) is ("/board?q=6001", true), "Typing replaces the current history entry");
        writer.Request();
        check(writer.Take("/board?q=6001", Target) is null, "An address that is already right is not navigated to");

        writer.Request();
        writer.Ready = false;
        check(writer.Take("/board", Target) is null, "Nothing is written after disposal");
    }
}
