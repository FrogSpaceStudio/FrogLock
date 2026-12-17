using FrogLock.Core.Common;

namespace FrogLock.Core.Downloads;

public enum DownloadFailure
{
    Transient,

    Limited,

    Permanent,
}

public sealed class DownloadFailedException(DownloadFailure kind, Failure failure, DateTimeOffset? retryAt = null, Exception? innerException = null)
    : FailureException(failure, innerException)
{
    public DownloadFailure Kind { get; } = kind;

    public DateTimeOffset? RetryAt { get; } = retryAt;
}
