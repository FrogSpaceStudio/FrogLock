using FrogLock.Core.Common;
using FrogLock.Core.Deployment;
using FrogLock.Core.Library;
using FrogLock.Core.Store;

namespace FrogLock.Core.Profiles;

public sealed class SaveRevision(IProfileStore profiles, ILibraryStore library, IBlobStore blobs, IWriteBatch writes, TimeProvider time)
{
    public async Task<ProfileRevision> ExecuteAsync(Guid profileId, string? note, CancellationToken cancellationToken) =>
        (await SaveAsync(profileId, expectedContentHash: null, operationId: null, string.IsNullOrWhiteSpace(note) ? null : note.Trim(), cancellationToken)
            .ConfigureAwait(false))!;

    internal Task<ProfileRevision?> SaveAsync(Guid profileId, string? expectedContentHash, Guid? operationId, CancellationToken cancellationToken) =>
        SaveAsync(profileId, expectedContentHash, operationId, note: null, cancellationToken);

    private Task<ProfileRevision?> SaveAsync(Guid profileId, string? expectedContentHash, Guid? operationId, string? note, CancellationToken cancellationToken) =>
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
                DateTimeOffset.FromUnixTimeMilliseconds(now.ToUnixTimeMilliseconds()), operationId, items, note);
            profiles.AddRevision(batch, revision);
            foreach (var artifact in revision.Artifacts)
            {
                blobs.AddReference(batch, new ArtifactRef(artifact, revision.Holder));
            }

            return revision;
        }, cancellationToken);
}
