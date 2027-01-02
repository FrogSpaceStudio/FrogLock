using FrogLock.Core.Common;

namespace FrogLock.Core.Store;

public interface IBlobStore
{
    Task<StoredBlob> PutAsync(string sourcePath, CancellationToken cancellationToken);

    Task<StoredBlob> PutAsync(string sourcePath, ExpectedContent expected, CancellationToken cancellationToken);

    Task<BlobCondition> VerifyAsync(Sha256 artifact, CancellationToken cancellationToken);

    void RecordArtifact(WriteTransaction batch, StoredBlob blob, ArtifactProvenance provenance);

    void AddReference(WriteTransaction batch, ArtifactRef reference);

    void RemoveReference(WriteTransaction batch, ArtifactRef reference);

    void HoldExactly(WriteTransaction batch, ArtifactHolder holder, IEnumerable<Sha256> artifacts);

    IReadOnlyList<ArtifactHolder> HoldersOf(Sha256 artifact);

    IReadOnlyList<ArtifactRef> ReferencesHeldBy(HolderKind kind);

    IReadOnlyList<ArtifactProvenance> ProvenanceOf(Sha256 artifact);

    IReadOnlyDictionary<Sha256, long> Sizes();

    Task<FreedSpace> FreeAsync(IReadOnlyCollection<Sha256> artifacts, CancellationToken cancellationToken);

    Task<GarbageCollectionReport> CollectGarbageAsync(DateTimeOffset now, CancellationToken cancellationToken);
}

public enum BlobCondition
{
    Intact,

    Missing,

    SetAside,
}

public sealed record StoredBlob(Sha256 Sha256, long Size);

public sealed record FreedSpace(int Files, long Bytes);

public sealed record GarbageCollectionReport(IReadOnlyList<Sha256> Deleted, IReadOnlyList<Sha256> MissingContent);

public sealed record ExpectedContent(long Size, string? Md5);

public sealed class ContentMismatchException(Failure failure) : IOException(failure?.ToString())
{
    public Failure Failure { get; } = failure ?? throw new ArgumentNullException(nameof(failure));

    public static ContentMismatchException Size(long actual, long expected) =>
        new(new Failure(FailureCode.SizeMismatch) { Number = actual, Limit = expected });

    public static ContentMismatchException Md5(string actual, string expected) =>
        new(new Failure(FailureCode.Md5Mismatch) { Subject = actual, Detail = expected });
}

public sealed class NotEnoughSpaceException(long missingBytes, string location)
    : IOException($"Not enough space in {location}: {missingBytes} bytes missing.")
{
    public long MissingBytes { get; } = missingBytes;

    public Failure Failure { get; } = new(FailureCode.NotEnoughSpace) { Subject = location, Number = missingBytes };
}
