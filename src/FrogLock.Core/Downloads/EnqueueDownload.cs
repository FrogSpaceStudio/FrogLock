using FrogLock.Core.Common;
using FrogLock.Core.Operations;

namespace FrogLock.Core.Downloads;

public sealed class EnqueueDownload(IDownloadStore downloads, OperationQueue queue, IOperationLog log, IRangeDownloader transfers, DownloadOptions options,
    TimeProvider time)
{
    public async Task<DownloadJob> ExecuteAsync(DownloadSource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (options.Blocked() is { } blocked)
        {
            throw new FailureException(blocked);
        }

        var now = time.GetUtcNow();
        var job = new DownloadJob(Guid.CreateVersion7(now), source, DownloadState.Queued, now);
        await queue.EnqueueAsync(OperationKind.Download, null, job.Input, batch => downloads.Save(batch, job), cancellationToken).ConfigureAwait(false);
        foreach (var replaced in downloads.ForItem(source.Item)
            .Where(other => other.State == DownloadState.Failed && other.Id != job.Id && CancelDownload.OperationOf(log, other.Id) is null))
        {
            try
            {
                transfers.Discard(replaced.Id);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        return job;
    }
}
