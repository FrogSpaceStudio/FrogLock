namespace FrogLock.Contracts.Ipc.V1;

public sealed record PackageReport
{
    public required int PolicyVersion { get; init; }

    public required PackageFormat Format { get; init; }

    public required PackageVerdict Verdict { get; init; }

    public string? Reader { get; init; }

    public required IReadOnlyList<PackageProblem> Problems { get; init; }

    public required IReadOnlyList<VpkSetReport> Sets { get; init; }

    public required IReadOnlyList<PackageFinding> Findings { get; init; }

    public required IReadOnlyList<NotAnalyzedEntry> NotAnalyzed { get; init; }
}

public enum PackageFormat
{
    Unknown,
    Zip,
    Vpk,
    SevenZip,

    Rar,
}

public enum PackageVerdict
{
    Completed,

    Rejected,

    Incomplete,
}

public sealed record PackageProblem
{
    public required ProblemKind Kind { get; init; }

    public required IReadOnlyList<string> Label { get; init; }
}

public enum ProblemKind
{
    UnknownFormat,
    CorruptArchive,
    CorruptVpk,
    InvalidName,
    Traversal,
    AbsolutePath,
    UncPath,
    ReservedName,
    AlternateDataStream,
    PathTooLong,
    PathTooDeep,
    Link,
    Device,
    Duplicate,
    Collision,
    Encrypted,
    NestingTooDeep,
    InputTooLarge,
    ExpandedTooLarge,
    TooManyEntries,
    TooManyOutputs,
    EntryRatio,
    GlobalRatio,
    ReportTooLarge,

    MultiVolume,

    DictionaryTooLarge,

    Unsupported,

    RarArchive,

    RarReaderMissing,
}

public sealed record VpkSetReport
{
    public required VpkFileReport Directory { get; init; }

    public required IReadOnlyList<VpkChunkReport> Chunks { get; init; }

    public required IReadOnlyList<int> MissingChunks { get; init; }

    public required int Entries { get; init; }
}

public sealed record VpkChunkReport
{
    public required int Index { get; init; }

    public required VpkFileReport File { get; init; }
}

public sealed record VpkFileReport
{
    public required IReadOnlyList<string> Label { get; init; }

    public required long Bytes { get; init; }

    public required string Sha256 { get; init; }

    public string? Output { get; init; }
}

public sealed record PackageFinding
{
    public required IReadOnlyList<string> Label { get; init; }

    public required FindingKind Kind { get; init; }

    public required long Bytes { get; init; }
}

public enum FindingKind
{
    Script,

    Binary,

    GameScript,

    GameLayout,

    Other,
}

public sealed record NotAnalyzedEntry
{
    public required IReadOnlyList<string> Label { get; init; }

    public required NotAnalyzedReason Reason { get; init; }
}

public enum NotAnalyzedReason
{
    UnsupportedArchive,

    OrphanChunk,
}
