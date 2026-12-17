using FrogLock.Core.Common;

namespace FrogLock.Core.Inspection;

public sealed record TrustDecision(Sha256 Artifact, InspectorVersion Inspector, TrustVerdict Verdict, DateTimeOffset DecidedAt)
{
    public static TrustState StateOf(IReadOnlyList<TrustDecision> decisions, InspectorVersion current)
    {
        ArgumentNullException.ThrowIfNull(decisions);
        var valid = decisions.Where(decision => decision.Inspector == current).MaxBy(decision => decision.DecidedAt);
        return valid?.Verdict switch
        {
            TrustVerdict.Approved => TrustState.Approved,
            TrustVerdict.Rejected => TrustState.Rejected,
            _ => decisions.Count > 0 ? TrustState.Expired : TrustState.Undecided,
        };
    }
}

public enum TrustVerdict
{
    Approved,
    Rejected,
}

public enum TrustState
{
    Undecided,
    Approved,
    Rejected,
    Expired,
}
