using FrogLock.Core.Common;

namespace FrogLock.Core.Store;

public sealed record ArtifactRef(Sha256 Artifact, ArtifactHolder Holder);

public sealed record ArtifactHolder(HolderKind Kind, string Id);

public enum HolderKind
{
    LibraryEntry,

    ProfileRevision,

    Operation,

    DownloadJob,
}
