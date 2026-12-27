namespace FrogLock.Core.Catalog;

public sealed class GetSoundSample(ICatalogProvider provider, CatalogAccess access)
{
    public async Task<Uri?> ExecuteAsync(CatalogItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Audio is not null)
        {
            return item.Audio;
        }

        access.ThrowIfBlocked();
        return (await provider.GetProfileAsync(item.Id, cancellationToken).ConfigureAwait(false)).Item.Audio;
    }
}
