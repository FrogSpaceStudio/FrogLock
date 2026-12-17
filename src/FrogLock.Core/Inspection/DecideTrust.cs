using FrogLock.Core.Common;

namespace FrogLock.Core.Inspection;

public sealed class DecideTrust(IInspectionStore inspections, IWriteBatch writes, TimeProvider time)
{
    public async Task<TrustDecision> ExecuteAsync(InspectionReport report, TrustVerdict verdict, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (verdict == TrustVerdict.Approved && report.Verdict != InspectionVerdict.Completed)
        {
            throw new FailureException(new Failure(FailureCode.ApprovalRefused)
            {
                Number = (long)report.Verdict,
                Limit = report.Inspector.Policy,
                Subject = report.Inspector.Inspector,
            });
        }

        var decision = new TrustDecision(report.Artifact, report.Inspector, verdict, time.GetUtcNow());
        await writes.ExecuteAsync(batch => inspections.SaveDecision(batch, decision), cancellationToken).ConfigureAwait(false);
        return decision;
    }
}
