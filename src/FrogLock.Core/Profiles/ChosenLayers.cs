using FrogLock.Core.Deployment;

namespace FrogLock.Core.Profiles;

public sealed record GlobalLayer(IReadOnlyList<Guid> Entries)
{
    public static GlobalLayer Empty { get; } = new([]);
}

public readonly record struct Placement(Layer Layer, int Position);

public sealed record ChosenLayers(GlobalLayer Global, ProfileDraft Profile)
{
    public IReadOnlyList<Guid> EntriesOf(Layer layer) => layer == Layer.Global
        ? Global.Entries
        : [.. Profile.Entries.Where(entry => !Global.Entries.Contains(entry))];

    public IReadOnlyDictionary<Guid, Placement> Placements()
    {
        var placements = new Dictionary<Guid, Placement>();
        foreach (var layer in Enum.GetValues<Layer>())
        {
            var entries = EntriesOf(layer);
            for (var position = 0; position < entries.Count; position++)
            {
                placements.TryAdd(entries[position], new Placement(layer, position));
            }
        }

        return placements;
    }

    public Placement? PlacementOf(Guid entryId) => Placements().TryGetValue(entryId, out var placement) ? placement : null;

    internal ChosenLayers With(DraftOrder order)
    {
        var id = order.EntryId;
        var inGlobal = Global.Entries.Contains(id);
        switch (order)
        {
            case ActivateEntry when inGlobal:
                return this;
            case ActivateEntry or DeactivateEntry:
                var draft = Profile.With(order);
                var global = order is DeactivateEntry && inGlobal ? new GlobalLayer([.. Global.Entries.Where(entry => entry != id)]) : Global;
                return ReferenceEquals(draft, Profile) && ReferenceEquals(global, Global) ? this : new ChosenLayers(global, draft);
            case MoveEntry move when PlacementOf(id) is { } from:
                var to = new Placement(move.Layer, Math.Clamp(move.Position, 0, EntriesOf(move.Layer).Count - (from.Layer == move.Layer ? 1 : 0)));
                return to == from ? this : MovedTo(id, to);
            default:
                return this;
        }
    }

    private ChosenLayers MovedTo(Guid id, Placement to)
    {
        var global = Global.Entries.Where(entry => entry != id).ToList();
        var draft = Profile.Entries.Where(entry => entry != id).ToList();
        if (to.Layer == Layer.Global)
        {
            global.Insert(to.Position, id);
        }
        else
        {
            var visible = draft.Where(entry => !global.Contains(entry)).ToList();
            draft.Insert(to.Position < visible.Count ? draft.IndexOf(visible[to.Position]) : draft.Count, id);
        }

        return new ChosenLayers(
            global.SequenceEqual(Global.Entries) ? Global : new GlobalLayer(global),
            draft.SequenceEqual(Profile.Entries) ? Profile : Profile with { Entries = draft });
    }
}
