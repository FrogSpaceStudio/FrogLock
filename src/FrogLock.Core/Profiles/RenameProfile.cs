using FrogLock.Core.Common;

namespace FrogLock.Core.Profiles;

public sealed class RenameProfile(IProfileStore profiles, IWriteBatch writes)
{
    public Task<Profile> ExecuteAsync(Guid profileId, string name, CancellationToken cancellationToken)
    {
        var valid = Profile.NameOf(name);
        return writes.ExecuteAsync(batch =>
        {
            var profile = profiles.Find(batch, profileId) ?? throw new ProfileNotFoundException(profileId);
            if (profiles.NameTaken(batch, valid, except: profileId))
            {
                throw CreateProfile.Taken(valid);
            }

            profiles.Rename(batch, profileId, valid);
            return profile with { Name = valid };
        }, cancellationToken);
    }
}
