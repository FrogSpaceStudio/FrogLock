using System.Globalization;

namespace FrogLock.Core.Catalog;

public enum CatalogProvider
{
    GameBanana,
}

public enum CatalogSection
{
    Mod,
    Sound,

    Wip,

    Collection,
}

public sealed record ProviderItemId
{
    public ProviderItemId(CatalogProvider provider, CatalogSection section, long id)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(id);
        Provider = provider;
        Section = section;
        Id = id;
    }

    public CatalogProvider Provider { get; }

    public CatalogSection Section { get; }

    public long Id { get; }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Provider}/{Section}/{Id}");
}

public sealed record ProviderFileId
{
    public ProviderFileId(CatalogProvider provider, long id)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(id);
        Provider = provider;
        Id = id;
    }

    public CatalogProvider Provider { get; }

    public long Id { get; }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Provider}/file/{Id}");
}
