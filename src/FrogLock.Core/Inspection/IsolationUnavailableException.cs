using FrogLock.Core.Common;

namespace FrogLock.Core.Inspection;

public sealed class IsolationUnavailableException(IsolationStatus? status) : FailureException(FailureOf(status))
{
    public IsolationStatus? Status { get; } = status;

    public static void ThrowUnlessAvailable(IsolationStatus? status)
    {
        if (status?.Availability != IsolationAvailability.Available)
        {
            throw new IsolationUnavailableException(status);
        }
    }

    public static Failure FailureOf(IsolationStatus? status) => status is null
        ? new Failure(FailureCode.IsolationUnchecked)
        : new Failure(FailureCode.IsolationFailed)
        {
            Subject = status.Mechanism,
            At = status.CheckedAt,
            Number = (long?)status.FailedCheck,
            Detail = status.Reason,
        };
}
