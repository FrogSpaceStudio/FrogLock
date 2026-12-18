using FrogLock.Core.Catalog;
using FrogLock.Core.Inspection.Media;
using FrogLock.Core.Library;
using FrogLock.Desktop.Controls;

namespace FrogLock.Desktop.Features.Library;

public sealed class LibraryImages(ILocalCatalog catalog, RequestThumbnail? thumbnails = null, GetCardFacts? facts = null)
{
    private readonly Dictionary<CatalogSection, Task<SavedSection>> _sections = [];

    public async Task<ThumbnailSource?> ForAsync(InstalledRelease? release, CancellationToken cancellationToken)
    {
        if (thumbnails is null || release is null)
        {
            return null;
        }

        var (shown, _) = await PublicationAsync(release.Item, cancellationToken);
        return shown?.QuickImage is { } image
            ? new ThumbnailSource(thumbnails, image, ThumbnailSpec.Card)
            : null;
    }

    public async Task<LibraryPublication?> PublicationAsync(InstalledRelease? release, CancellationToken cancellationToken)
    {
        if (release is null)
        {
            return null;
        }

        var (shown, categories) = await PublicationAsync(release.Item, cancellationToken);
        if (shown is null)
        {
            return null;
        }

        var tag = CatalogTag.Of(shown, categories);
        var icon = tag.Hero is { } hero ? categories.FirstOrDefault(category => category.Icon is not null && category.Name == hero)?.Icon : null;
        return new LibraryPublication(tag.Hero, tag.Kind, shown, icon);
    }

    public async Task<IReadOnlyDictionary<ProviderItemId, long>> DownloadsAsync(IReadOnlyCollection<ProviderItemId> items, CancellationToken cancellationToken)
    {
        var found = new Dictionary<ProviderItemId, long>();
        if (facts is null)
        {
            return found;
        }

        foreach (var section in items.GroupBy(item => item.Section))
        {
            try
            {
                foreach (var (id, known) in await facts.ExecuteAsync(section.Key, [.. section.Select(item => item.Id)], cancellationToken))
                {
                    if (known.Metrics.Downloads is { } downloads)
                    {
                        found[new ProviderItemId(CatalogProvider.GameBanana, section.Key, id)] = downloads;
                    }
                }
            }
            catch (CatalogUnavailableException)
            {
            }
        }

        return found;
    }

    private async Task<(CatalogItem? Item, IReadOnlyList<CatalogCategory> Categories)> PublicationAsync(ProviderItemId item, CancellationToken cancellationToken)
    {
        var saved = await Section(item.Section, cancellationToken);
        if (!saved.Items.ContainsKey(item.Id))
        {
            _sections.Remove(item.Section);
            saved = await Section(item.Section, cancellationToken);
        }

        return (saved.Items.GetValueOrDefault(item.Id), saved.Categories);
    }

    private Task<SavedSection> Section(CatalogSection section, CancellationToken cancellationToken)
    {
        if (!_sections.TryGetValue(section, out var reading))
        {
            reading = ReadAsync(section, cancellationToken);
            _sections[section] = reading;
        }

        return reading;
    }

    private async Task<SavedSection> ReadAsync(CatalogSection section, CancellationToken cancellationToken)
    {
        var content = await catalog.ReadAsync(section, cancellationToken).ConfigureAwait(false);
        return new SavedSection(content.Items.DistinctBy(known => known.Id.Id).ToDictionary(known => known.Id.Id), content.Categories);
    }

    private sealed record SavedSection(Dictionary<long, CatalogItem> Items, IReadOnlyList<CatalogCategory> Categories);
}

public sealed record LibraryPublication(string? Hero, CatalogKind Kind, CatalogItem Item, Uri? HeroIcon = null);
