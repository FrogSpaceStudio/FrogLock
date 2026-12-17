namespace FrogLock.Contracts.Ipc.V1;

public sealed record JobLimits
{
    public static JobLimits Default { get; } = new()
    {
        MaxInputBytes = 8L << 30,
        MaxExpandedBytes = 16L << 30,
        MaxEntries = 20_000,
        MaxOutputFiles = 2_000,
        MaxPathSegments = 16,
        MaxPathLength = 240,
        MaxNestedArchives = 2,
        MaxEntryRatio = 200,
        EntryRatioFloorBytes = 1L << 20,
        MaxGlobalRatio = 100,
        GlobalRatioFloorBytes = 64L << 20,
    };

    public required long MaxInputBytes { get; init; }

    public required long MaxExpandedBytes { get; init; }

    public required int MaxEntries { get; init; }

    public required int MaxOutputFiles { get; init; }

    public required int MaxPathSegments { get; init; }

    public required int MaxPathLength { get; init; }

    public required int MaxNestedArchives { get; init; }

    public required int MaxEntryRatio { get; init; }

    public required long EntryRatioFloorBytes { get; init; }

    public required int MaxGlobalRatio { get; init; }

    public required long GlobalRatioFloorBytes { get; init; }
}
