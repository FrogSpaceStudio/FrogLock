using FrogLock.Core.Common;

namespace FrogLock.Core.Profiles;

public sealed class CreateInitialProfile(IProfileStore profiles, IWriteBatch writes, TimeProvider time, string name = CreateInitialProfile.InitialName)
{
    public const string InitialName = "Perfil principal";

    public Task<Profile> ExecuteAsync(CancellationToken cancellationToken) =>
        writes.ExecuteAsync(batch =>
        {
            if (profiles.Current(batch) is { } existing)
            {
                return existing;
            }

            var now = time.GetUtcNow();
            var profile = new Profile(Guid.CreateVersion7(now), name, now);
            profiles.Add(batch, profile);
            return profile;
        }, cancellationToken);
}
