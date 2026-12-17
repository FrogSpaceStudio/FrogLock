using FrogLock.Core.Common;
using FrogLock.Core.Store;

namespace FrogLock.Core.Library;

internal static class EntryHoldings
{
    public static void Move(IBlobStore blobs, WriteTransaction batch, LibraryEntry? before, LibraryEntry after)
    {
        foreach (var artifact in after.Artifacts)
        {
            blobs.AddReference(batch, new ArtifactRef(artifact, after.Holder));
        }

        foreach (var artifact in before?.Artifacts.Except(after.Artifacts) ?? [])
        {
            blobs.RemoveReference(batch, new ArtifactRef(artifact, after.Holder));
        }
    }
}
