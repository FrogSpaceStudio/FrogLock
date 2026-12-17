using FrogLock.Core.Common;
using FrogLock.Core.Deployment;
using FrogLock.Core.Library;
using FrogLock.Core.Store;

namespace FrogLock.Core.Profiles;

public sealed record ProfileRevision(Guid Id, Guid ProfileId, int Sequence, DateTimeOffset SavedAt, Guid? OperationId, IReadOnlyList<RevisionItem> Items,
    string? Note = null, int? RevertedFrom = null)
{
    private const string Version = "froglock-profile-revision/1";

    public string ContentHash => HashOf(Items);

    public ArtifactHolder Holder => new(HolderKind.ProfileRevision, Id.ToString());

    public IReadOnlyList<Sha256> Artifacts => [.. Items.SelectMany(item => item.Set.Members).Select(member => member.Sha256).Distinct()];

    public static IReadOnlyList<RevisionItem> Freeze(IReadOnlyList<Guid> chosen, IReadOnlyList<LibraryEntry> library)
    {
        var entries = library.ToDictionary(entry => entry.Id);
        return [.. chosen
            .Select(id => entries.GetValueOrDefault(id))
            .Where(entry => entry?.Selection is not null)
            .SelectMany(entry => RevisionItem.Of(entry!))];
    }

    internal static string HashOf(IReadOnlyList<RevisionItem> items)
    {
        using var hash = new CanonicalHash();
        hash.Add(Version).Add(items.Count);
        foreach (var item in items)
        {
            hash.Add(item.EntryId.ToString()).Add(item.Package.Hex).Add(item.Set.Id.ToString()).Add(item.Set.Members.Count);
            foreach (var member in item.Set.Members)
            {
                hash.Add(member.Part).Add(member.Sha256.Hex).Add(member.Size);
            }
        }

        return hash.Finish();
    }
}

public sealed record RevisionItem(Guid EntryId, Sha256 Package, VpkSet Set)
{
    public static IReadOnlyList<RevisionItem> Of(LibraryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return [.. (entry.Selection?.Sets ?? []).Select(set => new RevisionItem(entry.Id, entry.PackageOf(set), set))];
    }
}
