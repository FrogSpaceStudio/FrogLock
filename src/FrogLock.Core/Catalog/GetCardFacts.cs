namespace FrogLock.Core.Catalog;

public sealed class GetCardFacts(ICatalogProvider provider, CatalogAccess access)
{
    public const int MaxBatch = 50;

    public async Task<IReadOnlyDictionary<long, CardFacts>> ExecuteAsync(CatalogSection section, IReadOnlyList<long> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        access.ThrowIfBlocked();
        var found = new Dictionary<long, CardFacts>();
        foreach (var batch in ids.Distinct().Chunk(MaxBatch))
        {
            foreach (var (id, facts) in await provider.GetCardFactsAsync(section, batch, cancellationToken).ConfigureAwait(false))
            {
                found[id] = facts;
            }
        }

        return found;
    }
}
