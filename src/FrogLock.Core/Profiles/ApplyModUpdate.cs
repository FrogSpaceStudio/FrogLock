using FrogLock.Core.Common;
using FrogLock.Core.Deployment;
using FrogLock.Core.Library;
using FrogLock.Core.Library.Updates;
using FrogLock.Core.Store;

namespace FrogLock.Core.Profiles;

public sealed class ApplyModUpdate(IProfileStore profiles, ILibraryStore library, AcceptUpdate accept, IBlobStore blobs, IWriteBatch writes, TimeProvider time)
{
    public Task<ModUpdateApplied> ExecuteAsync(Guid entryId, IReadOnlyList<Guid>? setIds, CancellationToken cancellationToken)
    {
        accept.Prepare(library.Find(entryId), setIds);
        return writes.ExecuteAsync(batch =>
        {
            var update = accept.Prepare(library.Find(batch, entryId), setIds);
            accept.Write(batch, update);

            var entries = library.Entries();
            var global = profiles.GlobalLayer(batch);
            var revisions = new List<ProfileRevision>();
            foreach (var profile in profiles.Profiles())
            {
                var chosen = new ChosenLayers(global, profiles.Draft(batch, profile.Id)).EntriesOf(Layer.Profile);
                if (!chosen.Contains(entryId))
                {
                    continue;
                }

                var items = ProfileRevision.Freeze([.. chosen.Where(id => id != entryId)], entries).ToList();
                var before = chosen.TakeWhile(id => id != entryId).ToHashSet();
                items.InsertRange(items.Count(item => before.Contains(item.EntryId)), RevisionItem.Of(update.After));

                var now = time.GetUtcNow();
                var revision = new ProfileRevision(Guid.CreateVersion7(now), profile.Id, profiles.NextSequence(batch, profile.Id),
                    DateTimeOffset.FromUnixTimeMilliseconds(now.ToUnixTimeMilliseconds()), OperationId: null, items,
                    Note: $"Actualización de «{update.After.Name}»{(update.After.Release?.Version is { } version ? $" a la versión {version}" : "")}");
                profiles.AddRevision(batch, revision);
                foreach (var artifact in revision.Artifacts)
                {
                    blobs.AddReference(batch, new ArtifactRef(artifact, revision.Holder));
                }

                revisions.Add(revision);
            }

            return new ModUpdateApplied(update.After, revisions);
        }, cancellationToken);
    }
}

public sealed record ModUpdateApplied(LibraryEntry Entry, IReadOnlyList<ProfileRevision> Revisions);
