using FrogLock.Core.Inspection;
using FrogLock.Core.Library;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Features.Explore;
using FrogLock.Desktop.Features.PlanReview;

namespace FrogLock.Desktop.Features.Library;

public sealed class ActivateDownloaded(IProfileStore profiles, ILibraryStore library, LibraryDetails details, LibraryImages images, ReadLoadRanks ranks, EditDraft edit,
    ApplyChosen apply, CollectionInstalls collections)
{
    public async Task ExecuteAsync(Guid entryId, CancellationToken cancellationToken)
    {
        var approved = details.Read(entryId) is { Trust: TrustState.Approved };

        var entry = library.Find(entryId);
        if (entry is not null && await collections.ArrivedAsync(entry, approved, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        if (profiles.Current() is not { } current || !approved)
        {
            return;
        }

        try
        {
            var chosen = profiles.GlobalLayer().Entries.Contains(entryId) || profiles.Draft(current.Id).Entries.Contains(entryId);
            if (!chosen)
            {
                await images.LearnAsync(entry?.Release, cancellationToken).ConfigureAwait(false);
            }

            var read = await ranks.ExecuteAsync(cancellationToken).ConfigureAwait(false);
            await edit.ExecuteAsync(read.Activate(entryId), cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            return;
        }

        await apply.RequestAsync(automatic: true).ConfigureAwait(false);
    }
}
