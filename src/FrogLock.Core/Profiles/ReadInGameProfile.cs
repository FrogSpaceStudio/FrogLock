using FrogLock.Core.Deployment;
using FrogLock.Core.Library;

namespace FrogLock.Core.Profiles;

public sealed class ReadInGameProfile(IProfileStore profiles, ILibraryStore library)
{
    public InGameProfile Execute(IReadOnlyList<EntryFacts> facts, BaseState? observed, Guid? chosen)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (observed is null)
        {
            return new InGameProfile.NotChecked();
        }

        var slots = (observed.Manifest?.Files ?? [])
            .Select(file => Slot.TryParse(file.Path, out var slot, out _) ? slot : (Slot?)null)
            .OfType<Slot>()
            .Where(slot => slot.Layer == Layer.Profile)
            .Distinct()
            .Count();
        if (slots == 0)
        {
            return new InGameProfile.Empty();
        }

        var entries = library.Entries().ToDictionary(entry => entry.Id);
        var items = facts
            .Select(fact => (fact.EntryId, Applied: fact.Game as InGame.Applied))
            .Where(fact => fact.Applied is { At.Layer: Layer.Profile } && entries.GetValueOrDefault(fact.EntryId)?.Selection is not null)
            .OrderBy(fact => fact.Applied!.At.Position)
            .SelectMany(fact => RevisionItem.Of(entries[fact.EntryId]))
            .ToList();
        var unknown = Math.Max(0, slots - items.Count);
        return slots == items.Count && profiles.WithContent(ProfileRevision.HashOf(items), chosen) is [var match, ..]
            ? new InGameProfile.Saved(match, items)
            : new InGameProfile.Unsaved(items, unknown);
    }
}

public abstract record InGameProfile
{
    public virtual IReadOnlyList<RevisionItem> Items => [];

    public sealed record NotChecked : InGameProfile;

    public sealed record Empty : InGameProfile;

    public sealed record Saved(RevisionRef Revision, IReadOnlyList<RevisionItem> Applied) : InGameProfile
    {
        public override IReadOnlyList<RevisionItem> Items => Applied;
    }

    public sealed record Unsaved(IReadOnlyList<RevisionItem> Applied, int Unknown) : InGameProfile
    {
        public override IReadOnlyList<RevisionItem> Items => Applied;
    }
}
