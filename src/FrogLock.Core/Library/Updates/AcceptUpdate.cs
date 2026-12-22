using FrogLock.Core.Common;
using FrogLock.Core.Downloads;
using FrogLock.Core.Operations;
using FrogLock.Core.Store;

namespace FrogLock.Core.Library.Updates;

public sealed record PreparedUpdate(LibraryEntry Before, LibraryEntry After);

public sealed class UpdateChoiceRequiredException(string entryName, int sets)
    : FailureException(new Failure(FailureCode.UpdateChoiceRequired) { Subject = entryName, Number = sets });

public sealed class AcceptUpdate(
    ILibraryStore library,
    IDownloadStore downloads,
    IOperationLog log,
    CheckApproval approval,
    IBlobStore blobs,
    IWriteBatch writes,
    TimeProvider time)
{
    public Task<LibraryEntry> ExecuteAsync(Guid entryId, IReadOnlyList<Guid>? setIds, CancellationToken cancellationToken)
    {
        Prepare(library.Find(entryId), setIds);
        return writes.ExecuteAsync(batch =>
        {
            var update = Prepare(library.Find(batch, entryId), setIds);
            Write(batch, update);
            return update.After;
        }, cancellationToken);
    }

    public PreparedUpdate Prepare(LibraryEntry? entry, IReadOnlyList<Guid>? setIds)
    {
        if (entry is not { Release: { } installed })
        {
            throw new FailureException(new Failure(FailureCode.UpdateEntryUnavailable));
        }

        var staged = entry.Staged ?? throw new FailureException(new Failure(FailureCode.UpdateNotStaged) { Subject = entry.Name });
        if (downloads.ForItem(installed.Item).Any(job => job.Source.OfferHash == staged.OfferHash && CancelDownload.OperationOf(log, job.Id) is not null))
        {
            throw new FailureException(new Failure(FailureCode.UpdateStillDownloading) { Subject = entry.Name });
        }

        var approved = approval.Execute(staged.Files.Select(file => file.File.Content));
        if (staged.Files.Where(file => !approved.Contains(file.File.Content)).Select(file => file.File.Name).ToList() is { Count: > 0 } unapproved)
        {
            throw new FailureException(new Failure(FailureCode.UpdateNeedsApproval) { Number = unapproved.Count, Detail = string.Join(", ", unapproved) });
        }

        var sets = staged.Sets;
        var from = entry.Selection?.Sets ?? [];
        var paired = from.Select(used => sets.FirstOrDefault(set => SameLayout(set, used))).ToList();
        IReadOnlyList<VpkSet>? to = setIds is { Count: > 0 } ids
            ? [.. ids.Distinct()
                .Select(id => sets.FirstOrDefault(set => set.Id == id) ?? throw new FailureException(new Failure(FailureCode.UpdateSetGone)))
                .OrderBy(set => paired.IndexOf(set) is var at and >= 0 ? at : int.MaxValue)]
            : from.Count > 0 && paired.All(set => set is not null) && paired.Distinct().Count() == paired.Count ? [.. paired.OfType<VpkSet>()]
            : sets.Count == 1 ? [sets[0]]
            : from.Count == 0 ? null
            : throw new UpdateChoiceRequiredException(entry.Name, sets.Count);
        var packages = staged.Files.SelectMany(file => file.Sets.Select(set => (set.Id, file.File.Content))).ToDictionary(pair => pair.Id, pair => pair.Content);
        var after = new LibraryEntry(entry.Id, entry.Name, to is null ? staged.Files[0].File.Content : packages[to[0].Id], entry.Origin, entry.ImportedAt, sets,
            new InstalledRelease(installed.Item, staged.Version, staged.OfferHash, time.GetUtcNow(), [.. staged.Files.Select(file => file.File)]))
        {
            SetPackages = packages,
            Chosen = to is null ? null : new VariantSelection(to),
        };
        return new PreparedUpdate(entry, after);
    }

    public void Write(WriteTransaction batch, PreparedUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);
        library.Update(batch, update.After);
        EntryHoldings.Move(blobs, batch, update.Before, update.After);
    }

    private static bool SameLayout(VpkSet candidate, VpkSet used) =>
        candidate.Members.Count == used.Members.Count
        && candidate.Members.Zip(used.Members).All(pair => pair.First.Part == pair.Second.Part && pair.First.Label.SequenceEqual(pair.Second.Label));
}
