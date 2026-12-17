using FrogLock.Core.Common;
using FrogLock.Core.Inspection;

namespace FrogLock.Core.Library.Overlaps;

public sealed class IndexVpkSets(IVpkIndexer worker, IVpkIndexStore index, IInspectionStore inspections, IWriteBatch writes)
{
    public async Task<IndexedSets> ExecuteAsync(IReadOnlyList<VpkSet> sets, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sets);
        var known = index.Indexed(worker.Inspector);
        var failed = new Dictionary<Sha256, Failure>();
        var indexed = 0;
        foreach (var set in sets.DistinctBy(DirectoryOf).Where(set => !known.Contains(DirectoryOf(set))))
        {
            try
            {
                var built = await IsolationGate.RunAsync(inspections, writes, () => worker.IndexAsync(set, cancellationToken)).ConfigureAwait(false);
                await index.SaveAsync(built, cancellationToken).ConfigureAwait(false);
                indexed++;
            }
            catch (WorkerFailedException exception)
            {
                failed[DirectoryOf(set)] = exception.Failure;
            }
        }

        return new IndexedSets(indexed, failed);
    }

    public static Sha256 DirectoryOf(VpkSet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        return set.Members[0].Sha256;
    }
}

public sealed record IndexedSets(int Indexed, IReadOnlyDictionary<Sha256, Failure> Failed);
