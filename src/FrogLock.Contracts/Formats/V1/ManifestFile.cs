namespace FrogLock.Contracts.Formats.V1;

public sealed record ManifestFile
{
    public const string CurrentSchema = "froglock-manifest/1.0";

    public required string Schema { get; init; }

    public required IReadOnlyList<string> Requires { get; init; }

    public required string OperationId { get; init; }

    public required IReadOnlyList<ManifestFileEntry> Files { get; init; }
}

public sealed record ManifestFileEntry
{
    public required string Path { get; init; }

    public required string Sha256 { get; init; }

    public required long Size { get; init; }

    public required ulong Volume { get; init; }

    public required ulong FileId { get; init; }

    public required DateTime LastWriteUtc { get; init; }
}
