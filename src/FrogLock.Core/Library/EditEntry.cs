using FrogLock.Core.Common;

namespace FrogLock.Core.Library;

public sealed class EditEntry(ILibraryStore library, IWriteBatch writes)
{
    public async Task ExecuteAsync(Guid entryId, string name, CancellationToken cancellationToken)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new FailureException(new Failure(FailureCode.EntryNameEmpty));
        }

        if (!await writes.ExecuteAsync(batch => library.Rename(batch, entryId, trimmed), cancellationToken).ConfigureAwait(false))
        {
            throw new FailureException(new Failure(FailureCode.EntryGone));
        }
    }
}
