namespace FrogLock.Contracts.Ipc.V1;

public sealed record VpkIndexReport
{
    public required int PolicyVersion { get; init; }

    public required PackageVerdict Verdict { get; init; }

    public required IReadOnlyList<PackageProblem> Problems { get; init; }

    public required IReadOnlyList<VpkIndexEntry> Entries { get; init; }
}

public sealed record VpkIndexEntry
{
    public required string Path { get; init; }

    public required uint Crc32 { get; init; }

    public required long Bytes { get; init; }
}
