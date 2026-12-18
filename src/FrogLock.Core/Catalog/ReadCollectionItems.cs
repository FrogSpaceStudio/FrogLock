namespace FrogLock.Core.Catalog;

public sealed record CollectionContent(IReadOnlyList<CatalogItem> Items, int TotalCount, int Unsupported, bool IsComplete);

public sealed class ReadCollectionItems(ICatalogProvider provider, CatalogAccess access)
{
    public const int MaxPages = 100;

    public async Task<CollectionContent> ExecuteAsync(ProviderItemId collection, Action<CollectionContent>? progress, CancellationToken cancellationToken)
    {
        access.ThrowIfBlocked();
        var items = new List<CatalogItem>();
        var seen = new HashSet<ProviderItemId>();
        var unsupported = 0;
        for (var page = 1; ; page++)
        {
            var query = new CatalogQuery(CatalogSection.Collection, "", CatalogSort.Newest, page, collection: collection.Id);
            var read = await provider.SearchAsync(query, cancellationToken).ConfigureAwait(false);
            if (read.Freshness.Revalidating)
            {
                read = await provider.SearchAsync(query, cancellationToken).ConfigureAwait(false);
            }

            items.AddRange(read.Items.Where(item => seen.Add(item.Id)));
            unsupported += read.Omitted;
            var content = new CollectionContent([.. items], read.TotalCount, unsupported, read.IsLastPage);
            progress?.Invoke(content);
            if (read.IsLastPage || page == MaxPages)
            {
                return content;
            }
        }
    }
}
