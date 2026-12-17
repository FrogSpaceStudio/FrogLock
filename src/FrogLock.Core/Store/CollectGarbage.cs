namespace FrogLock.Core.Store;

public sealed class CollectGarbage(IBlobStore blobs, TimeProvider time)
{
    public Task<GarbageCollectionReport> ExecuteAsync(CancellationToken cancellationToken) =>
        blobs.CollectGarbageAsync(time.GetUtcNow(), cancellationToken);
}
