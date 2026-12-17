using FrogLock.Core.Common;
using FrogLock.Core.Store;

namespace FrogLock.Core.Downloads;

public sealed class VerifyDownload(IDownloadStore downloads, IRangeDownloader transfers, IBlobStore blobs, IWriteBatch writes, TimeProvider time)
{
    public async Task<DownloadJob> ExecuteAsync(DownloadJob job, RangeTransfer transfer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(transfer);
        var verifying = job with { State = DownloadState.Verifying, Restarted = job.Restarted || transfer.Restarted };
        await writes.ExecuteAsync(batch => downloads.Save(batch, verifying), cancellationToken).ConfigureAwait(false);

        StoredBlob blob;
        try
        {
            blob = await blobs.PutAsync(transfer.PartialPath, new ExpectedContent(job.Source.Size, job.Source.Md5Hint), cancellationToken).ConfigureAwait(false);
        }
        catch (ContentMismatchException)
        {
            transfers.Discard(job.Id);
            throw;
        }

        var now = time.GetUtcNow();
        var completed = verifying with { State = DownloadState.Completed, Content = blob.Sha256, Failure = null, RetryAt = null };
        await writes.ExecuteAsync(batch =>
        {
            blobs.RecordArtifact(batch, blob, new ArtifactProvenance(job.Source.File.ToString(), now));
            blobs.AddReference(batch, new ArtifactRef(blob.Sha256, completed.Holder));
            downloads.Save(batch, completed);
        }, cancellationToken).ConfigureAwait(false);
        transfers.Discard(job.Id);
        return completed;
    }
}
