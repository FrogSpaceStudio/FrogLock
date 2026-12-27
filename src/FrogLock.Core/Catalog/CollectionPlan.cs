namespace FrogLock.Core.Catalog;

public enum CollectionModState
{
    InLibrary,

    Ready,

    Choose,

    NothingToOpen,

    Unreadable,
}

public sealed record CollectionMod(CatalogItem Item, CollectionModState State, ModRelease? Release, IReadOnlyList<DownloadableFile> Options, bool IsStale)
{
    public DownloadableFile? Recommended => Options.Count > 0 ? Options[0] : null;
}

public sealed record CollectionPlan(IReadOnlyList<CollectionMod> Mods)
{
    public static readonly TimeSpan StaleAfter = TimeSpan.FromDays(183);

    public IEnumerable<CollectionMod> Wanted => Mods.Where(mod => mod.State is CollectionModState.InLibrary or CollectionModState.Ready or CollectionModState.Choose);

    public IEnumerable<CollectionMod> ToDownload => Mods.Where(mod => mod.State is CollectionModState.Ready or CollectionModState.Choose);

    public int StaleCount => Wanted.Count(mod => mod.IsStale);

    public long Bytes(IReadOnlyDictionary<ProviderItemId, DownloadableFile>? chosen = null) =>
        ToDownload.Sum(mod => (chosen?.GetValueOrDefault(mod.Item.Id) ?? mod.Recommended)?.Size ?? 0);

    public static IReadOnlyList<DownloadableFile> OptionsOf(ModRelease release)
    {
        ArgumentNullException.ThrowIfNull(release);
        return [.. release.Files.Where(file => !file.IsRar)
            .OrderByDescending(file => (file.Added?.UtcTicks ?? 0) / TimeSpan.TicksPerMinute)
            .ThenByDescending(file => file.Downloads ?? -1)
            .ThenBy(_ => Random.Shared.Next())];
    }

    public static CollectionPlan Of(IReadOnlyList<CatalogItem> items, IReadOnlyDictionary<ProviderItemId, ModRelease> releases,
        Func<ProviderItemId, bool> inLibrary, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(releases);
        ArgumentNullException.ThrowIfNull(inLibrary);
        var mods = items.DistinctBy(item => item.Id).Select(item =>
        {
            var stale = (item.Updated ?? item.Added) is { } changed && now - changed > StaleAfter;
            if (inLibrary(item.Id))
            {
                return new CollectionMod(item, CollectionModState.InLibrary, null, [], stale);
            }

            if (!releases.TryGetValue(item.Id, out var release))
            {
                return new CollectionMod(item, CollectionModState.Unreadable, null, [], stale);
            }

            var options = OptionsOf(release);
            var state = options.Count switch
            {
                0 => CollectionModState.NothingToOpen,
                1 => CollectionModState.Ready,
                _ => CollectionModState.Choose,
            };
            return new CollectionMod(item, state, release, options, stale);
        });
        return new CollectionPlan([.. mods]);
    }
}
