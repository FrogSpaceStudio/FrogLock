namespace FrogLock.Core.Catalog;

public sealed class GetCollectionCover(ICatalogProvider provider, CatalogAccess access)
{
    public const int Tiles = 3;

    public async Task<IReadOnlyList<CatalogImage>> ExecuteAsync(CatalogItem collection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(collection);
        access.ThrowIfBlocked();
        var page = await provider.PreviewCollectionAsync(collection.Id, cancellationToken).ConfigureAwait(false);
        return [.. page.Items.Where(item => item.Rating != ContentRating.Adult)
            .Prepend(collection)
            .Where(item => item.Image is not null)
            .Select(item => new CatalogImage(item.Image!, item.Sizes))
            .DistinctBy(image => image.Image)
            .Take(Tiles)];
    }
}
