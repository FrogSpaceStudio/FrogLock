using FrogLock.Core.Common;
using FrogLock.Core.Store;

namespace FrogLock.Core.Profiles;

public sealed class RevertToRevision(IProfileStore profiles, IBlobStore blobs, IWriteBatch writes, TimeProvider time)
{
    public Task<RevisionRestored> ExecuteAsync(Guid profileId, Guid revisionId, CancellationToken cancellationToken) =>
        writes.ExecuteAsync(batch =>
        {
            _ = profiles.Find(batch, profileId) ?? throw new ProfileNotFoundException(profileId);
            var source = profiles.Revisions(batch, profileId).FirstOrDefault(revision => revision.Id == revisionId)
                ?? throw new ArgumentException("Esa revisión no es de este perfil. No se cambió nada.", nameof(revisionId));
            var entries = source.Items.Select(item => item.EntryId).Distinct().ToList();
            profiles.SaveDraft(batch, new ProfileDraft(profileId, entries));
            var now = time.GetUtcNow();
            var restored = new ProfileRevision(Guid.CreateVersion7(now), profileId, profiles.NextSequence(batch, profileId),
                DateTimeOffset.FromUnixTimeMilliseconds(now.ToUnixTimeMilliseconds()), OperationId: null, source.Items, RevertedFrom: source.Sequence);
            profiles.AddRevision(batch, restored);
            foreach (var artifact in restored.Artifacts)
            {
                blobs.AddReference(batch, new ArtifactRef(artifact, restored.Holder));
            }

            return new RevisionRestored(restored, entries.Count - profiles.Draft(batch, profileId).Entries.Count);
        }, cancellationToken);
}

public sealed record RevisionRestored(ProfileRevision Revision, int NotInLibrary);
