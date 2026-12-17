using FrogLock.Core.Common;
using FrogLock.Core.Operations;

namespace FrogLock.Core.Downloads;

public sealed class PauseDownload(IDownloadStore downloads, IRangeDownloader transfers, IOperationLog log, OperationQueue queue, IWriteBatch writes)
{
    public async Task ExecuteAsync(Guid jobId, CancellationToken cancellationToken)
    {
        var job = downloads.Find(jobId) ?? throw new FailureException(new Failure(FailureCode.DownloadNotFound) { Detail = jobId.ToString() });
        if (job.State is not (DownloadState.Queued or DownloadState.Running or DownloadState.Waiting))
        {
            throw new FailureException(new Failure(FailureCode.DownloadNotPausable));
        }

        if (transfers.PartialLength(job.Id) > 0 && !transfers.CanResume(job.Id))
        {
            throw new FailureException(new Failure(FailureCode.DownloadPauseWouldLose));
        }

        await writes.ExecuteAsync(batch => downloads.Save(batch, job with { State = DownloadState.Paused, RetryAt = null }), cancellationToken)
            .ConfigureAwait(false);
        if (CancelDownload.OperationOf(log, job.Id) is { } operation)
        {
            await queue.CancelAsync(operation.Id, cancellationToken).ConfigureAwait(false);
        }
    }
}
