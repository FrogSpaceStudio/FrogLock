using FrogLock.Core.Common;
using FrogLock.Core.Operations;
using FrogLock.Core.Store;

namespace FrogLock.Core.Downloads;

public sealed class CancelDownload(IDownloadStore downloads, IRangeDownloader transfers, IBlobStore blobs, IOperationLog log, OperationQueue queue,
    IWriteBatch writes)
{
    public async Task ExecuteAsync(Guid jobId, CancellationToken cancellationToken)
    {
        if (downloads.Find(jobId) is not { } job || job.State == DownloadState.Cancelled)
        {
            return;
        }

        await MarkCancelledAsync(job, cancellationToken).ConfigureAwait(false);
        var running = OperationOf(log, job.Id) is { } operation && await queue.CancelAsync(operation.Id, cancellationToken).ConfigureAwait(false);
        if (!running)
        {
            transfers.Discard(job.Id);
        }
    }

    internal static Operation? OperationOf(IOperationLog log, Guid jobId)
    {
        var input = jobId.ToString("D");
        return log.Unfinished().FirstOrDefault(operation => operation.Kind == OperationKind.Download && operation.Input == input);
    }

    internal async Task StoppedAsync(Guid jobId)
    {
        if (downloads.Find(jobId) is not { } job || job.State == DownloadState.Paused)
        {
            return;
        }

        transfers.Discard(jobId);
        if (job.State != DownloadState.Cancelled)
        {
            await MarkCancelledAsync(job, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private Task MarkCancelledAsync(DownloadJob job, CancellationToken cancellationToken) =>
        writes.ExecuteAsync(batch =>
        {
            if (job.Content is { } content)
            {
                blobs.RemoveReference(batch, new ArtifactRef(content, job.Holder));
            }

            downloads.Save(batch, job with { State = DownloadState.Cancelled, RetryAt = null });
        }, cancellationToken);
}
