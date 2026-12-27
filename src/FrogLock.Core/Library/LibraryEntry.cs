using FrogLock.Core.Common;
using FrogLock.Core.Library.Updates;
using FrogLock.Core.Store;

namespace FrogLock.Core.Library;

public sealed record LibraryEntry(Guid Id, string Name, Sha256 Package, string Origin, DateTimeOffset ImportedAt, IReadOnlyList<VpkSet> Sets,
    InstalledRelease? Release = null)
{
    public const string AdoptedPrefix = "adopted:";

    private static readonly IReadOnlyDictionary<Guid, Sha256> _fromPackage = new Dictionary<Guid, Sha256>();

    public string? AdoptedFrom => Origin.StartsWith(AdoptedPrefix, StringComparison.Ordinal) ? Origin[AdoptedPrefix.Length..] : null;

    public IReadOnlyDictionary<Guid, Sha256> SetPackages { get; init; } = _fromPackage;

    public VariantSelection? Chosen { get; init; }

    public StagedRelease? Staged { get; init; }

    public ArtifactHolder Holder => HolderOf(Id);

    public IReadOnlyList<Sha256> Packages => [.. Sets.Select(PackageOf).Prepend(Package).Distinct()];

    public IReadOnlyList<Sha256> Artifacts =>
        [.. Packages.Concat(Sets.SelectMany(set => set.Members).Select(member => member.Sha256)).Concat(Staged?.Artifacts ?? []).Distinct()];

    public VariantSelection? Selection => Chosen ?? VariantSelection.Automatic(Sets);

    public IReadOnlyList<Sha256> SelectedPackages => [.. (Selection?.Sets ?? []).Select(PackageOf).Distinct()];

    public Sha256 PackageOf(VpkSet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        return SetPackages.GetValueOrDefault(set.Id) ?? Package;
    }

    public static ArtifactHolder HolderOf(Guid entryId) => new(HolderKind.LibraryEntry, entryId.ToString());

    internal LibraryEntry Using(IReadOnlyList<VpkSet> sets, IReadOnlySet<Sha256> approved)
    {
        ArgumentOutOfRangeException.ThrowIfZero(sets.Count);
        var packages = sets.Select(PackageOf).ToList();
        return this with
        {
            SetPackages = Sets.ToDictionary(candidate => candidate.Id, PackageOf),
            Package = packages.FirstOrDefault(package => !approved.Contains(package)) ?? packages[0],
            Chosen = new VariantSelection(sets),
        };
    }

    internal LibraryEntry WithFile(InstalledFile file, IReadOnlyList<VpkSet> sets, bool approvedByDownload, IReadOnlySet<Sha256> approved)
    {
        var release = Release ?? throw new InvalidOperationException($"La entrada {Id} es local: no tiene archivos de un proveedor.");
        var packages = Sets.ToDictionary(candidate => candidate.Id, PackageOf);
        foreach (var set in sets)
        {
            packages[set.Id] = file.Content;
        }

        var kept = Selection?.Sets ?? [];
        IReadOnlyList<VpkSet> chosen = approvedByDownload && sets.Count == 1 ? [.. sets, .. kept] : kept;
        var joined = this with
        {
            Sets = [.. Sets, .. sets],
            SetPackages = packages,
            Release = release with { Files = [.. release.Files, file] },
        };
        return chosen.Count > 0 ? joined.Using(chosen, approved) : joined;
    }

    internal LibraryEntry WithStaged(string? version, string offerHash, DateTimeOffset at, StagedFile file)
    {
        var staged = Staged is { } known && known.OfferHash == offerHash ? known : new StagedRelease(version, offerHash, at, []);
        return staged.Files.Any(present => present.File.Id == file.File.Id && present.File.Content == file.File.Content)
            ? this with { Staged = staged }
            : this with { Staged = staged with { Files = [.. staged.Files.Where(present => present.File.Id != file.File.Id), file] } };
    }
}
