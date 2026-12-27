using FrogLock.Core.Settings;

namespace FrogLock.Core.Catalog;

public sealed record Trends(IReadOnlyList<CatalogItem> Items, IReadOnlyList<CatalogCategory> Tree, CatalogFreshness Freshness);

public sealed class GetTrends(SearchCatalog search)
{
    public const int Shown = 8;

    public async Task<Trends?> ExecuteAsync(bool network, CancellationToken cancellationToken)
    {
        var query = new CatalogQuery(CatalogSection.Mod, "", CatalogSort.Trending, 1, new CatalogFilters(hideObsolete: true));
        var results = network
            ? await search.RefreshTrendsAsync(query, cancellationToken).ConfigureAwait(false)
            : await search.ExecuteAsync(query, network: false, cancellationToken).ConfigureAwait(false);
        return results is null ? null : new Trends(
            [.. results.Visible.Where(item => results.Policy == AdultContentPolicy.Show || item.Rating != ContentRating.Adult).Take(Shown)],
            results.Categories,
            results.Page.Freshness);
    }
}
