using FrogLock.Core.Common;

namespace FrogLock.Core.Operations;

public sealed record Operation(
    Guid Id,
    OperationKind Kind,
    string? InstallationId,
    string Input,
    OperationState State,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt = null,
    DateTimeOffset? FinishedAt = null,
    Failure? Failure = null);

public enum OperationState
{
    Queued,
    Running,
    Succeeded,
    Failed,
    Cancelled,
    Interrupted,
}
