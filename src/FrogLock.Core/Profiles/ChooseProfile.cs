using FrogLock.Core.Common;

namespace FrogLock.Core.Profiles;

public sealed class ChooseProfile(IProfileStore profiles, IWriteBatch writes, TimeProvider time)
{
    public Task<Profile> ExecuteAsync(Guid profileId, CancellationToken cancellationToken) =>
        writes.ExecuteAsync(batch =>
        {
            var profile = profiles.Find(batch, profileId) ?? throw new ProfileNotFoundException(profileId);
            profiles.Choose(batch, profileId, time.GetUtcNow());
            return profile;
        }, cancellationToken);
}
