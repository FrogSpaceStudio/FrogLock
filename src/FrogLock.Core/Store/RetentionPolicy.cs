namespace FrogLock.Core.Store;

public static class RetentionPolicy
{
    public static readonly TimeSpan MinimumUnreferencedAge = TimeSpan.FromDays(7);

    public static RetentionDecision Decide(bool referenced, DateTimeOffset? unreferencedSince, DateTimeOffset now) =>
        (referenced, unreferencedSince) switch
        {
            (true, null) => RetentionDecision.Keep,
            (true, _) => RetentionDecision.Unmark,
            (false, null) => RetentionDecision.Mark,
            (false, { } since) => now - since >= MinimumUnreferencedAge ? RetentionDecision.Delete : RetentionDecision.Keep,
        };
}

public enum RetentionDecision
{
    Keep,
    Mark,
    Unmark,
    Delete,
}
