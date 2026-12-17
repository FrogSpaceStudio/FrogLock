namespace FrogLock.Core.Catalog;

public sealed class GetModUpdates(ICatalogProvider provider, CatalogAccess access)
{
    public async Task<IReadOnlyList<ModUpdate>> ExecuteAsync(ModProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!profile.HasUpdates && profile.UpdatesCount == 0)
        {
            return [];
        }

        access.ThrowIfBlocked();
        return await provider.GetUpdatesAsync(profile.Item.Id, cancellationToken).ConfigureAwait(false);
    }
}
