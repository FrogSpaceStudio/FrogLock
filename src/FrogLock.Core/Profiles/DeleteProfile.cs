using FrogLock.Core.Common;
using FrogLock.Core.Store;

namespace FrogLock.Core.Profiles;

public sealed class DeleteProfile(IProfileStore profiles, IBlobStore blobs, IWriteBatch writes, TimeProvider time)
{
    public Task<ProfileDeleted> ExecuteAsync(Guid profileId, Guid? successor, CancellationToken cancellationToken) =>
        writes.ExecuteAsync(batch =>
        {
            var profile = profiles.Find(batch, profileId) ?? throw new ProfileNotFoundException(profileId);
            if (profiles.Profiles().Count <= 1)
            {
                throw new ProfileDeletionRefusedException(ProfileDeletionBlock.OnlyProfile, profile.Name);
            }

            var chosen = profiles.Current(batch)!;
            if (chosen.Id == profileId)
            {
                if (successor is not { } next || next == profileId)
                {
                    throw new ProfileDeletionRefusedException(ProfileDeletionBlock.ChosenWithoutSuccessor, profile.Name);
                }

                chosen = profiles.Find(batch, next) ?? throw new ProfileNotFoundException(next);
                profiles.Choose(batch, next, time.GetUtcNow());
            }

            var revisions = profiles.Revisions(batch, profileId);
            foreach (var revision in revisions)
            {
                foreach (var artifact in revision.Artifacts)
                {
                    blobs.RemoveReference(batch, new ArtifactRef(artifact, revision.Holder));
                }
            }

            profiles.Delete(batch, profileId);
            return new ProfileDeleted(profile, revisions.Count, chosen);
        }, cancellationToken);
}

public sealed record ProfileDeleted(Profile Deleted, int Revisions, Profile Chosen);

public sealed class ProfileDeletionRefusedException(ProfileDeletionBlock reason, string profileName)
    : InvalidOperationException($"No se eliminó el perfil «{profileName}»: {reason}.")
{
    public ProfileDeletionBlock Reason { get; } = reason;

    public string ProfileName { get; } = profileName;
}

public enum ProfileDeletionBlock
{
    OnlyProfile,

    ChosenWithoutSuccessor,
}
