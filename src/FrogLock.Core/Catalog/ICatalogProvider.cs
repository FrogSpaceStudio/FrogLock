namespace FrogLock.Core.Catalog;

public interface ICatalogProvider
{
    Task<CatalogPage> SearchAsync(CatalogQuery query, CancellationToken cancellationToken);

    Task<IReadOnlyList<AuthorMatch>> FindAuthorsAsync(string name, CancellationToken cancellationToken);

    Task<CatalogPage> PreviewCollectionAsync(ProviderItemId collection, CancellationToken cancellationToken);

    Task<ModProfile> GetProfileAsync(ProviderItemId item, CancellationToken cancellationToken);

    Task<ModProfile> PreviewProfileAsync(ProviderItemId item, CancellationToken cancellationToken) => GetProfileAsync(item, cancellationToken);

    async Task<IReadOnlyDictionary<long, ModRelease>> GetReleasesAsync(CatalogSection section, IReadOnlyList<long> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var found = new Dictionary<long, ModRelease>();
        foreach (var id in ids.Distinct())
        {
            try
            {
                found[id] = (await GetProfileAsync(new ProviderItemId(CatalogProvider.GameBanana, section, id), cancellationToken).ConfigureAwait(false)).Release;
            }
            catch (CatalogUnavailableException)
            {
            }
        }

        return found;
    }

    Task<ResolvedDownload> ResolveDownloadAsync(ProviderItemId item, ProviderFileId file, CancellationToken cancellationToken);

    Task<ProviderListing> ListAsync(CatalogSection section, CatalogSort sort, int page, int perPage, CancellationToken cancellationToken);

    Task<IReadOnlyList<ProviderCategory>> GetCategoriesAsync(CatalogSection section, long? parent, CancellationToken cancellationToken);

    Task<IReadOnlyList<ProviderItemStatus>> ProbeAsync(CatalogSection section, IReadOnlyList<long> ids, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<long, CardFacts>> GetCardFactsAsync(CatalogSection section, IReadOnlyList<long> ids, CancellationToken cancellationToken);

    Task<IReadOnlyList<ModUpdate>> GetUpdatesAsync(ProviderItemId item, CancellationToken cancellationToken);
}

public sealed record AuthorMatch(long Id, string Name);

public sealed record CardFacts(ProviderMetrics Metrics, CatalogCategory? Parent, CatalogCategory? Category = null, CatalogCategory? Root = null);

public sealed record ResolvedDownload(Uri Url, long Size, string? Md5Hint);

public sealed record ProviderListing(IReadOnlyList<CatalogItem> Items, int TotalCount, int PerPage, bool IsLastPage, int Discarded, DateTimeOffset RequestedAt)
{
    public const int MaxPerPage = 50;
}

public enum AvailabilityState
{
    Available,
    Unavailable,
    Retired,
}

public sealed record CatalogAvailability(AvailabilityState State, DateTimeOffset? Since)
{
    public static CatalogAvailability Available { get; } = new(AvailabilityState.Available, null);
}

public sealed record ProviderCategory(CatalogCategory Category, int? Children);

public sealed record ProviderItemStatus(long Id, AvailabilityState State);
