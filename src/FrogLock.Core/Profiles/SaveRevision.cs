using FrogLock.Core.Common;
using FrogLock.Core.Deployment;
using FrogLock.Core.Library;

namespace FrogLock.Core.Profiles;

public sealed class SaveRevision(IProfileStore profiles, ILibraryStore library, IWriteBatch writes, TimeProvider time)
{
    public Task<ProfileRevision?> ExecuteAsync(Guid profileId, string? expectedContentHash, Guid? operationId, CancellationToken cancellationToken) =>
        writes.ExecuteAsync<ProfileRevision?>(batch =>
        {
            _ = profiles.Find(batch, profileId) ?? throw new ProfileNotFoundException(profileId);

            var chosen = new ChosenLayers(profiles.GlobalLayer(batch), profiles.Draft(batch, profileId));
            var items = ProfileRevision.Freeze(chosen.EntriesOf(Layer.Profile), library.Entries());
            if (expectedContentHash is not null && ProfileRevision.HashOf(items) != expectedContentHash)
            {
                return null;
            }

            var now = time.GetUtcNow();
            var revision = new ProfileRevision(Guid.CreateVersion7(now), profileId, profiles.NextSequence(batch, profileId),
                DateTimeOffset.FromUnixTimeMilliseconds(now.ToUnixTimeMilliseconds()), operationId, items);
            profiles.AddRevision(batch, revision);
            return revision;
        }, cancellationToken);
}
