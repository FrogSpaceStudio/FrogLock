using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Inspection;
using FrogLock.Core.Library;
using FrogLock.Core.Profiles;
using FrogLock.Core.Store;

namespace FrogLock.Core.Migration;

public sealed class RunImport(
    IBlobStore blobs,
    IInspectionStore inspections,
    InspectArtifact inspect,
    ExtractVpkSets extract,
    ILibraryStore library,
    IProfileStore profiles,
    CheckApproval approval,
    IWriteBatch writes,
    TimeProvider time)
{
    public async Task<ImportOutcome> ExecuteAsync(ImportOrder order, IProgress<OperationProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(progress);
        IsolationUnavailableException.ThrowUnlessAvailable(inspections.LatestIsolationCheck());
        var entries = new Dictionary<Guid, Guid>();
        var failed = new List<ImportFailure>();
        var already = 0;
        for (var index = 0; index < order.Mods.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress.Report(new OperationProgress(index, order.Mods.Count));
            var mod = order.Mods[index];
            try
            {
                var (entry, added) = await ImportAsync(mod, cancellationToken).ConfigureAwait(false);
                entries[mod.Id] = entry.Id;
                already += added ? 0 : 1;
            }
            catch (Exception exception) when (exception is (PackageNotImportedException or WorkerFailedException or FailureException or ContentMismatchException
                or IOException or UnauthorizedAccessException) and not NotEnoughSpaceException)
            {
                failed.Add(new ImportFailure(mod.Id, mod.Name, Failure.Of(exception)));
            }
        }

        var created = await SaveProfilesAsync(order, entries, cancellationToken).ConfigureAwait(false);
        progress.Report(new OperationProgress(order.Mods.Count, order.Mods.Count));
        return new ImportOutcome(entries.Count, already, created, failed);
    }

    private async Task<(LibraryEntry Entry, bool Added)> ImportAsync(OrderedMod mod, CancellationToken cancellationToken)
    {
        if (library.Find(mod.Id) is { } done)
        {
            return (done, true);
        }

        if (mod.Item is { } item && library.FindInstalled(item) is { } installed)
        {
            return (installed, false);
        }

        var packages = new List<(StoredBlob Blob, InspectionReport Report, IReadOnlyList<ExtractedSet> Sets, string Path)>();
        foreach (var path in mod.Files)
        {
            var blob = await blobs.PutAsync(path, cancellationToken).ConfigureAwait(false);
            if (packages.Count == 0 && mod.Item is null && library.Entries().FirstOrDefault(entry => entry.Packages.Contains(blob.Sha256)) is { } same)
            {
                return (same, false);
            }

            var report = await inspect.ExecuteAsync(blob.Sha256, cancellationToken).ConfigureAwait(false);
            var sets = report.Verdict == InspectionVerdict.Completed ? await extract.ExecuteAsync(report, cancellationToken).ConfigureAwait(false) : [];
            if (sets.Count == 0)
            {
                throw new PackageNotImportedException(mod.Name, report);
            }

            if (packages.All(package => package.Blob.Sha256 != blob.Sha256))
            {
                packages.Add((blob, report, sets, path));
            }
        }

        var now = time.GetUtcNow();
        var owned = packages.SelectMany(package => package.Sets.Select(set => (Set: ImportLocalMod.ToSet(set, now), Package: package.Blob.Sha256))).ToList();
        var created = new LibraryEntry(mod.Id, mod.Name, packages[0].Blob.Sha256, LibraryEntry.AdoptedPrefix + packages[0].Path, now, [.. owned.Select(set => set.Set)],
            mod.Item is { } published ? ReleaseOf(mod, published, packages[0].Blob, now) : null)
        {
            SetPackages = owned.ToDictionary(set => set.Set.Id, set => set.Package),
            Chosen = owned.Count > 1 ? new VariantSelection([.. owned.Select(set => set.Set)]) : null,
        };
        return (await writes.ExecuteAsync(batch =>
        {
            foreach (var (blob, report, sets, path) in packages)
            {
                blobs.RecordArtifact(batch, blob, new ArtifactProvenance(LibraryEntry.AdoptedPrefix + path, now));
                foreach (var file in sets.SelectMany(set => set.Files))
                {
                    blobs.RecordArtifact(batch, file.Blob, new ArtifactProvenance(ImportLocalMod.ExtractedOrigin(blob.Sha256, file), now));
                }

                if (report.Outcome == InspectionOutcome.NoFindings
                    && TrustDecision.StateOf(inspections.DecisionsFor(report.Artifact), report.Inspector) != TrustState.Rejected)
                {
                    inspections.SaveDecision(batch, new TrustDecision(report.Artifact, report.Inspector, TrustVerdict.Approved, now));
                }
            }

            library.Add(batch, created);
            foreach (var artifact in created.Artifacts)
            {
                blobs.AddReference(batch, new ArtifactRef(artifact, created.Holder));
            }

            return created;
        }, cancellationToken).ConfigureAwait(false), true);
    }

    private static InstalledRelease ReleaseOf(OrderedMod mod, ProviderItemId item, StoredBlob blob, DateTimeOffset now) =>
        new(item, null, InstalledRelease.UnknownOffer, now,
            mod.FileId is { } file ? [new InstalledFile(new ProviderFileId(item.Provider, file), Path.GetFileName(mod.Files[0]), blob.Size, null, blob.Sha256)] : []);

    private Task<int> SaveProfilesAsync(ImportOrder order, Dictionary<Guid, Guid> entries, CancellationToken cancellationToken)
    {
        var ready = entries.Values.Distinct().Select(library.Find).OfType<LibraryEntry>()
            .Where(entry => ProfileDraft.BlockOf(hasProfile: true, entry, found => approval.Execute(found.SelectedPackages).Count == found.SelectedPackages.Count) is null)
            .Select(entry => entry.Id).ToHashSet();
        List<Guid> Usable(IReadOnlyList<Guid> mods) => [.. mods.Select(mod => entries.GetValueOrDefault(mod)).Where(ready.Contains).Distinct()];

        var existing = profiles.Profiles().Select(profile => (profile.Name, profiles.Draft(profile.Id).Entries)).ToList();
        bool AlreadyHas(string name, List<Guid> mods) => existing.Any(profile =>
            (profile.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase) || profile.Name.StartsWith(name.Trim() + " (", StringComparison.OrdinalIgnoreCase))
            && profile.Entries.SequenceEqual(mods));

        return writes.ExecuteAsync(batch =>
        {
            var now = time.GetUtcNow();
            var created = 0;
            void Create(OrderedProfile profile)
            {
                var mods = Usable(profile.Mods);
                if (mods.Count > 0 && profiles.Find(batch, profile.Id) is null && !AlreadyHas(profile.Name, mods))
                {
                    var name = StartCollectionProfile.FreeName(profiles, batch, profile.Name);
                    profiles.Add(batch, new Profile(profile.Id, name, DateTimeOffset.FromUnixTimeMilliseconds(now.ToUnixTimeMilliseconds())));
                    profiles.SaveDraft(batch, new ProfileDraft(profile.Id, mods));
                    created++;
                }
            }

            if (order.LoadedProfile is { } loaded && Usable(order.Loaded) is { Count: > 0 } live)
            {
                var current = profiles.Current(batch) is { } chosen ? profiles.Draft(batch, chosen.Id) : null;
                if (current is { Entries.Count: 0 })
                {
                    profiles.SaveDraft(batch, current with { Entries = live });
                }
                else if (current is null || !live.All(current.Entries.Contains))
                {
                    Create(loaded);
                }
            }

            foreach (var profile in order.Profiles)
            {
                Create(profile);
            }

            return created;
        }, cancellationToken);
    }
}

public sealed record ImportOutcome(int Mods, int Already, int Profiles, IReadOnlyList<ImportFailure> Failed);

public sealed record ImportFailure(Guid Mod, string Name, Failure Reason);
