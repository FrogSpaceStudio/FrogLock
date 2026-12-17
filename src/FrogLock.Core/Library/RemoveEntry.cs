using FrogLock.Core.Common;
using FrogLock.Core.Store;

namespace FrogLock.Core.Library;

public sealed class RemoveEntry(ILibraryStore library, IBlobStore blobs, IWriteBatch writes)
{
    public async Task ExecuteAsync(Guid entryId, CancellationToken cancellationToken)
    {
        if (library.Find(entryId) is not { } entry)
        {
            return;
        }

        await writes.ExecuteAsync(batch =>
        {
            library.Remove(batch, entry.Id);
            foreach (var artifact in entry.Artifacts)
            {
                blobs.RemoveReference(batch, new ArtifactRef(artifact, entry.Holder));
            }
        }, cancellationToken).ConfigureAwait(false);
    }
}
