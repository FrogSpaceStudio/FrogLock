using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Downloads;
using FrogLock.Core.Library.Updates;
using FrogLock.Core.Operations;

namespace FrogLock.Core.Library;

public enum ProviderInstallState
{
    Queued,

    InProgress,

    Installed,
}

public sealed record ProviderInstall(ProviderInstallState State, IReadOnlyList<DownloadJob> Jobs, LibraryEntry? Entry);

public sealed class InstallFromProvider(ILibraryStore library, IDownloadStore downloads, IOperationLog log, EnqueueDownload enqueue, ResumeDownload resume)
{
    public async Task<ProviderInstall> ExecuteAsync(ModRelease release, string itemName, IReadOnlyList<DownloadableFile> files, CancellationToken cancellationToken,
        bool pickedByFrogLock = false)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(files);
        if (files.Count == 0)
        {
            throw new FailureException(new Failure(FailureCode.NoFilesChosen));
        }

        if (files.FirstOrDefault(file => !release.Files.Contains(file)) is { } foreign)
        {
            throw new FailureException(new Failure(FailureCode.FileNotInOffer) { Subject = foreign.Name, Detail = $"{foreign.Id} {release.Item}" });
        }

        if (files.FirstOrDefault(file => file.IsRar) is { } rar)
        {
            throw new FailureException(new Failure(FailureCode.RarNotSupported) { Subject = rar.Name });
        }

        var installed = library.FindInstalled(release.Item);
        if (installed?.Release is { } present)
        {
            IReadOnlyList<InstalledFile> have = present.OfferHash == release.OfferHash ? present.Files
                : installed.Staged is { } staged && staged.OfferHash == release.OfferHash ? [.. staged.Files.Select(file => file.File)]
                : [];
            files = [.. files.Where(file => !have.Any(known => UpdateOffer.Same(known, file)))];
            if (files.Count == 0)
            {
                return new(ProviderInstallState.Installed, [], installed);
            }
        }

        var jobs = downloads.ForItem(release.Item).Where(job => job.State != DownloadState.Cancelled && job.Source.OfferHash == release.OfferHash).ToList();
        var requested = new List<DownloadJob>();
        var queued = false;
        foreach (var file in files.DistinctBy(file => file.Id))
        {
            var mine = jobs.Where(job => job.Source.File == file.Id).ToList();
            if (mine.FirstOrDefault(job => CancelDownload.OperationOf(log, job.Id) is not null) is { } live)
            {
                requested.Add(live);
            }
            else if (mine.FirstOrDefault(job => job.Source.Md5Hint == file.Md5Hint) is not { } unfinished)
            {
                requested.Add(await enqueue.ExecuteAsync(DownloadSource.Of(release, itemName, file) with { PickedByFrogLock = pickedByFrogLock },
                    cancellationToken).ConfigureAwait(false));
                queued = true;
            }
            else
            {
                await resume.ExecuteAsync(unfinished.Id, cancellationToken, pickedByFrogLock).ConfigureAwait(false);
                requested.Add(downloads.Find(unfinished.Id) ?? unfinished);
            }
        }

        return new(queued ? ProviderInstallState.Queued : ProviderInstallState.InProgress, requested, installed);
    }
}
