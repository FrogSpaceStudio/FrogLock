using FrogLock.Core.Inspection;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Features.PlanReview;

namespace FrogLock.Desktop.Features.Library;

public sealed class ActivateDownloaded(IProfileStore profiles, LibraryDetails details, EditDraft edit, ApplyChosen apply)
{
    public async Task ExecuteAsync(Guid entryId, CancellationToken cancellationToken)
    {
        if (profiles.Current() is null || details.Read(entryId) is not { Trust: TrustState.Approved })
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
