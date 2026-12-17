using FrogLock.Core.Common;

namespace FrogLock.Core.Inspection;

public sealed class ExtractVpkSets(IPackageWorker worker, IInspectionStore inspections, IWriteBatch writes)
{
    public Task<IReadOnlyList<ExtractedSet>> ExecuteAsync(InspectionReport inspected, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(inspected);
        if (inspected.Verdict != InspectionVerdict.Completed)
        {
            throw new ArgumentException($"Solo se extrae de una inspección completa, y esta dio {inspected.Verdict}.", nameof(inspected));
        }

        return inspected.Sets.Any(set => set.IsComplete)
            ? IsolationGate.RunAsync(inspections, writes, () => worker.ExtractAsync(inspected, cancellationToken))
            : Task.FromResult<IReadOnlyList<ExtractedSet>>([]);
    }
}
