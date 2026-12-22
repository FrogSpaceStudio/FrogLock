using FrogLock.Core.Catalog;
using FrogLock.Core.Common;

namespace FrogLock.Core.Profiles;

public sealed class StartCollectionProfile(IProfileStore profiles, IWriteBatch writes, TimeProvider time)
{
    public Task<Profile> ExecuteAsync(ProviderItemId collection, string name, IReadOnlyList<ProviderItemId> items, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentOutOfRangeException.ThrowIfZero(items.Count);
        return writes.ExecuteAsync(batch =>
        {
            var now = time.GetUtcNow();
            var profile = profiles.OfCollection(batch, collection);
            if (profile is null)
            {
                profile = CreateProfile.Add(profiles, batch, FreeName(profiles, batch, name), now);
                profiles.LinkCollection(batch, profile.Id, collection);
            }

            profiles.Choose(batch, profile.Id, now);
            profiles.Await(batch, profile.Id, items);
            return profile;
        }, cancellationToken);
    }

    internal static string FreeName(IProfileStore profiles, WriteTransaction batch, string name)
    {
        var wanted = Cut(name.Trim(), Profile.MaxNameLength);
        for (var number = 2; ; number++)
        {
            if (!profiles.NameTaken(batch, wanted, except: null))
            {
                return Profile.NameOf(wanted);
            }

            var suffix = $" ({number})";
            wanted = Cut(name.Trim(), Profile.MaxNameLength - suffix.Length) + suffix;
        }
    }

    private static string Cut(string text, int length)
    {
        if (text.Length <= length)
        {
            return text;
        }

        return text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)].TrimEnd();
    }
}
