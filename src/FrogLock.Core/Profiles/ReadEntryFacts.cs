using FrogLock.Core.Deployment;
using FrogLock.Core.Library;

namespace FrogLock.Core.Profiles;

public sealed class ReadEntryFacts(IProfileStore profiles, ILibraryStore library, CheckApproval approval)
{
    public IReadOnlyList<EntryFacts> Execute(BaseState? observed)
    {
        var entries = library.Entries();
        var profile = profiles.Current();
        var layers = profile is null ? null : new ChosenLayers(profiles.GlobalLayer(), profiles.Draft(profile.Id));
        var chosen = layers?.Placements() ?? new Dictionary<Guid, Placement>();
        var applied = observed is null ? null : Applied(entries, layers, observed);
        var approved = approval.Execute(profile is null ? [] : entries.SelectMany(entry => entry.SelectedPackages));
        return [.. entries.Select(entry => new EntryFacts(
            entry.Id,
            chosen.TryGetValue(entry.Id, out var placement) ? placement : null,
            applied is null ? new InGame.NotChecked() : applied.GetValueOrDefault(entry.Id) ?? new InGame.NotApplied(),
            ProfileDraft.BlockOf(profile is not null, entry, found => found.SelectedPackages.All(approved.Contains))))];
    }

    private static Dictionary<Guid, InGame> Applied(IReadOnlyList<LibraryEntry> entries, ChosenLayers? layers, BaseState observed)
    {
        var onDisk = observed.Files.ToDictionary(file => file.Path, StringComparer.Ordinal);
        var slots = new Dictionary<Slot, List<(VpkPart Part, ManifestEntry Entry)>>();
        foreach (var entry in observed.Manifest?.Files ?? [])
        {
            if (Slot.TryParse(entry.Path, out var slot, out var part))
            {
                if (!slots.TryGetValue(slot, out var files))
                {
                    slots[slot] = files = [];
                }

                files.Add((part, entry));
            }
        }

        var keys = slots.ToDictionary(slot => slot.Key, slot => KeyOf(slot.Value.Select(file => (file.Part.Suffix, file.Entry.Sha256))));
        var wanted = entries.Where(entry => entry.Selection is not null).ToDictionary(entry => entry.Id,
            entry => entry.Selection!.Sets.Select(set => KeyOf(set.Members.Select(member => (member.Part, member.Sha256.Hex)))).ToList());
        var claimed = new Dictionary<Slot, Guid>();
        var asChosen = new HashSet<Guid>();
        foreach (var layer in layers is null ? Enumerable.Empty<Layer>() : Enum.GetValues<Layer>())
        {
            var next = 0;
            foreach (var id in layers!.EntriesOf(layer).Where(wanted.ContainsKey))
            {
                var expected = wanted[id].Select((key, index) => (Slot: new Slot(layer, next + index), Key: key)).ToList();
                next += expected.Count;
                if (expected.All(set => keys.GetValueOrDefault(set.Slot) == set.Key && !claimed.ContainsKey(set.Slot)))
                {
                    expected.ForEach(set => claimed[set.Slot] = id);
                    asChosen.Add(id);
                }
            }
        }

        var free = keys.Where(slot => !claimed.ContainsKey(slot.Key))
            .GroupBy(slot => slot.Value)
            .ToDictionary(group => group.Key, group => group.Select(slot => slot.Key).OrderBy(slot => slot.Order).ToList());
        foreach (var entry in entries.Where(entry => wanted.ContainsKey(entry.Id) && !asChosen.Contains(entry.Id)))
        {
            var sets = wanted[entry.Id];
            if (free.GetValueOrDefault(sets[0]) is not { Count: > 0 })
            {
                continue;
            }

            foreach (var key in sets)
            {
                if (free.GetValueOrDefault(key) is { Count: > 0 } candidates)
                {
                    claimed[candidates[0]] = entry.Id;
                    candidates.RemoveAt(0);
                }
            }
        }

        var filesOf = claimed.GroupBy(pair => pair.Value).ToDictionary(group => group.Key, group => group.SelectMany(pair => slots[pair.Key]).ToList());
        var applied = new Dictionary<Guid, InGame>();
        foreach (var layer in Enum.GetValues<Layer>())
        {
            var position = 0;
            foreach (var slot in slots.Keys.Where(slot => slot.Layer == layer).OrderBy(slot => slot.Position))
            {
                if (!claimed.TryGetValue(slot, out var id))
                {
                    position++;
                }
                else if (!applied.ContainsKey(id))
                {
                    applied[id] = new InGame.Applied(new Placement(layer, position++), DiskOf(filesOf[id], onDisk), asChosen.Contains(id));
                }
            }
        }

        return applied;
    }
    private static string KeyOf(IEnumerable<(string Part, string Sha256)> files) =>
        string.Join('|', files.Order().Select(file => file.Part + ":" + file.Sha256));

    private static DiskState DiskOf(List<(VpkPart Part, ManifestEntry Entry)> files, Dictionary<string, ObservedFile> onDisk)
    {
        var states = files.Select(file => onDisk.GetValueOrDefault(file.Entry.Path) switch
        {
            null => DiskState.Missing,
            { ContentChanged: false } found when found.Identity == file.Entry.Identity => DiskState.Matches,
            _ => DiskState.ChangedOutside,
        }).ToList();
        return states.Contains(DiskState.Missing) ? DiskState.Missing
            : states.Contains(DiskState.ChangedOutside) ? DiskState.ChangedOutside
            : DiskState.Matches;
    }
}

public sealed record EntryFacts(Guid EntryId, Placement? Chosen, InGame Game, ChoiceBlock? CannotChoose)
{
    public PendingChange? Pending => Game switch
    {
        InGame.Applied when Chosen is null => PendingChange.Remove,
        InGame.Applied applied => applied.AsChosen ? PendingChange.None : PendingChange.Move,
        InGame.NotApplied => Chosen is null ? PendingChange.None : PendingChange.Add,
        _ => null,
    };
}

public abstract record InGame
{
    public sealed record NotChecked : InGame;

    public sealed record NotApplied : InGame;

    public sealed record Applied(Placement At, DiskState Disk, bool AsChosen = true) : InGame;
}

public enum DiskState
{
    Matches,

    ChangedOutside,

    Missing,
}

public enum PendingChange
{
    None,
    Add,
    Remove,
    Move,
}
