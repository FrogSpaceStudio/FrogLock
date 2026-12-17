using FrogLock.Core.Common;

namespace FrogLock.Core.Inspection;

public sealed class RunIsolationSelfTest(IPackageWorker worker, IInspectionStore inspections, IWriteBatch writes, TimeProvider time)
{
    public async Task<IsolationStatus> ExecuteAsync(CancellationToken cancellationToken)
    {
        var evidence = await worker.RunSelfTestAsync(cancellationToken).ConfigureAwait(false);
        var status = IsolationStatus.Evaluate(evidence, time.GetUtcNow());
        await writes.ExecuteAsync(batch => inspections.SaveIsolationCheck(batch, status), cancellationToken).ConfigureAwait(false);
        return status;
    }
}
