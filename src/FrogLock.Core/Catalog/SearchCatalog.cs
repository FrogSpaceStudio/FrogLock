using FrogLock.Core.Settings;

namespace FrogLock.Core.Catalog;

public sealed record CatalogResults(CatalogPage Page, IReadOnlyList<CatalogItem> Visible, int HiddenAdult, AdultContentPolicy Policy)
{
    public bool IsLocal { get; init; }

    public CatalogCoverage Coverage { get; init; } = CatalogCoverage.None;

    public IReadOnlyList<SpellingCorrection> Corrections { get; init; } = [];

    public IReadOnlyList<CatalogCategory> Categories { get; init; } = [];
}

public sealed class SearchCatalog(ICatalogProvider provider, CatalogSnapshots snapshots, CatalogAccess access, CurrentSettings settings)
{
    public async Task<CatalogResults?> ExecuteAsync(CatalogQuery query, bool network, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        access.ThrowIfBlocked();
        var policy = settings.Get(SettingsRegistry.AdultContent);
        var snapshot = await (network
            ? snapshots.CurrentAsync(query.Section, fresh: false, cancellationToken)
            : snapshots.AvailableAsync(query.Section, cancellationToken)).ConfigureAwait(false);
        var coverage = snapshot.Coverage;
        if (IsLocal(query, coverage))
        {
            return Local(query, snapshot, policy, cancellationToken);
        }

        if (!network)
        {
            return null;
        }

        var page = await provider.SearchAsync(query, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<CatalogItem> visible = policy == AdultContentPolicy.Hide
            ? [.. page.Items.Where(item => item.Rating != ContentRating.Adult)]
            : page.Items;
        return new CatalogResults(page, visible, page.Items.Count - visible.Count, policy)
        {
            Coverage = coverage,
            Categories = snapshot.Index.Categories,
        };
    }

    internal async Task<CatalogResults> LocalAsync(CatalogQuery query, CancellationToken cancellationToken)
    {
        var snapshot = await snapshots.CurrentAsync(query.Section, fresh: true, cancellationToken).ConfigureAwait(false);
        return Local(query, snapshot, settings.Get(SettingsRegistry.AdultContent), cancellationToken);
    }

    private static bool IsLocal(CatalogQuery query, CatalogCoverage coverage) =>
        query.Sort != CatalogSort.MostDownloaded && coverage.State switch
        {
            CoverageState.Complete => true,
            CoverageState.Partial => query.Text.Length > 0 || !query.Filters.IsRemote,
            _ => false,
        };

    private static CatalogResults Local(CatalogQuery query, CatalogSnapshot snapshot, AdultContentPolicy policy, CancellationToken cancellationToken)
    {
        var found = snapshot.Index.Search(query, policy, cancellationToken);
        var savedAt = snapshot.State.SyncedAt ?? snapshot.BuiltAt;
        var page = new CatalogPage(query, found.Visible, found.Total, query.Page * CatalogQuery.PageSize >= found.Total, new CatalogFreshness(savedAt));
        return new CatalogResults(page, found.Visible, found.HiddenAdult, policy)
        {
            IsLocal = true,
            Coverage = snapshot.Coverage,
            Corrections = found.Corrections,
            Categories = snapshot.Index.Categories,
        };
    }
}

public sealed class ComplementSearch(ICatalogProvider provider, SearchCatalog search, CatalogAccess access)
{
    public async Task<CatalogResults> ExecuteAsync(CatalogQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        access.ThrowIfBlocked();
        var longest = query.Text.Replace(',', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries).MaxBy(word => word.Length);
        if (longest is not null)
        {
            await provider.SearchAsync(new CatalogQuery(query.Section, longest, CatalogSort.Newest, 1), cancellationToken).ConfigureAwait(false);
        }

        return await search.LocalAsync(query, cancellationToken).ConfigureAwait(false);
    }
}
