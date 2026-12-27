using FrogLock.Core.Common;

namespace FrogLock.Core.Installations;

public sealed class DecideConfigWrites(IInstallationStore store, IWriteBatch writes, TimeProvider time)
{
    public async Task<RealInstallationWrites?> ExecuteAsync(bool granted, CancellationToken cancellationToken)
    {
        DateTimeOffset? grantedAt = granted ? time.GetUtcNow() : null;
        await writes.ExecuteAsync(batch => store.SaveConfigWrites(batch, grantedAt), cancellationToken).ConfigureAwait(false);
        return store.ConfigWrites();
    }
}
