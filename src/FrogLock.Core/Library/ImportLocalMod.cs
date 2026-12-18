using FrogLock.Core.Common;
using FrogLock.Core.Inspection;
using FrogLock.Core.Store;

namespace FrogLock.Core.Library;

public sealed class ImportLocalMod(
    IBlobStore blobs,
    IInspectionStore inspections,
    InspectArtifact inspect,
    ExtractVpkSets extract,
    ILibraryStore library,
    IWriteBatch writes,
    TimeProvider time)
{
    private const int Steps = 4;

    public async Task<LibraryEntry> ExecuteAsync(LocalModImport import, IProgress<OperationProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(import);
        ArgumentNullException.ThrowIfNull(progress);
        if (library.Find(import.EntryId) is { } imported)
        {
            return imported;
        }

        IsolationUnavailableException.ThrowUnlessAvailable(inspections.LatestIsolationCheck());
        var name = Path.GetFileNameWithoutExtension(import.SourcePath);
        progress.Report(new OperationProgress(0, Steps));
        var package = await blobs.PutAsync(import.SourcePath, cancellationToken).ConfigureAwait(false);

        progress.Report(new OperationProgress(1, Steps));
        var report = await inspect.ExecuteAsync(package.Sha256, cancellationToken).ConfigureAwait(false);
        if (report.Verdict != InspectionVerdict.Completed)
        {
            throw new PackageNotImportedException(name, report);
        }

        progress.Report(new OperationProgress(2, Steps));
        var extracted = await extract.ExecuteAsync(report, cancellationToken).ConfigureAwait(false);
        if (extracted.Count == 0)
        {
            throw new PackageNotImportedException(name, report);
        }

        progress.Report(new OperationProgress(3, Steps));
        var now = time.GetUtcNow();
        var entry = new LibraryEntry(import.EntryId, name, package.Sha256, import.Origin, now, [.. extracted.Select(set => ToSet(set, now))]);
        await writes.ExecuteAsync(batch =>
        {
            blobs.RecordArtifact(batch, package, new ArtifactProvenance(import.Origin, now));
            foreach (var file in extracted.SelectMany(set => set.Files))
            {
                blobs.RecordArtifact(batch, file.Blob, new ArtifactProvenance(ExtractedOrigin(package.Sha256, file), now));
            }

            library.Add(batch, entry);

            if (report.Outcome == InspectionOutcome.NoFindings
                && TrustDecision.StateOf(inspections.DecisionsFor(report.Artifact), report.Inspector) != TrustState.Rejected)
            {
                inspections.SaveDecision(batch, new TrustDecision(report.Artifact, report.Inspector, TrustVerdict.Approved, now));
            }

            foreach (var artifact in entry.Artifacts)
            {
                blobs.AddReference(batch, new ArtifactRef(artifact, entry.Holder));
            }
        }, cancellationToken).ConfigureAwait(false);

        progress.Report(new OperationProgress(Steps, Steps));
        return entry;
    }

    internal static VpkSet ToSet(ExtractedSet set, DateTimeOffset now) =>
        new(Guid.CreateVersion7(now), [.. set.Files.Select(file => new VpkSetMember(file.Label, file.Chunk, file.Blob.Sha256, file.Blob.Size))]);

    internal static string ExtractedOrigin(Sha256 package, ExtractedFile file) => $"{package.Hex}!/{string.Join('/', file.Label)}";
}
