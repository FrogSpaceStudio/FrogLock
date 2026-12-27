using FrogLock.Core.Settings;

namespace FrogLock.Core.Catalog;

public sealed record CatalogResults(CatalogPage Page, IReadOnlyList<CatalogItem> Visible, int HiddenAdult, AdultContentPolicy Policy)
{
    public bool IsLocal { get; init; }

    public CatalogCoverage Coverage { get; init; } = CatalogCoverage.None;

    public IReadOnlyList<SpellingCorrection> Corrections { get; init; } = [];

    public IReadOnlyList<CatalogCategory> Categories { get; init; } = [];

    public IReadOnlyList<CatalogCategory> Heroes { get; init; } = [];

    public CatalogBookmark Bookmark { get; init; } = CatalogBookmark.Start;
}

public sealed record CatalogBookmark(int Round, IReadOnlySet<int> Finished)
{
    public static CatalogBookmark Start { get; } = new(0, new HashSet<int>());
}

public sealed record CatalogContinuation(IReadOnlyList<CatalogItem> Items, int HiddenAdult, CatalogBookmark Bookmark, bool IsEnd, IReadOnlyList<CatalogCategory> Categories);

public sealed class SearchCatalog(ICatalogProvider provider, CatalogSnapshots snapshots, CatalogAccess access, CurrentSettings settings,
    ReadCollectionHeroes collectionHeroes)
{
    public const int TrendRounds = 4;

    public const int MaxRequestsPerContinuation = 4;

    public const int MaxHeroBatches = 3;

    private const int MaxAuthors = 2;

    public Task<CatalogResults?> ExecuteAsync(CatalogQuery query, bool network, CancellationToken cancellationToken) =>
        FindAsync(query, network, refresh: false, cancellationToken);

    internal async Task<CatalogResults> RefreshTrendsAsync(CatalogQuery query, CancellationToken cancellationToken) =>
        (await FindAsync(query, network: true, refresh: true, cancellationToken).ConfigureAwait(false))!;

    private async Task<CatalogResults?> FindAsync(CatalogQuery query, bool network, bool refresh, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        access.ThrowIfBlocked();
        var policy = PolicyFor(query);

        var snapshot = await (network
            ? snapshots.CurrentAsync(query.Section, fresh: false, cancellationToken)
            : snapshots.AvailableAsync(query.Section, cancellationToken)).ConfigureAwait(false);
        var bookmark = CatalogBookmark.Start;
        CatalogFreshness? trouble = null;
        if (network && query.Section != CatalogSection.Collection && query.Text.Length == 0 && (refresh || snapshot.Coverage.State != CoverageState.Complete)
            && (query.Sort == CatalogSort.Trending || (query.Sort == CatalogSort.Recommended && !IsHalfRead(query, snapshot.State))))
        {
            (bookmark, trouble) = await ReadAheadAsync(query, cancellationToken).ConfigureAwait(false);
            snapshot = await snapshots.CurrentAsync(query.Section, fresh: true, cancellationToken).ConfigureAwait(false);
        }

        if (IsLocal(query, snapshot.Coverage) && !IsHalfRead(query, snapshot.State))
        {
            var local = Local(query, snapshot, policy, cancellationToken) with { Bookmark = bookmark };
            if (ToRead(query, snapshot, policy, cancellationToken).Count > 0)
            {
                local = local with { Page = local.Page with { IsLastPage = false } };
            }

            return trouble is null ? local : local with { Page = local.Page with { Freshness = trouble } };
        }

        if (!network)
        {
            return null;
        }

        var sources = await SourcesAsync(query, cancellationToken).ConfigureAwait(false);
        var round = await ReadAsync(query, sources, CatalogBookmark.Start, snapshot.Index, cancellationToken).ConfigureAwait(false);
        return Visible(round.Page, round.Accepted, policy) with
        {
            Coverage = snapshot.Coverage,
            Categories = snapshot.Index.Categories,
            Heroes = snapshot.Index.Heroes,
            Bookmark = round.Bookmark,
        };
    }

    public async Task<CatalogContinuation> ContinueAsync(CatalogResults results, CatalogBookmark bookmark, IReadOnlySet<ProviderItemId> shown, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(bookmark);
        ArgumentNullException.ThrowIfNull(shown);
        access.ThrowIfBlocked();
        var query = results.Page.Query;
        var policy = PolicyFor(query);
        if (results.IsLocal && query.Section == CatalogSection.Collection)
        {
            return await ContinueCollectionsAsync(query, policy, bookmark, shown, cancellationToken).ConfigureAwait(false);
        }

        var snapshot = await snapshots.CurrentAsync(query.Section, fresh: true, cancellationToken).ConfigureAwait(false);
        var complete = snapshot.Coverage.State == CoverageState.Complete;
        IReadOnlyList<CatalogQuery> sources = results.IsLocal && complete ? [] : await SourcesAsync(results.IsLocal ? Deepening(query) : query, cancellationToken).ConfigureAwait(false);
        var found = new List<CatalogItem>();
        var hidden = 0;
        var requests = 0;
        var ahead = results.IsLocal && query.Sort == CatalogSort.Recommended
            && (shown.Count + CatalogQuery.PageSize) * 2 <= bookmark.Round * sources.Count * ProviderListing.MaxPerPage;
        while (true)
        {
            var exhausted = bookmark.Finished.Count >= sources.Count;
            if (ahead)
            {
                ahead = false;
                (found, _) = Unseen(snapshot.Index, query, policy, shown, cancellationToken);
                if (found.Count == CatalogQuery.PageSize && found.TrueForAll(item => !query.Owned.Contains(item.Id.Id)))
                {
                    return new CatalogContinuation(found, hidden, bookmark, false, snapshot.Index.Categories);
                }
            }

            if (!exhausted)
            {
                var asked = results.IsLocal ? Deepening(query) : query;
                var round = await ReadAsync(asked, sources, bookmark, snapshot.Index, cancellationToken).ConfigureAwait(false);
                requests += sources.Count - bookmark.Finished.Count;
                bookmark = round.Bookmark;
                exhausted = bookmark.Finished.Count >= sources.Count;
                if (!results.IsLocal)
                {
                    foreach (var item in round.Accepted.Where(item => !shown.Contains(item.Id) && found.TrueForAll(known => known.Id != item.Id)))
                    {
                        if (policy == AdultContentPolicy.Hide && item.Rating == ContentRating.Adult)
                        {
                            hidden++;
                        }
                        else
                        {
                            found.Add(item);
                        }
                    }
                }
            }

            var more = false;
            if (results.IsLocal)
            {
                snapshot = await snapshots.CurrentAsync(query.Section, fresh: true, cancellationToken).ConfigureAwait(false);
                (found, more) = Unseen(snapshot.Index, query, policy, shown, cancellationToken);
            }

            if (found.Count >= CatalogQuery.PageSize / 2 || exhausted || requests >= MaxRequestsPerContinuation)
            {
                return new CatalogContinuation(found, hidden, bookmark, exhausted && !more, snapshot.Index.Categories);
            }
        }
    }

    private async Task<CatalogContinuation> ContinueCollectionsAsync(CatalogQuery query, AdultContentPolicy policy, CatalogBookmark bookmark,
        IReadOnlySet<ProviderItemId> shown, CancellationToken cancellationToken)
    {
        for (var batch = 0; ; batch++)
        {
            var snapshot = await snapshots.CurrentAsync(query.Section, fresh: true, cancellationToken).ConfigureAwait(false);
            var (found, more) = Unseen(snapshot.Index, query, policy, shown, cancellationToken);
            var next = ToRead(query, snapshot, policy, cancellationToken);
            if (found.Count > 0 || next.Count == 0 || batch == MaxHeroBatches)
            {
                return new CatalogContinuation(found, 0, bookmark, !more && next.Count == 0, snapshot.Index.Categories);
            }

            try
            {
                await collectionHeroes.ExecuteAsync(next, cancellationToken).ConfigureAwait(false);
            }
            catch (CatalogStorageException)
            {
                return new CatalogContinuation([], 0, bookmark, false, snapshot.Index.Categories);
            }
        }
    }

    private static List<ProviderItemId> ToRead(CatalogQuery query, CatalogSnapshot snapshot, AdultContentPolicy policy, CancellationToken cancellationToken)
    {
        var unread = new List<ProviderItemId>();
        if (query.Section != CatalogSection.Collection || query.Filters.Include.Count == 0 || snapshot.Coverage.State != CoverageState.Complete)
        {
            return unread;
        }

        var anyone = new CatalogQuery(query.Section, query.Text, query.Sort, 1, query.Filters.With(include: []));
        for (var page = 1; ; page++)
        {
            var found = snapshot.Index.Search(anyone.WithPage(page), policy, cancellationToken);
            foreach (var item in found.Visible.Where(item => item.ItemCount != 0 && !snapshot.Index.KnowsHeroesOf(item.Id) && !snapshot.Index.Accepts(item, query.Filters)))
            {
                unread.Add(item.Id);
                if (unread.Count == ReadCollectionHeroes.Batch)
                {
                    return unread;
                }
            }

            if (page * CatalogQuery.PageSize >= found.Total)
            {
                return unread;
            }
        }
    }

    internal async Task<CatalogResults> DeepenAsync(CatalogQuery query, CancellationToken cancellationToken)
    {
        var asked = Deepening(query);
        var sources = await SourcesAsync(asked, cancellationToken).ConfigureAwait(false);
        var round = await ReadAsync(asked, sources, CatalogBookmark.Start, null, cancellationToken).ConfigureAwait(false);
        var snapshot = await snapshots.CurrentAsync(query.Section, fresh: true, cancellationToken).ConfigureAwait(false);
        return Local(query, snapshot, PolicyFor(query), cancellationToken) with { Bookmark = round.Bookmark };
    }

    private AdultContentPolicy PolicyFor(CatalogQuery query) =>
        settings.Get(SettingsRegistry.AdultContent) is var policy && policy == AdultContentPolicy.Hide && query.Filters.AdultOnly
            ? AdultContentPolicy.Show
            : policy;

    private static bool IsLocal(CatalogQuery query, CatalogCoverage coverage) => query.Section == CatalogSection.Collection
        ? coverage.State switch
        {
            CoverageState.Complete => query.Sort != CatalogSort.Newest || query.Text.Length > 0 || !query.Filters.IsEmpty,
            CoverageState.Partial => !query.Filters.IsEmpty,
            _ => false,
        }
        : query.Sort != CatalogSort.MostDownloaded && coverage.State switch
        {
            CoverageState.Complete => true,
            CoverageState.Partial => query.Sort is CatalogSort.Trending or CatalogSort.Recommended || query.Text.Length > 0,
            _ => false,
        };

    private static bool IsHalfRead(CatalogQuery query, CatalogSyncState state) =>
        query.RemoteCategory is { } category && state.UnreadCategories?.Contains(category) == true;

    private static CatalogQuery Deepening(CatalogQuery query) =>
        new(query.Section, query.Text, query is { Sort: CatalogSort.Recommended, Text: "" } ? CatalogSort.Recommended : CatalogSort.Newest, 1, query.Filters)
        {
            PerPage = ProviderListing.MaxPerPage,
        };

    private static CatalogResults Visible(CatalogPage page, IReadOnlyList<CatalogItem> accepted, AdultContentPolicy policy)
    {
        IReadOnlyList<CatalogItem> visible = policy == AdultContentPolicy.Hide ? [.. accepted.Where(item => item.Rating != ContentRating.Adult)] : accepted;
        return new CatalogResults(page, visible, accepted.Count - visible.Count, policy);
    }

    private static DateTimeOffset SavedAt(CatalogSnapshot snapshot) => snapshot.State.SyncedAt ?? snapshot.BuiltAt;

    private static CatalogResults Local(CatalogQuery query, CatalogSnapshot snapshot, AdultContentPolicy policy, CancellationToken cancellationToken)
    {
        var found = snapshot.Index.Search(query, policy, cancellationToken);
        var page = new CatalogPage(query, found.Visible, found.Total, query.Page * CatalogQuery.PageSize >= found.Total, new CatalogFreshness(SavedAt(snapshot)));
        return new CatalogResults(page, found.Visible, found.HiddenAdult, policy)
        {
            IsLocal = true,
            Coverage = snapshot.Coverage,
            Corrections = found.Corrections,
            Categories = snapshot.Index.Categories,
            Heroes = snapshot.Index.Heroes,
        };
    }

    private static (List<CatalogItem> Items, bool More) Unseen(CatalogIndex index, CatalogQuery query, AdultContentPolicy policy,
        IReadOnlySet<ProviderItemId> shown, CancellationToken cancellationToken)
    {
        var items = new List<CatalogItem>();
        for (var page = 1; ; page++)
        {
            var found = index.Search(query.WithPage(page), policy, cancellationToken);
            foreach (var item in found.Visible.Where(item => !shown.Contains(item.Id)))
            {
                if (items.Count == CatalogQuery.PageSize)
                {
                    return (items, true);
                }

                items.Add(item);
            }

            if (page * CatalogQuery.PageSize >= found.Total)
            {
                return (items, false);
            }
        }
    }

    private async Task<IReadOnlyList<CatalogQuery>> SourcesAsync(CatalogQuery query, CancellationToken cancellationToken)
    {
        if (query.Section == CatalogSection.Collection)
        {
            return [new(query.Section, query.Text, query.Sort == CatalogSort.Newest ? CatalogSort.Newest : CatalogSort.Updated, 1) { PerPage = query.PerPage }];
        }

        var lists = new List<CatalogQuery> { new(query.Section, Longest(query.Text), query.Sort, 1) { PerPage = query.PerPage } };
        if (query.Text.Length > 0)
        {
            var typed = SearchText.Fold(query.Text);
            var authors = (await provider.FindAuthorsAsync(query.Text, cancellationToken).ConfigureAwait(false))
                .Where(author => SearchText.Fold(author.Name).StartsWith(typed, StringComparison.Ordinal))
                .OrderByDescending(author => SearchText.Fold(author.Name) == typed)
                .Take(MaxAuthors);
            lists.AddRange(authors.Select(author => new CatalogQuery(query.Section, "", query.Sort, 1) { PerPage = query.PerPage, Submitter = author.Id }));
        }

        if (query.Sort == CatalogSort.Recommended)
        {
            lists = [.. lists.SelectMany(list => new[] { CatalogSort.MostLiked, CatalogSort.Updated }.Select(sort =>
                new CatalogQuery(list.Section, list.Text, sort, 1) { PerPage = list.PerPage, Submitter = list.Submitter }))];
        }

        return query.Filters.Include.Count == 0 ? lists
            : [.. lists.SelectMany(list => query.Filters.Include.Select(id =>
                new CatalogQuery(list.Section, list.Text, list.Sort, 1, new CatalogFilters([id])) { PerPage = list.PerPage, Submitter = list.Submitter }))];
    }

    private static string Longest(string text) =>
        text.Replace(',', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries).MaxBy(word => word.Length) ?? "";

    private async Task<(CatalogPage Page, IReadOnlyList<CatalogItem> Accepted, CatalogBookmark Bookmark)> ReadAsync(CatalogQuery query,
        IReadOnlyList<CatalogQuery> sources, CatalogBookmark bookmark, CatalogIndex? index, CancellationToken cancellationToken)
    {
        var round = bookmark.Round + 1;
        var finished = new HashSet<int>(bookmark.Finished);
        var pages = new List<CatalogPage>();
        for (var at = 0; at < sources.Count; at++)
        {
            if (finished.Contains(at))
            {
                continue;
            }

            var page = await provider.SearchAsync(sources[at].WithPage(round), cancellationToken).ConfigureAwait(false);
            if (page.Freshness.Revalidating)
            {
                page = await provider.SearchAsync(sources[at].WithPage(round), cancellationToken).ConfigureAwait(false);
            }

            pages.Add(page);
            if (page.IsLastPage || IsPastDate(page, query))
            {
                finished.Add(at);
            }
        }

        var items = Merge(pages, query.Sort);
        if (query.Sort == CatalogSort.Recommended && query.Section != CatalogSection.Collection && index is not null)
        {
            items = [.. CatalogIndex.Build(query.Section, items, index.Categories, cancellationToken: cancellationToken).Recommended(query.Owned)];
        }

        IReadOnlyList<CatalogItem> accepted = index is null ? items : [.. items.Where(item => Accepts(index, item, query))];
        var freshness = pages.Select(page => page.Freshness).OrderByDescending(one => one.IsFallback).ThenBy(one => one.SavedAt).First()
            with { NotSaved = pages.Exists(page => page.Freshness.NotSaved) };
        var merged = new CatalogPage(query, items, pages.Sum(page => page.TotalCount), finished.Count >= sources.Count, freshness) { Discarded = pages.Sum(page => page.Discarded) };
        return (merged, accepted, new CatalogBookmark(round, finished));
    }

    private static bool Accepts(CatalogIndex index, CatalogItem item, CatalogQuery query) =>
        index.Accepts(item, query.Section == CatalogSection.Collection ? query.Filters : query.Filters.With(include: []));

    private static bool IsPastDate(CatalogPage page, CatalogQuery query) => page.Items.Count > 0 && query.Sort switch
    {
        CatalogSort.Newest => query.Filters.AddedSince is { } since && page.Items[^1].Added < since,
        CatalogSort.Updated => (query.Filters.UpdatedSince ?? query.Filters.AddedSince) is { } since && page.Items[^1].Updated < since,
        _ => false,
    };

    private static List<CatalogItem> Merge(List<CatalogPage> pages, CatalogSort sort)
    {
        if (pages.Count == 1)
        {
            return [.. pages[0].Items];
        }

        var all = sort switch
        {
            CatalogSort.Newest or CatalogSort.Relevance => pages.SelectMany(page => page.Items).OrderByDescending(item => item.Added),
            CatalogSort.Updated => pages.SelectMany(page => page.Items).OrderByDescending(item => item.Updated),
            _ => pages.SelectMany(page => page.Items.Select((item, rank) => (item, rank))).OrderBy(one => one.rank).Select(one => one.item),
        };
        return [.. all.DistinctBy(item => item.Id)];
    }

    private async Task<(CatalogBookmark Bookmark, CatalogFreshness? Trouble)> ReadAheadAsync(CatalogQuery query, CancellationToken cancellationToken)
    {
        var bookmark = CatalogBookmark.Start;
        CatalogFreshness? trouble = null;
        try
        {
            var asked = Deepening(query);
            var sources = await SourcesAsync(asked, cancellationToken).ConfigureAwait(false);
            var rounds = query.Sort == CatalogSort.Trending ? Math.Max(1, TrendRounds / sources.Count) : 1;
            while (bookmark.Round < rounds && bookmark.Finished.Count < sources.Count)
            {
                (var page, _, bookmark) = await ReadAsync(asked, sources, bookmark, null, cancellationToken).ConfigureAwait(false);
                trouble ??= page.Freshness is { IsFallback: true } or { NotSaved: true } ? page.Freshness : null;
                if (page.Freshness.IsFallback)
                {
                    break;
                }
            }
        }
        catch (CatalogUnavailableException exception)
        {
            var snapshot = await snapshots.CurrentAsync(query.Section, fresh: true, cancellationToken).ConfigureAwait(false);
            if (snapshot.Index.Count == 0)
            {
                throw;
            }

            return (bookmark, new CatalogFreshness(SavedAt(snapshot), exception.Failure));
        }

        return (bookmark, trouble);
    }
}

public sealed class ComplementSearch(SearchCatalog search, CatalogAccess access)
{
    public Task<CatalogResults> ExecuteAsync(CatalogQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        access.ThrowIfBlocked();
        return search.DeepenAsync(query, cancellationToken);
    }
}
