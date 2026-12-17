using FrogLock.Core.Settings;

namespace FrogLock.Core.Catalog;

public enum CatalogConnection
{
    GameBanana,

    Synthetic,
}

public sealed class CatalogAccess(CatalogConnection connection, CurrentSettings settings)
{
    public CatalogConnection Connection => connection;

    public bool IsSample => connection == CatalogConnection.Synthetic;

    public bool AutomaticFullPass => connection == CatalogConnection.Synthetic;

    public ProviderPage? PageOf(ProviderItemId item) => connection == CatalogConnection.GameBanana ? ProviderPage.Of(item) : null;

    public CatalogFailure? Blocked() => settings.Allows(DataFlow.GameBananaCatalog) ? null : CatalogFailure.ConsentDenied;

    internal void ThrowIfBlocked()
    {
        if (Blocked() is { } failure)
        {
            throw new CatalogUnavailableException(failure);
        }
    }
}
