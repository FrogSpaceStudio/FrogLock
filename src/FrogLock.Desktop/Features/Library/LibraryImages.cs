using FrogLock.Core.Catalog;
using FrogLock.Core.Inspection.Media;
using FrogLock.Core.Library;
using FrogLock.Desktop.Controls;

namespace FrogLock.Desktop.Features.Library;

public sealed class LibraryImages(ILocalCatalog catalog, RequestThumbnail? thumbnails = null)
{
    private const double CardPixels = 220;

    private readonly Dictionary<CatalogSection, Task<SavedSection>> _sections = [];

    public async Task<ThumbnailSource?> ForAsync(InstalledRelease? release, CancellationToken cancellationToken)
    {
        if (thumbnails is null || release is null)
        {
            return null;
        }

        var (shown, _) = await PublicationAsync(release.Item, cancellationToken);
        return shown?.ImageFor(CardPixels) is { } image
            ? new ThumbnailSource(thumbnails, image, ThumbnailSpec.Card)
            : null;
    }

    public async Task<string?> HeroAsync(InstalledRelease? release, CancellationToken cancellationToken)
    {
        if (release is null)
        {
            return null;
        }

        var (shown, categories) = await PublicationAsync(release.Item, cancellationToken);
        return shown is null ? null : CatalogTag.Of(shown, categories).Hero;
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
