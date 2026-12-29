namespace Sufficit.Telephony.Panel.Operations;

/// <summary>What the page does at each point of <see cref="LiveObservationSession"/>; the session knows no markup, tab or filter.</summary>
public interface ILiveObservationView
{
    /// <summary>Paint what is known so far; the load goes on.</summary>
    void Changed();
    /// <summary>Permissions and company are settled: leave the areas they do not cover.</summary>
    void AccessResolved();
    /// <summary>The portfolio's companies were read again or changed: close what was open on one of them.</summary>
    void PortfolioChanged();
    /// <summary>Only configured resources are left, without live evidence: nothing prepared on that evidence stays.</summary>
    void EvidenceLost();
    /// <summary>All authorized data was dropped: drop everything derived from it.</summary>
    void Cleared();
    /// <summary>A complete observation was read. Runs inside the read, so its failure is handled like a read failure.</summary>
    Task Observed();
}
