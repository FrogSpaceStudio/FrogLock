using FrogLock.Core.Common;

namespace FrogLock.Core.Inspection;

public sealed class InspectArtifact(IPackageWorker worker, IInspectionStore inspections, IWriteBatch writes)
{
    public Task<InspectionReport> ExecuteAsync(Sha256 artifact, CancellationToken cancellationToken) =>
        IsolationGate.RunAsync(inspections, writes, async () =>
        {
            if (inspections.FindReport(artifact, worker.Inspector) is { } known && !MayBeReadNow(known))
            {
                return known;
            }

            var report = await worker.InspectAsync(artifact, cancellationToken).ConfigureAwait(false);
            await writes.ExecuteAsync(batch => inspections.SaveReport(batch, report), cancellationToken).ConfigureAwait(false);
            return report;
        });

    private static bool MayBeReadNow(InspectionReport report) =>
        report.Problems.Any(problem => problem.Kind is ProblemKind.RarArchive or ProblemKind.RarReaderMissing or ProblemKind.CorruptArchive);
}
