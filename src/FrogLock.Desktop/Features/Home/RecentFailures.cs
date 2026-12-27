namespace FrogLock.Desktop.Features.Home;

internal enum HomeReading
{
    Trends,

    HeroNames,

    Heroes,

    Portraits,
}

internal sealed class RecentFailures(TimeProvider time)
{
    public static readonly TimeSpan Wait = TimeSpan.FromMinutes(10);

    private readonly Dictionary<HomeReading, (DateTimeOffset At, DateTimeOffset Until)> _failed = [];

    public void Add(HomeReading reading, DateTimeOffset? until = null)
    {
        var now = time.GetUtcNow();
        _failed[reading] = (now, until is { } asked && asked > now ? asked : now + Wait);
    }

    public bool MayAsk(HomeReading reading) =>
        !_failed.TryGetValue(reading, out var failed) || time.GetUtcNow() is var now && (now < failed.At || now >= failed.Until);

    public void Forget() => _failed.Clear();
}
