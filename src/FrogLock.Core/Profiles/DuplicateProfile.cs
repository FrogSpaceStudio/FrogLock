using FrogLock.Core.Common;

namespace FrogLock.Core.Profiles;

public sealed class DuplicateProfile(IProfileStore profiles, IWriteBatch writes, TimeProvider time)
{
    public Task<Profile> ExecuteAsync(Guid sourceId, string name, CancellationToken cancellationToken)
    {
        var valid = Profile.NameOf(name);
        return writes.ExecuteAsync(batch =>
        {
            _ = profiles.Find(batch, sourceId) ?? throw new ProfileNotFoundException(sourceId);
            var copy = CreateProfile.Add(profiles, batch, valid, time.GetUtcNow());
            profiles.SaveDraft(batch, profiles.Draft(batch, sourceId) with { ProfileId = copy.Id });
            return copy;
        }, cancellationToken);
    }
}
