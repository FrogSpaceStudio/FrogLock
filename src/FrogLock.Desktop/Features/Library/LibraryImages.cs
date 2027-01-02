using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Avalonia.Threading;
using FrogLock.Core.Catalog;
using FrogLock.Core.Inspection.Media;
using FrogLock.Core.Library;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;

namespace FrogLock.Desktop.Features.Library;

public sealed class LibraryImages(ILocalCatalog catalog, TimeProvider time, RequestThumbnail? thumbnails = null, GetCardFacts? facts = null, GetModDetail? details = null)
{
    private readonly Dictionary<CatalogSection, (long Version, Task<SavedSection> Reading)> _sections = [];

    private readonly Dictionary<ProviderItemId, Task<CatalogItem?>> _pages = [];

    private readonly Dictionary<ProviderItemId, CardFacts> _known = [];

    private readonly ConcurrentDictionary<ProviderItemId, (CatalogItem Item, CollectionPlace Place)> _listed = new();

    private Task _last = Task.CompletedTask;

    private bool _stopped;

    internal static readonly TimeSpan KindWait = TimeSpan.FromSeconds(3);

    public void Listed(ProviderItemId collection, IReadOnlyList<CatalogItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        for (var position = 0; position < items.Count; position++)
        {
            _listed[items[position].Id] = (items[position], new CollectionPlace(collection, position));
        }
    }

    public async Task LearnAsync(InstalledRelease? release, CancellationToken cancellationToken)
    {
        if (release is null)
        {
            return;
        }

        try
        {
            await Dispatcher.UIThread.InvokeAsync(() => AskAsync(release.Item, cancellationToken)).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
#pragma warning disable CA1031
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }

    public async Task<IReadOnlyDictionary<ProviderItemId, LoadRank>> KnownRanksAsync(IReadOnlyCollection<ProviderItemId> items, CancellationToken cancellationToken)
    {
        var ranks = new Dictionary<ProviderItemId, LoadRank>();
        try
        {
            await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                foreach (var item in items)
                {
                    ranks[item] = new LoadRank((await GroupAsync(item, cancellationToken)).Group, Files: null, _listed.GetValueOrDefault(item).Place);
                }
            }).ConfigureAwait(false);
        }
#pragma warning disable CA1031
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
        }

        return ranks;
    }

    private async Task AskAsync(ProviderItemId item, CancellationToken cancellationToken)
    {
        if ((await GroupAsync(item, cancellationToken)).Settled)
        {
            return;
        }

        using var wait = new CancellationTokenSource(KindWait, time);
        using var asking = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, wait.Token);
        try
        {
            if (facts is not null && _listed.TryGetValue(item, out var listed))
            {
                List<ProviderItemId> unsure = [item];
                foreach (var other in _listed.Where(other => other.Key != item && other.Key.Section == item.Section && other.Value.Place.Collection == listed.Place.Collection))
                {
                    if (unsure.Count < GetCardFacts.MaxBatch && !(await GroupAsync(other.Key, asking.Token)).Settled)
                    {
                        unsure.Add(other.Key);
                    }
                }

                await BatchAsync(facts, item.Section, unsure, asking.Token);
                if ((await GroupAsync(item, asking.Token)).Settled)
                {
                    return;
                }
            }

            await ItemAsync(item, asking.Token);
            if ((await GroupAsync(item, asking.Token)).Settled)
            {
                return;
            }

            await foreach (var _ in TagsAsync([item], asking.Token))
            {
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task<(LoadGroup Group, bool Settled)> GroupAsync(ProviderItemId item, CancellationToken cancellationToken)
    {
        if (item.Section == CatalogSection.Sound)
        {
            return (LoadGroup.Sounds, true);
        }

        var (saved, categories) = await FindAsync(item, asks: false, cancellationToken);
        var known = _known.GetValueOrDefault(item);
        foreach (var shown in new[] { saved, _listed.GetValueOrDefault(item).Item }.OfType<CatalogItem>())
        {
            if (TagOf(shown, categories, known) is not { } tag || (tag.Kind == CatalogKind.Other && (shown.Root ?? known?.Root ?? shown.Category) is { } root && !CatalogTag.IsRoot(root)))
            {
                continue;
            }

            var everyHero = tag is { Kind: CatalogKind.Skin, Hero: null } && (known is { Root: { } skins, Category: { } leaf }
                ? leaf.Id == skins.Id
                : _pages.GetValueOrDefault(item) is { IsCompletedSuccessfully: true, Result.Category: { } only } && CatalogTag.IsRoot(only, CatalogKind.Skin));
            return (LoadRank.GroupOf(item.Section, tag.Kind, everyHero), tag.Kind != CatalogKind.Skin || tag.Hero is not null || everyHero);
        }

        return (LoadRank.GroupOf(item.Section, null), false);
    }

    public void AskAgain() => _stopped = false;

    public ThumbnailSource? HeadOf(Uri? icon) => icon is not null && thumbnails is not null ? new ThumbnailSource(thumbnails, icon, ThumbnailSpec.Icon) : null;

    public async Task<ThumbnailSource?> ForAsync(InstalledRelease? release, CancellationToken cancellationToken)
    {
        if (thumbnails is null || release is null)
        {
            return null;
        }

        return (await ItemAsync(release.Item, cancellationToken))?.QuickImage is { } image
            ? new ThumbnailSource(thumbnails, image, ThumbnailSpec.Card)
            : null;
    }

    public async Task<ThumbnailSource?> OnDiskAsync(ProviderItemId item, CancellationToken cancellationToken) =>
        thumbnails is not null && (await FindAsync(item, asks: false, cancellationToken)).Item?.QuickImage is { } image
            ? new ThumbnailSource(thumbnails, image, ThumbnailSpec.Card) { OnDiskOnly = true }
            : null;

    public async Task<CatalogItem?> ItemAsync(ProviderItemId item, CancellationToken cancellationToken) =>
        (await FindAsync(item, asks: true, cancellationToken)).Item;

    public Task<LibraryPublication?> PublicationAsync(InstalledRelease? release, CancellationToken cancellationToken) =>
        DescribeAsync(release, asks: true, cancellationToken);

    public Task<LibraryPublication?> KnownPublicationAsync(InstalledRelease? release, CancellationToken cancellationToken) =>
        DescribeAsync(release, asks: false, cancellationToken);

    public async IAsyncEnumerable<IReadOnlyDictionary<ProviderItemId, CatalogTag>> TagsAsync(IReadOnlyCollection<ProviderItemId> items,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (facts is null)
        {
            yield break;
        }

        var unsure = new List<ProviderItemId>();
        foreach (var section in items.Distinct().GroupBy(item => item.Section))
        {
            var saved = await Section(section.Key, anyVersion: false, cancellationToken);
            unsure.AddRange(section.Where(item => !saved.Items.ContainsKey(item.Id)));
            foreach (var batch in section.Where(item => saved.Items.ContainsKey(item.Id) && !IsGone(item)).Chunk(GetCardFacts.MaxBatch))
            {
                var (tags, failure) = await BatchAsync(facts, section.Key, batch, cancellationToken);
                if (failure is null)
                {
                    yield return tags;
                }
                else if (failure == CatalogFailureKind.InvalidResponse)
                {
                    unsure.AddRange(batch.Where(item => TagOf(saved.Items[item.Id], saved.Categories, null) is null or { Kind: CatalogKind.Skin, Hero: null }));
                }
                else
                {
                    yield break;
                }
            }
        }

        foreach (var section in unsure.GroupBy(item => item.Section))
        {
            foreach (var batch in section.Chunk(GetCardFacts.MaxBatch))
            {
                var there = new List<ProviderItemId>();
                foreach (var item in batch)
                {
                    if (Page(item) is { } page && await page.WaitAsync(cancellationToken) is not null)
                    {
                        there.Add(item);
                    }
                }

                if (there.Count > 0 && await BatchAsync(facts, section.Key, there, cancellationToken) is { Failure: null } read)
                {
                    yield return read.Tags;
                }
            }
        }
    }

    private async Task<(IReadOnlyDictionary<ProviderItemId, CatalogTag> Tags, CatalogFailureKind? Failure)> BatchAsync(GetCardFacts read, CatalogSection section,
        IReadOnlyCollection<ProviderItemId> batch, CancellationToken cancellationToken)
    {
        var found = new Dictionary<ProviderItemId, CatalogTag>();
        try
        {
            foreach (var (id, known) in await read.ExecuteAsync(section, [.. batch.Select(item => item.Id)], cancellationToken))
            {
                var item = new ProviderItemId(CatalogProvider.GameBanana, section, id);
                _known[item] = known;
                var (shown, categories) = await FindAsync(item, asks: false, cancellationToken);
                if (shown is not null && TagOf(shown, categories, known) is { } tag)
                {
                    found[item] = tag;
                }
            }

            return (found, null);
        }
        catch (CatalogUnavailableException exception)
        {
            return (found, exception.Failure.Kind);
        }
    }

    private async Task<LibraryPublication?> DescribeAsync(InstalledRelease? release, bool asks, CancellationToken cancellationToken)
    {
        if (release is null)
        {
            return null;
        }

        var (shown, categories) = await FindAsync(release.Item, asks, cancellationToken);
        if (shown is null)
        {
            return null;
        }

        var tag = TagOf(shown, categories, _known.GetValueOrDefault(release.Item));
        var icon = tag?.HeroIcon ?? (tag?.Hero is { } hero ? categories.FirstOrDefault(category => category.Icon is not null && category.Name == hero)?.Icon : null);
        return new LibraryPublication(tag?.Hero, tag?.Kind, shown, icon);
    }

    private bool IsGone(ProviderItemId item) => _pages.GetValueOrDefault(item) is { IsCompletedSuccessfully: true, Result: null };

    private static CatalogTag? TagOf(CatalogItem item, IReadOnlyList<CatalogCategory> categories, CardFacts? known)
    {
        var complete = item.Root is null && known is { Root: { } root, Category: { } leaf } && leaf.Id != root.Id
            ? item with { Root = root, Category = leaf }
            : item;
        return complete.Root is not null || known?.Root is not null || (complete.Category is { } category && CatalogTag.IsRoot(category))
            ? CatalogTag.Of(complete, categories, known?.Parent, known?.Category)
            : null;
    }

    private async Task<(CatalogItem? Item, IReadOnlyList<CatalogCategory> Categories)> FindAsync(ProviderItemId item, bool asks, CancellationToken cancellationToken)
    {
        if (_pages.TryGetValue(item, out var asked) && (asks || asked.IsCompleted) && await asked.WaitAsync(cancellationToken) is { } read)
        {
            return (read, (await Section(item.Section, anyVersion: true, cancellationToken)).Categories);
        }

        var saved = await Section(item.Section, anyVersion: false, cancellationToken);
        if (saved.Items.TryGetValue(item.Id, out var known))
        {
            return (known, saved.Categories);
        }

        return (asks && Page(item) is { } page ? await page.WaitAsync(cancellationToken) : null, saved.Categories);
    }

    private Task<CatalogItem?>? Page(ProviderItemId item)
    {
        if (_pages.TryGetValue(item, out var page))
        {
            return page;
        }

        if (details is null || _stopped)
        {
            return null;
        }

        _pages[item] = page = ReadPageAsync(details, item, _last);
        _last = page;
        return page;
    }

    private async Task<CatalogItem?> ReadPageAsync(GetModDetail read, ProviderItemId item, Task before)
    {
        await Task.Yield();
        await before.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        if (_stopped)
        {
            _pages.Remove(item);
            return null;
        }

        try
        {
            var profile = (await read.ExecuteAsync(item, CancellationToken.None, preview: true)).Profile;
            _stopped |= Stops(profile.Freshness.Fallback);
            return profile.Item;
        }
        catch (CatalogUnavailableException exception) when (exception.Failure.Kind is CatalogFailureKind.NotFound or CatalogFailureKind.Retired)
        {
            return null;
        }
        catch (CatalogUnavailableException exception)
        {
            _stopped |= Stops(exception.Failure);
            _pages.Remove(item);
            return null;
        }
        catch
        {
            _pages.Remove(item);
            throw;
        }
    }

    private static bool Stops(CatalogFailure? failure) => failure?.Kind is CatalogFailureKind.Offline or CatalogFailureKind.Limited;

    private Task<SavedSection> Section(CatalogSection section, bool anyVersion, CancellationToken cancellationToken)
    {
        var version = catalog.Version;
        if (!_sections.TryGetValue(section, out var last) || (last.Version != version && !anyVersion) || last.Reading.IsFaulted)
        {
            _sections[section] = last = (version, ReadAsync(section));
        }

        return last.Reading.WaitAsync(cancellationToken);
    }

    private async Task<SavedSection> ReadAsync(CatalogSection section)
    {
        var content = await catalog.ReadAsync(section, CancellationToken.None).ConfigureAwait(false);
        return new SavedSection(content.Items.DistinctBy(known => known.Id.Id).ToDictionary(known => known.Id.Id), content.Categories);
    }

    private sealed record SavedSection(Dictionary<long, CatalogItem> Items, IReadOnlyList<CatalogCategory> Categories);
}

public sealed record LibraryPublication(string? Hero, CatalogKind? Kind, CatalogItem Item, Uri? HeroIcon = null);
