using FrogLock.Core.Catalog;

namespace FrogLock.Core.Library.Updates;

public enum UpdateState
{
    UpToDate,

    NewVersion,

    OfferChanged,

    Withdrawn,

    CouldNotCheck,
}

public sealed record UpdateOffer(
    Guid EntryId,
    UpdateState State,
    InstalledRelease Installed,
    ModRelease? Current,
    bool IsObsolete,
    DateTimeOffset CheckedAt,
    CatalogFailure? Fallback = null)
{
    public bool IsAvailable => State == UpdateState.OfferChanged;

    public IReadOnlyList<DownloadableFile> ChangedFiles =>
        [.. Current?.Files.Where(file => !Installed.Files.Any(known => Same(known, file))) ?? []];

    public IReadOnlyList<InstalledFile> DroppedFiles =>
        [.. Installed.Files.Where(known => Current is { } current && current.Files.All(file => file.Id != known.Id))];

    internal static bool Same(InstalledFile installed, DownloadableFile offered) =>
        installed.Id == offered.Id && installed.Size == offered.Size
        && (installed.Md5Hint is null || offered.Md5Hint is null || string.Equals(installed.Md5Hint, offered.Md5Hint, StringComparison.OrdinalIgnoreCase));
}
