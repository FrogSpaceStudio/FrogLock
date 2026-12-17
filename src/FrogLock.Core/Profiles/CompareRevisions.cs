using FrogLock.Core.Library;

namespace FrogLock.Core.Profiles;

public sealed class CompareRevisions(ILibraryStore library)
{
    public RevisionDiff Execute(IReadOnlyList<RevisionItem> beforeItems, IReadOnlyList<RevisionItem> afterItems)
    {
        ArgumentNullException.ThrowIfNull(beforeItems);
        ArgumentNullException.ThrowIfNull(afterItems);
        var names = library.Entries().ToDictionary(entry => entry.Id, entry => entry.Name);
        var before = EntrySets.Of(beforeItems);
        var after = EntrySets.Of(afterItems);
        var from = before.Select((item, position) => (item, position)).ToDictionary(pair => pair.item.EntryId);
        var to = after.Select((item, position) => (item, position)).ToDictionary(pair => pair.item.EntryId);
        DiffLine Line(EntrySets item) => new(item.EntryId, names.GetValueOrDefault(item.EntryId), item.Sets[0],
            from.TryGetValue(item.EntryId, out var old) ? old.position : null, to.TryGetValue(item.EntryId, out var now) ? now.position : null);

        var common = after.Where(item => from.ContainsKey(item.EntryId)).Select(item => item.EntryId).ToList();
        var kept = LongestCommonSubsequence([.. before.Where(item => to.ContainsKey(item.EntryId)).Select(item => item.EntryId)], common);
        return new RevisionDiff(
            [.. after.Where(item => !from.ContainsKey(item.EntryId)).Select(Line)],
            [.. before.Where(item => !to.ContainsKey(item.EntryId)).Select(Line)],
            [.. after.Where(item => from.ContainsKey(item.EntryId) && !kept.Contains(item.EntryId)).Select(Line)],
            [.. after.Where(item => from.TryGetValue(item.EntryId, out var old) && !SameSet(old.item, item)).Select(Line)]);
    }

    private static bool SameSet(EntrySets left, EntrySets right) => left.Sets.Select(set => set.Digest).SequenceEqual(right.Sets.Select(set => set.Digest));

    private sealed record EntrySets(Guid EntryId, List<VpkSet> Sets)
    {
        public static List<EntrySets> Of(IReadOnlyList<RevisionItem> items)
        {
            var entries = new List<EntrySets>();
            var at = new Dictionary<Guid, EntrySets>();
            foreach (var item in items)
            {
                if (!at.TryGetValue(item.EntryId, out var entry))
                {
                    entries.Add(at[item.EntryId] = entry = new EntrySets(item.EntryId, []));
                }

                entry.Sets.Add(item.Set);
            }

            return entries;
        }
    }

    private static HashSet<Guid> LongestCommonSubsequence(List<Guid> left, List<Guid> right)
    {
        var lengths = new int[left.Count + 1, right.Count + 1];
        for (var i = left.Count - 1; i >= 0; i--)
        {
            for (var j = right.Count - 1; j >= 0; j--)
            {
                lengths[i, j] = left[i] == right[j] ? lengths[i + 1, j + 1] + 1 : Math.Max(lengths[i + 1, j], lengths[i, j + 1]);
            }
        }

        var kept = new HashSet<Guid>();
        for (int i = 0, j = 0; i < left.Count && j < right.Count;)
        {
            if (left[i] == right[j])
            {
                kept.Add(left[i]);
                i++;
                j++;
            }
            else if (lengths[i + 1, j] >= lengths[i, j + 1])
            {
                i++;
            }
            else
            {
                j++;
            }
        }

        return kept;
    }
}

public sealed record RevisionDiff(IReadOnlyList<DiffLine> Added, IReadOnlyList<DiffLine> Removed, IReadOnlyList<DiffLine> Moved, IReadOnlyList<DiffLine> VariantChanged)
{
    public bool IsEmpty => Added.Count + Removed.Count + Moved.Count + VariantChanged.Count == 0;
}

public sealed record DiffLine(Guid EntryId, string? Name, VpkSet Set, int? Before, int? After);
