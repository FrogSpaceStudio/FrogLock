using FrogLock.Core.Inspection;

namespace FrogLock.Core.Library.Overlaps;

public sealed class ComputeOverlaps(IVpkIndexStore index, IVpkIndexer worker)
{
    public const string HeroPortraits = "panorama/images/heroes/";

    public OverlapReport Execute(IReadOnlyList<LoadedSet> order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var indexes = index.Find([.. order.Select(item => IndexVpkSets.DirectoryOf(item.Set)).Distinct()], worker.Inspector);
        var holders = new Dictionary<string, List<(int Position, uint Crc32, long Size)>>(StringComparer.OrdinalIgnoreCase);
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
                if (!holders.TryGetValue(entry.Path, out var copies))
                {
                    holders[entry.Path] = copies = [];
                }

                copies.Add((position, entry.Crc32, entry.Size));
            }
        }

        var first = new Dictionary<Guid, int>();
        for (var position = order.Count - 1; position >= 0; position--)
        {
            first[order[position].EntryId] = position;
        }

        var pairs = new SortedDictionary<(int Winner, int Loser), (int Paths, int Portraits)>();
        var portraits = new List<IReadOnlyList<PortraitCopy>>();
        var shared = 0;
        var identical = 0;
        foreach (var (path, all) in holders)
        {
            var copies = all.DistinctBy(copy => order[copy.Position].EntryId).ToList();
            if (copies.Count < 2)
            {
                continue;
            }

            var portrait = path.StartsWith(HeroPortraits, StringComparison.OrdinalIgnoreCase);
            var shown = copies[0];
            var differs = false;
            foreach (var other in copies.Skip(1).Where(copy => (copy.Crc32, copy.Size) != (shown.Crc32, shown.Size)))
            {
                differs = true;
                var key = (first[order[shown.Position].EntryId], first[order[other.Position].EntryId]);
                var (paths, images) = pairs.GetValueOrDefault(key);
                pairs[key] = (paths + 1, images + (portrait ? 1 : 0));
            }

            if (differs)
            {
                shared++;
                if (portrait)
                {
                    portraits.Add([.. copies.Select(copy => new PortraitCopy(order[copy.Position].EntryId, copy.Crc32, copy.Size))]);
                }
            }
            else
            {
                identical++;
            }
        }

        return new OverlapReport(
            [.. pairs.Select(pair => new SetOverlap(order[pair.Key.Winner].EntryId, order[pair.Key.Loser].EntryId, pair.Value.Paths) { HeroPortraits = pair.Value.Portraits })],
            notAnalyzed,
            analyzed,
            shared)
        {
            IdenticalPaths = identical,
            PortraitHolders = portraits,
        };
    }
}

public sealed record LoadedSet(Guid EntryId, VpkSet Set);

public sealed record OverlapReport(IReadOnlyList<SetOverlap> Overlaps, IReadOnlyList<NotAnalyzedSet> NotAnalyzed, int Analyzed, int SharedPaths)
{
    public int IdenticalPaths { get; init; }

    public IReadOnlyList<IReadOnlyList<PortraitCopy>> PortraitHolders { get; init; } = [];

    public IReadOnlyList<Guid> Involved => [.. Overlaps.SelectMany(overlap => new[] { overlap.Winner, overlap.Loser }).Distinct()];

    public IReadOnlyList<SetOverlap> Of(Guid entryId) => [.. Overlaps.Where(overlap => overlap.Winner == entryId || overlap.Loser == entryId)];

    public bool IsAnalyzed(Guid entryId) => NotAnalyzed.All(set => set.EntryId != entryId);
}

public sealed record SetOverlap(Guid Winner, Guid Loser, int Paths)
{
    public int HeroPortraits { get; init; }

    public Guid Other(Guid entryId) => entryId == Winner ? Loser : Winner;
}

public sealed record PortraitCopy(Guid EntryId, uint Crc32, long Size);

public sealed record NotAnalyzedSet(Guid EntryId, ProblemKind? Problem);
