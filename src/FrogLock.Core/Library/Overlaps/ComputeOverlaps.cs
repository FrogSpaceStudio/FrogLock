using FrogLock.Core.Inspection;

namespace FrogLock.Core.Library.Overlaps;

public sealed class ComputeOverlaps(IVpkIndexStore index, IVpkIndexer worker)
{
    public OverlapReport Execute(IReadOnlyList<LoadedSet> order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var indexes = index.Find([.. order.Select(item => IndexVpkSets.DirectoryOf(item.Set)).Distinct()], worker.Inspector);
        var holders = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        var notAnalyzed = new List<NotAnalyzedSet>();
        var analyzed = 0;
        for (var position = 0; position < order.Count; position++)
        {
            if (!indexes.TryGetValue(IndexVpkSets.DirectoryOf(order[position].Set), out var found) || !found.IsIndexed)
            {
                if (notAnalyzed.All(set => set.EntryId != order[position].EntryId))
                {
                    notAnalyzed.Add(new NotAnalyzedSet(order[position].EntryId, found?.Problem));
                }

                continue;
            }

            analyzed++;
            foreach (var entry in found.Entries)
            {
                if (!holders.TryGetValue(entry.Path, out var positions))
                {
                    holders[entry.Path] = positions = [];
                }

                positions.Add(position);
            }
        }

        var first = new Dictionary<Guid, int>();
        for (var position = order.Count - 1; position >= 0; position--)
        {
            first[order[position].EntryId] = position;
        }

        var pairs = new SortedDictionary<(int Winner, int Loser), int>();
        var shared = 0;
        foreach (var entries in holders.Values.Select(positions => positions.Select(position => order[position].EntryId).Distinct().ToList()).Where(entries => entries.Count > 1))
        {
            shared++;
            for (var winner = 0; winner < entries.Count; winner++)
            {
                for (var loser = winner + 1; loser < entries.Count; loser++)
                {
                    var key = (first[entries[winner]], first[entries[loser]]);
                    pairs[key] = pairs.GetValueOrDefault(key) + 1;
                }
            }
        }

        return new OverlapReport(
            [.. pairs.Select(pair => new SetOverlap(order[pair.Key.Winner].EntryId, order[pair.Key.Loser].EntryId, pair.Value))],
            notAnalyzed,
            analyzed,
            shared);
    }
}

public sealed record LoadedSet(Guid EntryId, VpkSet Set);

public sealed record OverlapReport(IReadOnlyList<SetOverlap> Overlaps, IReadOnlyList<NotAnalyzedSet> NotAnalyzed, int Analyzed, int SharedPaths)
{
    public IReadOnlyList<Guid> Involved => [.. Overlaps.SelectMany(overlap => new[] { overlap.Winner, overlap.Loser }).Distinct()];

    public IReadOnlyList<SetOverlap> Of(Guid entryId) => [.. Overlaps.Where(overlap => overlap.Winner == entryId || overlap.Loser == entryId)];

    public bool IsAnalyzed(Guid entryId) => NotAnalyzed.All(set => set.EntryId != entryId);
}

public sealed record SetOverlap(Guid Winner, Guid Loser, int Paths)
{
    public Guid Other(Guid entryId) => entryId == Winner ? Loser : Winner;
}

public sealed record NotAnalyzedSet(Guid EntryId, ProblemKind? Problem);
