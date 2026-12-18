namespace FrogLock.Core.Catalog;

public sealed class GetCategories(CatalogSnapshots snapshots)
{
    public async Task<SectionCategories> ExecuteAsync(CatalogSection section, CancellationToken cancellationToken)
    {
        var index = (await snapshots.CurrentAsync(section, fresh: true, cancellationToken).ConfigureAwait(false)).Index;
        return new SectionCategories(index.Categories, index.Heroes);
    }
}

public sealed record SectionCategories(IReadOnlyList<CatalogCategory> Tree, IReadOnlyList<CatalogCategory> Heroes);
