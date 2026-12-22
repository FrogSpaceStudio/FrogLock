using FrogLock.Core.Deployment;
using FrogLock.Core.Library;

namespace FrogLock.Core.Profiles;

public sealed record ProfileDraft(Guid ProfileId, IReadOnlyList<Guid> Entries)
{
    internal ProfileDraft With(DraftOrder order)
    {
        var position = IndexOf(order.EntryId);
        return order switch
        {
            ActivateEntry activate when position < 0 => this with { Entries = [.. Entries.Take(PlaceOf(activate)), order.EntryId, .. Entries.Skip(PlaceOf(activate))] },
            DeactivateEntry when position >= 0 => this with { Entries = [.. Entries.Where(entry => entry != order.EntryId)] },
            _ => this,
        };
    }

    internal static ChoiceBlock? BlockOf(bool hasProfile, LibraryEntry? entry, Func<LibraryEntry, bool> approved) => (hasProfile, entry) switch
    {
        (false, _) => ChoiceBlock.NoInstallation,
        (_, null) => ChoiceBlock.NotInLibrary,
        (_, { Selection: null }) => ChoiceBlock.WaitingForSelection,
        (_, { } found) when !approved(found) => ChoiceBlock.ReviewRequired,
        _ => null,
    };

    private int PlaceOf(ActivateEntry order) => Entries.TakeWhile(entry => order.Before?.Contains(entry) != true).Count();

    private int IndexOf(Guid entryId)
    {
        for (var index = 0; index < Entries.Count; index++)
        {
            if (Entries[index] == entryId)
            {
                return index;
            }
        }

        return -1;
    }
}

public abstract record DraftOrder(Guid EntryId);

public sealed record ActivateEntry(Guid EntryId, IReadOnlySet<Guid>? Before = null) : DraftOrder(EntryId);

public sealed record DeactivateEntry(Guid EntryId) : DraftOrder(EntryId);

public sealed record MoveEntry(Guid EntryId, Layer Layer, int Position) : DraftOrder(EntryId);

public enum ChoiceBlock
{
    NoInstallation,

    NotInLibrary,

    WaitingForSelection,

    ReviewRequired,
}
