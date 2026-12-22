using System.Globalization;

namespace FrogLock.Core.Catalog;

public sealed record ProviderPage
{
    private ProviderPage(Uri address) => Address = address;

    public Uri Address { get; }

    public static ProviderPage Of(ProviderItemId item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var section = item.Section switch
        {
            CatalogSection.Mod => "mods",
            CatalogSection.Sound => "sounds",
            CatalogSection.Wip => "wips",
            CatalogSection.Collection => "collections",
            _ => throw new ArgumentOutOfRangeException(nameof(item), item.Section, "Sección sin página en GameBanana."),
        };
        return new(new Uri(string.Create(CultureInfo.InvariantCulture, $"https://gamebanana.com/{section}/{item.Id}")));
    }
}
