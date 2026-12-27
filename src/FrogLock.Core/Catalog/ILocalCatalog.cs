namespace FrogLock.Core.Catalog;

public interface ILocalCatalog
{
    long Version { get; }

    Task<LocalCatalogContent> ReadAsync(CatalogSection section, CancellationToken cancellationToken);

    Task<CatalogSyncState> ReadStateAsync(CatalogSection section, CancellationToken cancellationToken);

    Task SaveAsync(CatalogSyncState state, ProviderListing? listing, bool seenInRun, CancellationToken cancellationToken);

    Task SaveCategoriesAsync(CatalogSyncState state, IReadOnlyList<CatalogCategory> categories, CancellationToken cancellationToken);

    Task<int> CountSeenAsync(CatalogSection section, long runId, CancellationToken cancellationToken);

    Task<IReadOnlyList<long>> UnseenAsync(CatalogSection section, long runId, DateTimeOffset startedAt, int limit, CancellationToken cancellationToken);

    Task SaveCollectionHeroesAsync(IReadOnlyDictionary<long, IReadOnlyList<long>> heroes, CancellationToken cancellationToken);

    Task SetAvailabilityAsync(CatalogSection section, IReadOnlyList<ProviderItemStatus> statuses, DateTimeOffset at, CancellationToken cancellationToken);
}

public sealed record LocalCatalogContent(IReadOnlyList<CatalogItem> Items, IReadOnlyList<CatalogCategory> Categories, CatalogSyncState State)
{
    public IReadOnlyDictionary<long, IReadOnlyList<long>> CollectionHeroes { get; init; } = new Dictionary<long, IReadOnlyList<long>>();
}

public enum CatalogSyncStop
{
    Offline,

    Limited,

    InvalidResponse,

    WriteFailed,

    Blocked,
}

public sealed record CatalogSyncState(
    CatalogSection Section,
    long RunId = 0,
    int NextPage = 0,
    IReadOnlyList<long>? LastPageIds = null,
    int FirstTotal = 0,
    int LastTotal = 0,
    int Rereads = 0,
    int Discarded = 0,
    DateTimeOffset? FullStartedAt = null,
    DateTimeOffset? FullCompletedAt = null,
    bool Complete = false,
    DateTimeOffset? Watermark = null,
    DateTimeOffset? SyncedAt = null,
    DateTimeOffset? ResumeAt = null,
    int Limits = 0,
    CatalogSyncStop? Stopped = null,
    int? ProviderTotal = null,
    DateTimeOffset? FullDueAt = null,
    IReadOnlyList<long>? UnreadCategories = null)
{
    public bool FullInProgress => NextPage > 0;
}

public enum CoverageState
{
    None,

    Partial,

    Complete,
}

public sealed record CatalogCoverage(CoverageState State, int Saved, int? ProviderTotal, DateTimeOffset? SyncedAt)
{
    public static CatalogCoverage None { get; } = new(CoverageState.None, 0, null, null);
}

public sealed class CatalogStorageException : Exception
{
    public CatalogStorageException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
