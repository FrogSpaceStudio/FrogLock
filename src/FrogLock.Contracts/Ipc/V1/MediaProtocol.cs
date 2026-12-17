namespace FrogLock.Contracts.Ipc.V1;

public sealed record MediaRequest : WorkerRequest
{
    public required MediaLimits Limits { get; init; }
}

public sealed record MediaLimits
{
    public static MediaLimits Default { get; } = new()
    {
        MaxEncodedBytes = 8 << 20,
        MaxSourcePixels = 4096 * 4096,
        MaxSourceSide = 16384,
        MaxOutputSide = 1024,
    };

    public required int MaxEncodedBytes { get; init; }

    public required long MaxSourcePixels { get; init; }

    public required int MaxSourceSide { get; init; }

    public required int MaxOutputSide { get; init; }

    public bool IsWithinDefault() =>
        MaxEncodedBytes is > 0 && MaxEncodedBytes <= Default.MaxEncodedBytes
        && MaxSourcePixels is > 0 && MaxSourcePixels <= Default.MaxSourcePixels
        && MaxSourceSide is > 0 && MaxSourceSide <= Default.MaxSourceSide
        && MaxOutputSide is > 0 && MaxOutputSide <= Default.MaxOutputSide;
}

public sealed record ThumbnailRequest
{
    public required int Id { get; init; }

    public required int MaxSide { get; init; }

    public required bool Blur { get; init; }

    public required int EncodedBytes { get; init; }
}

public sealed record ThumbnailResult
{
    public required int Id { get; init; }

    public required ThumbnailOutcome Outcome { get; init; }

    public ThumbnailProblem? Problem { get; init; }

    public required int Width { get; init; }

    public required int Height { get; init; }

    public required int SourceWidth { get; init; }

    public required int SourceHeight { get; init; }

    public required int SourceFrames { get; init; }
}

public enum ThumbnailOutcome
{
    Rejected,
    Completed,
}

public enum ThumbnailProblem
{
    UnsupportedFormat,

    EncodedTooLarge,

    DimensionsTooLarge,

    Truncated,

    Corrupt,
}
