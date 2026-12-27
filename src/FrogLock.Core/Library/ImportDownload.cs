using FrogLock.Core.Common;
using FrogLock.Core.Downloads;
using FrogLock.Core.Inspection;
using FrogLock.Core.Library.Updates;
using FrogLock.Core.Store;

namespace FrogLock.Core.Library;

public sealed class ImportDownload(
    RunDownload download,
    CancelDownload cancel,
    IBlobStore blobs,
    IInspectionStore inspections,
    InspectArtifact inspect,
    ExtractVpkSets extract,
    ILibraryStore library,
    IWriteBatch writes,
    TimeProvider time)
{
    internal const string AuthorOptOut = ".disable_gb1click";

    public async Task<LibraryEntry> ExecuteAsync(Guid jobId, IProgress<OperationProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);
        if (library.Find(jobId) is { } installed)
        {
            return installed;
        }

        IsolationUnavailableException.ThrowUnlessAvailable(inspections.LatestIsolationCheck());
        var job = await download.ExecuteAsync(jobId, progress, cancellationToken).ConfigureAwait(false);
        try
        {
            return await ImportAsync(job, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await cancel.StoppedAsync(jobId).ConfigureAwait(false);
            throw;
        }
    }

    internal static string? OptOutMarker(InspectionReport report) =>
        report.Findings.Select(finding => finding.Label).Concat(report.NotAnalyzed.Select(entry => entry.Label))
            .Where(label => label.Count > 0)
            .Select(label => label[^1][(label[^1].LastIndexOfAny(['/', '\\']) + 1)..])
            .FirstOrDefault(name => name.Equals(AuthorOptOut, StringComparison.OrdinalIgnoreCase)
                || name.StartsWith(AuthorOptOut + "_", StringComparison.OrdinalIgnoreCase));

    private async Task<LibraryEntry> ImportAsync(DownloadJob job, IProgress<OperationProgress> progress, CancellationToken cancellationToken)
    {
        var source = job.Source;
        var package = job.Content ?? throw new InvalidOperationException($"La descarga {job.Id} terminó sin huella.");
        progress.Report(OperationProgress.In(OperationPhase.Inspecting));
        var report = await inspect.ExecuteAsync(package, cancellationToken).ConfigureAwait(false);
        if (report.Verdict != InspectionVerdict.Completed)
        {
            throw await RefuseAsync(job, PackageNotImportedException.Downloaded(source.ItemName, report)).ConfigureAwait(false);
        }

        if (OptOutMarker(report) is { } marker)
        {
            throw await RefuseAsync(job, new FailureException(new Failure(FailureCode.AuthorOptOut)
            {
                Subject = source.ItemName,
                Source = source.Item.Provider.ToString(),
                Detail = marker,
            })).ConfigureAwait(false);
        }

        progress.Report(OperationProgress.In(OperationPhase.Extracting));
        var extracted = await extract.ExecuteAsync(report, cancellationToken).ConfigureAwait(false);
        if (extracted.Count == 0)
        {
            throw await RefuseAsync(job, PackageNotImportedException.Downloaded(source.ItemName, report)).ConfigureAwait(false);
        }

        progress.Report(OperationProgress.In(OperationPhase.Saving));
        var now = time.GetUtcNow();
        var file = new InstalledFile(source.File, source.FileName, source.Size, source.Md5Hint, package);
        IReadOnlyList<VpkSet> sets = [.. extracted.Select(set => ImportLocalMod.ToSet(set, now))];
        return await writes.ExecuteAsync(batch =>
        {
            foreach (var extractedFile in extracted.SelectMany(set => set.Files))
            {
                blobs.RecordArtifact(batch, extractedFile.Blob, new ArtifactProvenance(ImportLocalMod.ExtractedOrigin(package, extractedFile), now));
            }

            var installed = library.FindInstalled(batch, source.Item);
            LibraryEntry entry;
            var added = true;
            var staged = false;
            if (installed?.Release is not { } release)
            {
                entry = new LibraryEntry(job.Id, source.ItemName, package, source.File.ToString(), now, sets,
                    new InstalledRelease(source.Item, source.Version, source.OfferHash, now, [file]));
                library.Add(batch, entry);
            }
            else
            {
                if (release.OfferHash != source.OfferHash || release.Files.Any(known => known.Id == file.Id && known.Content != package))
                {
                    entry = installed.WithStaged(source.Version, source.OfferHash, now, new StagedFile(file, sets));
                    added = false;
                    staged = true;
                }
                else if (release.Files.Any(known => known.Id == file.Id))
                {
                    entry = installed;
                    added = false;
                }
                else
                {
                    var downloadApproves = ApprovedByDownload(report);
                    var approved = new CheckApproval(inspections, report.Inspector).Execute(installed.Packages);
                    entry = installed.WithFile(file, sets, approvedByDownload: downloadApproves,
                        downloadApproves ? new HashSet<Sha256>(approved) { package } : approved);
                }

                library.Update(batch, entry);
            }

            if ((added || staged) && ApprovedByDownload(report))
            {
                inspections.SaveDecision(batch, new TrustDecision(report.Artifact, report.Inspector, TrustVerdict.Approved, now));
            }

            EntryHoldings.Move(blobs, batch, installed, entry);
            blobs.RemoveReference(batch, new ArtifactRef(package, job.Holder));
            return entry;
        }, cancellationToken).ConfigureAwait(false);
    }

    private bool ApprovedByDownload(InspectionReport report) =>
        report.Outcome == InspectionOutcome.NoFindings
        && TrustDecision.StateOf(inspections.DecisionsFor(report.Artifact), report.Inspector) != TrustState.Rejected;

    private async Task<Exception> RefuseAsync(DownloadJob job, Exception reason)
    {
        await writes.ExecuteAsync(batch => blobs.RemoveReference(batch, new ArtifactRef(job.Content!, job.Holder)), CancellationToken.None)
            .ConfigureAwait(false);
        return reason;
    }
}
