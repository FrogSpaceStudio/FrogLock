using FrogLock.Core.Catalog;

namespace FrogLock.Core.Library.Updates;

public sealed class CheckForUpdates(ILibraryStore library, GetModDetail detail, TimeProvider time)
{
    public async Task<UpdateOffer?> ExecuteAsync(Guid entryId, CancellationToken cancellationToken)
    {
        if (library.Find(entryId) is not { Release: { } installed } entry)
        {
            return null;
        }

        try
        {
            var shown = await detail.ExecuteAsync(installed.Item, cancellationToken).ConfigureAwait(false);
            return Compare(entry, shown.Profile, time.GetUtcNow());
        }
        catch (CatalogUnavailableException exception)
        {
            return new UpdateOffer(entry.Id, UpdateState.CouldNotCheck, installed, null, false, time.GetUtcNow(), exception.Failure);
        }
    }

    public static UpdateOffer Compare(LibraryEntry entry, ModProfile current, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(current);
        var installed = entry.Release ?? throw new ArgumentException("Una entrada local no tiene oferta del proveedor.", nameof(entry));
        if (current.Release.Item != installed.Item)
        {
            throw new ArgumentException($"La ficha es de {current.Release.Item}, no de {installed.Item}.", nameof(current));
        }

        var release = current.Release;
        if (current.Freshness.Fallback is { } fallback)
        {
            return new UpdateOffer(entry.Id, UpdateState.CouldNotCheck, installed, release, current.IsObsolete, current.Freshness.SavedAt, fallback);
        }

        var state = release.Files.Count == 0 ? UpdateState.Withdrawn
            : installed.CameFromAnotherManager ? installed.Files.All(known => release.Files.Any(file => file.Id == known.Id)) ? UpdateState.UpToDate : UpdateState.OfferChanged
            : release.OfferHash != installed.OfferHash || installed.Files.Any(known =>
                release.Files.FirstOrDefault(file => file.Id == known.Id) is { } offered && !UpdateOffer.Same(known, offered)) ? UpdateState.OfferChanged
            : release.Version != installed.Version ? UpdateState.NewVersion
            : UpdateState.UpToDate;
        return new UpdateOffer(entry.Id, state, installed, release, current.IsObsolete, at);
    }
}
