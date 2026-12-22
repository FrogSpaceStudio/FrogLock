using FrogLock.Core.Common;
using FrogLock.Core.Downloads;
using FrogLock.Core.Inspection;
using FrogLock.Core.Store;

namespace FrogLock.Core.Library;

public enum ReinstallOutcome
{
    Intact,

    Restored,

    Downloading,

    MissingOriginal,
}

public sealed record ReinstallResult(ReinstallOutcome Outcome, int Checked, int Repaired, IReadOnlyList<DownloadJob> Jobs);

public sealed class ReinstallEntry(
    ILibraryStore library,
    IBlobStore blobs,
    IInspectionStore inspections,
    InspectArtifact inspect,
    ExtractVpkSets extract,
    EnqueueDownload enqueue)
{
    public async Task<ReinstallResult> ExecuteAsync(Guid entryId, CancellationToken cancellationToken)
    {
        var entry = library.Find(entryId) ?? throw new FailureException(new Failure(FailureCode.EntryGone));
        var artifacts = entry.Packages.Concat(entry.Sets.SelectMany(set => set.Members).Select(member => member.Sha256)).Distinct().ToList();
        var broken = new HashSet<Sha256>();
        foreach (var artifact in artifacts)
        {
            if (await blobs.VerifyAsync(artifact, cancellationToken).ConfigureAwait(false) != BlobCondition.Intact)
            {
                broken.Add(artifact);
            }
        }

        if (broken.Count == 0)
        {
            return new(ReinstallOutcome.Intact, artifacts.Count, 0, []);
        }

        if (entry.Packages.Where(broken.Contains).ToList() is { Count: > 0 } packages)
        {
            if (entry.Release is not { CameFromAnotherManager: false } release)
            {
                return new(ReinstallOutcome.MissingOriginal, artifacts.Count, broken.Count, []);
            }

            var jobs = new List<DownloadJob>();
            foreach (var file in release.Files.Where(file => packages.Contains(file.Content)))
            {
                jobs.Add(await enqueue.ExecuteAsync(new DownloadSource(release.Item, entry.Name, release.Version, release.OfferHash, file.Id, file.Name,
                    file.Size, file.Md5Hint), cancellationToken).ConfigureAwait(false));
            }

            return new(ReinstallOutcome.Downloading, artifacts.Count, broken.Count, jobs);
        }

        IsolationUnavailableException.ThrowUnlessAvailable(inspections.LatestIsolationCheck());
        foreach (var package in entry.Packages.Where(package =>
            entry.Sets.Any(set => entry.PackageOf(set) == package && set.Members.Any(member => broken.Contains(member.Sha256)))))
        {
            var report = await inspect.ExecuteAsync(package, cancellationToken).ConfigureAwait(false);
            await extract.ExecuteAsync(report, cancellationToken).ConfigureAwait(false);
        }

        foreach (var artifact in broken)
        {
            if (await blobs.VerifyAsync(artifact, cancellationToken).ConfigureAwait(false) != BlobCondition.Intact)
            {
                throw new FailureException(new Failure(FailureCode.ReinstallMismatch) { Subject = entry.Name });
            }
        }

        return new(ReinstallOutcome.Restored, artifacts.Count, broken.Count, []);
    }
}
