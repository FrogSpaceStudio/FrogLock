namespace FrogLock.Core.Catalog;

public sealed class GetModDetail(ICatalogProvider provider, CatalogAccess access)
{
    public async Task<ModDetail> ExecuteAsync(ProviderItemId item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        access.ThrowIfBlocked();
        var profile = await provider.GetProfileAsync(item, cancellationToken).ConfigureAwait(false);
        return new ModDetail(profile, DescriptionSanitizer.Sanitize(profile.DescriptionHtml), DescriptionSanitizer.Sanitize(profile.LicenseHtml));
    }
}
