using FrogLock.Core.Common;

namespace FrogLock.Core.Profiles;

public sealed class CreateProfile(IProfileStore profiles, IWriteBatch writes, TimeProvider time)
{
    public Task<Profile> ExecuteAsync(string name, CancellationToken cancellationToken)
    {
        var valid = Profile.NameOf(name);
        return writes.ExecuteAsync(batch => Add(profiles, batch, valid, time.GetUtcNow()), cancellationToken);
    }

    internal static Profile Add(IProfileStore profiles, WriteTransaction batch, string name, DateTimeOffset now)
    {
        if (profiles.NameTaken(batch, name, except: null))
        {
            throw Taken(name);
        }

        var profile = new Profile(Guid.CreateVersion7(now), name, DateTimeOffset.FromUnixTimeMilliseconds(now.ToUnixTimeMilliseconds()));
        profiles.Add(batch, profile);
        return profile;
    }

    internal static ProfileNameException Taken(string name) => new(ProfileNameProblem.Taken, name);
}

public sealed class ProfileNotFoundException(Guid profileId)
    : InvalidOperationException($"El perfil {profileId} ya no existe.")
{
    public Guid ProfileId { get; } = profileId;
}
