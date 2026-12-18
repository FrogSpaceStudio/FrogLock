using FrogLock.Core.Common;
using FrogLock.Core.Library;

namespace FrogLock.Core.Profiles;

public sealed class EditDraft(IProfileStore profiles, ILibraryStore library, CheckApproval approval, IWriteBatch writes)
{
    public Task<ChosenLayers> ExecuteAsync(DraftOrder order, CancellationToken cancellationToken) => ExecuteAsync(order, profileId: null, cancellationToken);

    public async Task<ChosenLayers> ExecuteAsync(DraftOrder order, Guid? profileId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        var hasProfile = profiles.Current() is not null;
        if (!hasProfile || order is ActivateEntry)
        {
            if (ProfileDraft.BlockOf(hasProfile, library.Find(order.EntryId), entry => approval.Execute(entry.SelectedPackages).Count == entry.SelectedPackages.Count) is { } block)
            {
                throw new EntryNotChoosableException(order.EntryId, block);
            }
        }

        return await writes.ExecuteAsync(batch =>
        {
            var target = profileId is { } id ? profiles.Find(batch, id) ?? throw new ProfileNotFoundException(id) : profiles.Current(batch)!;
            var chosen = new ChosenLayers(profiles.GlobalLayer(batch), profiles.Draft(batch, target.Id));
            var edited = chosen.With(order);
            if (!ReferenceEquals(edited.Global, chosen.Global))
            {
                profiles.SaveGlobalLayer(batch, edited.Global);
            }

            if (!ReferenceEquals(edited.Profile, chosen.Profile))
            {
                profiles.SaveDraft(batch, edited.Profile);
            }

            return edited;
        }, cancellationToken).ConfigureAwait(false);
    }
}

public sealed class EntryNotChoosableException(Guid entryId, ChoiceBlock reason)
    : InvalidOperationException($"La entrada {entryId} no se puede elegir: {reason}.")
{
    public Guid EntryId { get; } = entryId;

    public ChoiceBlock Reason { get; } = reason;
}
