using System.Globalization;
using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Store;

namespace FrogLock.Core.Downloads;

public enum DownloadState
{
    Queued,

    Running,

    Waiting,

    Paused,

    Verifying,

    Completed,

    Failed,

    Cancelled,
}

public sealed record DownloadSource(
    ProviderItemId Item,
    string ItemName,
    string? Version,
    string OfferHash,
    ProviderFileId File,
    string FileName,
    long Size,
    string? Md5Hint)
{
    public bool PickedByFrogLock { get; init; }

    public static DownloadSource Of(ModRelease release, string itemName, DownloadableFile file)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(file);
        return new(release.Item, itemName, release.Version, release.OfferHash, file.Id, file.Name, file.Size, file.Md5Hint);
    }
}

public sealed record DownloadJob(Guid Id, DownloadSource Source, DownloadState State, DateTimeOffset CreatedAt)
{
    public DateTimeOffset? RetryAt { get; init; }

    public Failure? Failure { get; init; }

    public bool Restarted { get; init; }

    public Sha256? Content { get; init; }

    public string Input => Id.ToString("D", CultureInfo.InvariantCulture);

    public ArtifactHolder Holder => new(HolderKind.DownloadJob, Id.ToString());

    public static Guid ParseInput(string input) =>
        Guid.TryParseExact(input, "D", out var id) ? id : throw new FormatException("La entrada de la operación de descarga no es el ID de un trabajo.");
}
