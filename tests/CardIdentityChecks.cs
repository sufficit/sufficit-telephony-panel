using Sufficit.Telephony.Panel;
using Sufficit.Telephony.Panel.Operations;

/// <summary>Two replicas of one queue are equal by content; they must stay two cards even when their hash codes coincide.</summary>
static class CardIdentityChecks
{
    private sealed class SameHashCard : EventsPanelCardInfo { public override int GetHashCode() => 1; }

    public static void Run(Action<bool, string> check)
    {
        EventsPanelCardInfo Replica() => new SameHashCard { Label = "Support", Kind = EventsPanelCardKind.QUEUE, Channels = ["queue:a:b"] };
        var first = Replica(); var second = Replica();
        check(first.Equals(second) && first.GetHashCode() == second.GetHashCode(), "The replicas collide");
        var projection = new QueueBoardProjection();
        projection.ByCard.Add(first, []); projection.ByCard.Add(second, []);
        check(projection.ByCard.Count == 2, "The queue projection keeps both replicas");
        var observation = new AuthorizedObservation();
        observation.AddQueue(projection);
        check(observation.ByCard.Count == 2, "The observation keeps both replicas");
        observation.CardContexts[first] = Guid.NewGuid(); observation.CardContexts[second] = Guid.NewGuid();
        check(observation.CardContexts.Count == 2 && observation.CardContexts[first] != observation.CardContexts[second], "Each replica keeps its own company");
    }
}
