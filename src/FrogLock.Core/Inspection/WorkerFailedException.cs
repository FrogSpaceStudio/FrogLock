using FrogLock.Core.Common;

namespace FrogLock.Core.Inspection;

public sealed class WorkerFailedException(Failure cause)
    : FailureException(new Failure(FailureCode.WorkerFailed) { Cause = cause ?? throw new ArgumentNullException(nameof(cause)) })
{
    public Failure Cause { get; } = cause;

    public static WorkerFailedException InvalidOutput(string detail) => new(new Failure(FailureCode.WorkerInvalidOutput) { Detail = detail });

    public static WorkerFailedException Media(string detail) => new(new Failure(FailureCode.MediaWorkerFailed) { Detail = detail });
}
