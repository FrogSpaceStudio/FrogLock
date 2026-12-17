using FrogLock.Core.Common;

namespace FrogLock.Core.Library.Updates;

public sealed record StagedRelease(string? Version, string OfferHash, DateTimeOffset StagedAt, IReadOnlyList<StagedFile> Files)
{
    public IReadOnlyList<VpkSet> Sets => [.. Files.SelectMany(file => file.Sets)];

    public IReadOnlyList<Sha256> Artifacts =>
        [.. Files.Select(file => file.File.Content).Concat(Sets.SelectMany(set => set.Members).Select(member => member.Sha256)).Distinct()];
}

public sealed record StagedFile(InstalledFile File, IReadOnlyList<VpkSet> Sets);
