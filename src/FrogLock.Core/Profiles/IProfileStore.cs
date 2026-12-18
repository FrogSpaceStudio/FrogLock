using FrogLock.Core.Catalog;
using FrogLock.Core.Common;

namespace FrogLock.Core.Profiles;

public interface IProfileStore
{
    void Add(WriteTransaction batch, Profile profile);

    Profile? Current();

    Profile? Current(WriteTransaction batch);

    IReadOnlyList<Profile> Profiles();

    Profile? Find(WriteTransaction batch, Guid profileId);

    bool NameTaken(WriteTransaction batch, string name, Guid? except);

    void Rename(WriteTransaction batch, Guid profileId, string name);

    void Choose(WriteTransaction batch, Guid profileId, DateTimeOffset at);

    void Delete(WriteTransaction batch, Guid profileId);

    ProfileDraft Draft(Guid profileId);

    ProfileDraft Draft(WriteTransaction batch, Guid profileId);

    void SaveDraft(WriteTransaction batch, ProfileDraft draft);

    GlobalLayer GlobalLayer();

    GlobalLayer GlobalLayer(WriteTransaction batch);

    void SaveGlobalLayer(WriteTransaction batch, GlobalLayer layer);

    int NextSequence(WriteTransaction batch, Guid profileId);

    void AddRevision(WriteTransaction batch, ProfileRevision revision);

    IReadOnlyList<ProfileRevision> Revisions(Guid profileId);

    IReadOnlyList<ProfileRevision> Revisions(WriteTransaction batch, Guid profileId);

    IReadOnlyList<RevisionRef> WithContent(string contentHash, Guid? preferred);

    IReadOnlyList<Profile> Choosing(Guid entryId);

    IReadOnlyList<RevisionRef> Containing(Guid entryId);

    Profile? OfCollection(ProviderItemId collection);

    Profile? OfCollection(WriteTransaction batch, ProviderItemId collection);

    void LinkCollection(WriteTransaction batch, Guid profileId, ProviderItemId collection);

    void Await(WriteTransaction batch, Guid profileId, IReadOnlyList<ProviderItemId> items);

    IReadOnlyList<Guid> Awaiting(ProviderItemId item);

    IReadOnlyList<ProviderItemId> AwaitedBy(Guid profileId);

    void StopAwaiting(WriteTransaction batch, Guid profileId, ProviderItemId item);
}

public sealed record RevisionRef(Profile Profile, Guid RevisionId, int Sequence, DateTimeOffset SavedAt, Guid? OperationId);
