using FrogLock.Core.Inspection;
using FrogLock.Core.Library;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Features.Explore;
using FrogLock.Desktop.Features.PlanReview;

namespace FrogLock.Desktop.Features.Library;

public sealed class ActivateDownloaded(IProfileStore profiles, ILibraryStore library, LibraryDetails details, EditDraft edit, ApplyChosen apply, CollectionInstalls collections)
{
    public async Task ExecuteAsync(Guid entryId, CancellationToken cancellationToken)
    {
        var approved = details.Read(entryId) is { Trust: TrustState.Approved };

        if (library.Find(entryId) is { } entry && await collections.ArrivedAsync(entry, approved, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        if (profiles.Current() is null || !approved)
        {
            return;
        }

        try
        {
            await edit.ExecuteAsync(new ActivateEntry(entryId), cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            return;
        }

        await apply.RequestAsync().ConfigureAwait(false);
    }
}
