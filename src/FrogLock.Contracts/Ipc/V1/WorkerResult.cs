namespace FrogLock.Contracts.Ipc.V1;

public sealed record WorkerResult
{
    public required string Protocol { get; init; }

    public required WorkerOutcome Outcome { get; init; }

    public string? Error { get; init; }
}

public enum WorkerOutcome
{
    Failed,
    Completed,
}
