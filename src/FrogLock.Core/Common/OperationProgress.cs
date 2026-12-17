namespace FrogLock.Core.Common;

public readonly record struct OperationProgress(long Completed, long Total)
{
    public OperationPhase? Phase { get; init; }

    public DateTimeOffset? Until { get; init; }

    public static OperationProgress In(OperationPhase phase) => new(0, 0) { Phase = phase };
}

public enum OperationPhase
{
    Resolving,

    Downloading,

    Waiting,

    ProviderLimited,

    Verifying,

    Inspecting,

    Extracting,

    Saving,

    AwaitingGameClose,

    Launching,
}
