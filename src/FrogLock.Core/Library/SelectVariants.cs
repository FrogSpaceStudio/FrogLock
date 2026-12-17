using FrogLock.Core.Common;

namespace FrogLock.Core.Library;

public sealed class SelectVariants(ILibraryStore library, CheckApproval approval, IWriteBatch writes)
{
    public Task<LibraryEntry> ExecuteAsync(Guid entryId, IReadOnlyList<Guid> setIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(setIds);
        if (setIds.Count == 0 || setIds.Distinct().Count() != setIds.Count)
        {
            throw new ArgumentException("La selección lleva al menos un conjunto y ninguno dos veces.", nameof(setIds));
        }

        return writes.ExecuteAsync(batch =>
        {
            var entry = library.Find(batch, entryId) ?? throw new FailureException(new Failure(FailureCode.EntryGone));
            var sets = setIds.Select(id => entry.Sets.FirstOrDefault(candidate => candidate.Id == id)
                ?? throw new FailureException(new Failure(FailureCode.SetGone))).ToList();
            var selected = entry.Using(sets, approval.Execute(sets.Select(entry.PackageOf)));
            library.Update(batch, selected);
            return selected;
        }, cancellationToken);
    }
}
