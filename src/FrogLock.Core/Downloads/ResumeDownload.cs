using FrogLock.Core.Common;
using FrogLock.Core.Operations;

namespace FrogLock.Core.Downloads;

public sealed class ResumeDownload(IDownloadStore downloads, IOperationLog log, OperationQueue queue, DownloadOptions options)
{
    public async Task ExecuteAsync(Guid jobId, CancellationToken cancellationToken, bool? pickedByFrogLock = null)
    {
        var job = downloads.Find(jobId) ?? throw new FailureException(new Failure(FailureCode.DownloadNotFound) { Detail = jobId.ToString() });
        if (CancelDownload.OperationOf(log, job.Id) is not null)
        {
            return;
        }

        if (job.State == DownloadState.Cancelled)
        {
            throw new FailureException(new Failure(FailureCode.DownloadCancelledNotResumable));
        }

        if (options.Blocked() is { } blocked)
        {
            throw new FailureException(blocked);
        }

        var queued = job.State == DownloadState.Completed ? job : job with
        {
            Source = job.Source with { PickedByFrogLock = pickedByFrogLock ?? job.Source.PickedByFrogLock },
            State = DownloadState.Queued,
            Failure = null,
            RetryAt = null,
        };
        await queue.EnqueueAsync(OperationKind.Download, null, job.Input, batch => downloads.Save(batch, queued), cancellationToken).ConfigureAwait(false);
    }
}
