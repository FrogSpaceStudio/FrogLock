namespace FrogLock.Infrastructure.Http;

internal sealed record HttpLimits(TimeSpan Connect, TimeSpan Headers, TimeSpan Idle, TimeSpan Total, int MaxRedirects, int MaxHeaderKiB, int MaxBodyBytes)
{
    public static HttpLimits Default { get; } = new(
        Connect: TimeSpan.FromSeconds(10),
        Headers: TimeSpan.FromSeconds(20),
        Idle: TimeSpan.FromSeconds(30),
        Total: TimeSpan.FromSeconds(60),
        MaxRedirects: 3,
        MaxHeaderKiB: 64,
        MaxBodyBytes: 2 << 20);
}
