namespace FrogLock.Contracts.Ipc.V1;

public sealed record SoundRequest : WorkerRequest
{
    public required SoundLimits Limits { get; init; }

    public required int EncodedBytes { get; init; }
}

public sealed record SoundLimits
{
    public static SoundLimits Default { get; } = new() { MaxEncodedBytes = 8 << 20, MaxPcmBytes = 32 << 20 };

    public required int MaxEncodedBytes { get; init; }

    public required int MaxPcmBytes { get; init; }

    public bool IsWithinDefault() =>
        MaxEncodedBytes is > 0 && MaxEncodedBytes <= Default.MaxEncodedBytes && MaxPcmBytes is > 0 && MaxPcmBytes <= Default.MaxPcmBytes;
}

public sealed record SoundResult
{
    public required SoundOutcome Outcome { get; init; }

    public SoundProblem? Problem { get; init; }

    public required int SampleRate { get; init; }

    public required int Channels { get; init; }
}

public enum SoundOutcome
{
    Rejected,
    Completed,
}

public enum SoundProblem
{
    UnsupportedFormat,

    EncodedTooLarge,

    Corrupt,
}
