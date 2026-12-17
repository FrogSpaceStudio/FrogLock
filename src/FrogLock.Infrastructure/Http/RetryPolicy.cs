using System.Net;

namespace FrogLock.Infrastructure.Http;

internal sealed record RetryPolicy(int MaxAttempts, TimeSpan BaseDelay, TimeSpan MaxDelay)
{
    public const double PauseSpread = 0.25;

    public static RetryPolicy Default { get; } = new(3, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30));

    public TimeSpan BlockPause { get; init; } = TimeSpan.FromMinutes(5);

    public static bool IsTransient(HttpFailureException failure) => failure.Failure switch
    {
        HttpFailure.Timeout or HttpFailure.Network => true,
        HttpFailure.Status => failure.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
            or HttpStatusCode.InternalServerError or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout,
        _ => false,
    };

    public TimeSpan Backoff(int failures, double random)
    {
        var ceiling = Math.Min(MaxDelay.Ticks, BaseDelay.Ticks * Math.Pow(2, failures - 1));
        return TimeSpan.FromTicks((long)(ceiling * (0.5 + (random / 2))));
    }
}
