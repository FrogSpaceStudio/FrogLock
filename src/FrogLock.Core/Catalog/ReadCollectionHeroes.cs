namespace FrogLock.Core.Catalog;

public sealed class ReadCollectionHeroes(ICatalogProvider provider, ILocalCatalog local, CatalogSnapshots snapshots, CatalogAccess access)
{
    public const int Batch = 4;

    public async Task ExecuteAsync(IReadOnlyList<ProviderItemId> collections, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(collections);
        access.ThrowIfBlocked();
        var pages = await Task.WhenAll(collections.Select(collection => ModsOfAsync(collection, cancellationToken))).ConfigureAwait(false);
        var index = (await snapshots.CurrentAsync(CatalogSection.Mod, fresh: false, cancellationToken).ConfigureAwait(false)).Index;
        var heroes = new Dictionary<long, long?>(index.HeroesOf(pages.SelectMany(mods => mods).ToHashSet()));
        foreach (var batch in Missing(pages.SelectMany(mods => mods)).Chunk(GetCardFacts.MaxBatch))
        {
            await AskAsync(batch).ConfigureAwait(false);
        }

        foreach (var missing in pages.Select(mods => Missing(mods)).Where(missing => missing.Length > 0).ToList())
        {
            await AskAsync(missing).ConfigureAwait(false);
        }

        await local.SaveCollectionHeroesAsync(collections.Zip(pages).ToDictionary(one => one.First.Id, one => Ranked(one.Second)), cancellationToken).ConfigureAwait(false);

        long[] Missing(IEnumerable<long> mods) => [.. mods.Where(mod => !heroes.ContainsKey(mod)).Distinct()];

        async Task AskAsync(long[] mods)
        {
            try
            {
                var facts = await provider.GetCardFactsAsync(CatalogSection.Mod, mods, cancellationToken).ConfigureAwait(false);
                foreach (var mod in mods)
                {
                    heroes[mod] = facts.TryGetValue(mod, out var known) ? index.HeroOf(known.Category, known.Parent) : null;
                }
            }
            catch (CatalogUnavailableException exception) when (exception.Failure.Kind == CatalogFailureKind.InvalidResponse)
            {
            }
        }

        IReadOnlyList<long> Ranked(long[] mods) =>
            [.. mods.Select(mod => heroes.GetValueOrDefault(mod)).OfType<long>().GroupBy(hero => hero).OrderByDescending(mine => mine.Count()).Select(mine => mine.Key)];
    }

    private async Task<long[]> ModsOfAsync(ProviderItemId collection, CancellationToken cancellationToken)
    {
        try
        {
            var page = await provider.PreviewCollectionAsync(collection, cancellationToken).ConfigureAwait(false);
            return [.. page.Items.Where(item => item.Id.Section == CatalogSection.Mod).Select(item => item.Id.Id)];
        }
        catch (CatalogUnavailableException exception) when (exception.Failure.Kind is CatalogFailureKind.NotFound or CatalogFailureKind.Retired)
        {
            return [];
        }
    }
}
