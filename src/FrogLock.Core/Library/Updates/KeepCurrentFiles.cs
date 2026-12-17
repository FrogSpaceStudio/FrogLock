using FrogLock.Core.Common;
using FrogLock.Core.Downloads;
using FrogLock.Core.Operations;
using FrogLock.Core.Store;

namespace FrogLock.Core.Library.Updates;

public sealed class KeepCurrentFiles(ILibraryStore library, IDownloadStore downloads, IOperationLog log, CancelDownload cancel, IBlobStore blobs, IWriteBatch writes)
{
    public async Task<LibraryEntry?> ExecuteAsync(Guid entryId, CancellationToken cancellationToken)
    {
        if (library.Find(entryId) is not { Release: { } installed })
        {
            return null;
        }

        foreach (var job in downloads.ForItem(installed.Item)
            .Where(job => job.Source.OfferHash != installed.OfferHash && job.State != DownloadState.Cancelled
                && (job.State != DownloadState.Completed || CancelDownload.OperationOf(log, job.Id) is not null)))
        {
            await cancel.ExecuteAsync(job.Id, cancellationToken).ConfigureAwait(false);
        }

        return await writes.ExecuteAsync(batch =>
        {
            if (library.Find(batch, entryId) is not { Staged: not null } entry)
            {
                return library.Find(batch, entryId);
            }

            var kept = entry with { Staged = null };
            library.Update(batch, kept);
            EntryHoldings.Move(blobs, batch, entry, kept);
            return kept;
        }, cancellationToken).ConfigureAwait(false);
    }
}
