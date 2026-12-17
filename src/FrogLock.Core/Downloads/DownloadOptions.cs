using FrogLock.Core.Common;

namespace FrogLock.Core.Downloads;

public sealed record DownloadOptions(Func<Failure?> Blocked)
{
    public int MaxAttempts { get; init; } = 5;

    public TimeSpan BaseDelay { get; init; } = TimeSpan.FromSeconds(2);

    public TimeSpan MaxDelay { get; init; } = TimeSpan.FromMinutes(1);

    public TimeSpan MaxProviderWait { get; init; } = TimeSpan.FromMinutes(15);

    public long MaxBytes { get; init; } = 8L << 30;

    public long CapFor(long declaredSize) => Math.Min(MaxBytes, declaredSize + Math.Max(64L << 10, declaredSize / 100));

    public TimeSpan Backoff(int failures, double random)
    {
        var ceiling = Math.Min(MaxDelay.Ticks, BaseDelay.Ticks * Math.Pow(2, failures - 1));
        return TimeSpan.FromTicks((long)(ceiling * (0.5 + (random / 2))));
    }
}
