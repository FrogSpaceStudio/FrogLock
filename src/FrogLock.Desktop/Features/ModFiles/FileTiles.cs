using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Downloads;
using FrogLock.Core.Inspection;
using FrogLock.Core.Library;
using FrogLock.Core.Library.Overlaps;
using FrogLock.Core.Operations;
using FrogLock.Core.Settings;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Activity;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.ModFiles;

internal sealed record ModFacts(ProviderItemId? Item, LibraryEntry? Entry, IReadOnlyList<OwnedFile> Owned, IReadOnlyList<DownloadJob> Jobs, SetOverlap? Overlap,
    AppSnapshot Snapshot);

internal sealed record OwnedFile(ProviderFileId? Id, string Name, long Size, Sha256 Package, IReadOnlyList<VpkSet> Sets, IReadOnlyList<InspectedSet> Incomplete,
    InspectionReport? Report, TrustState Trust);

internal sealed record FileTileList(IReadOnlyList<FileTile> Tiles, IReadOnlyList<DownloadableFile> Listed, DownloadableFile? Recommended, bool IsOnlyOne);

internal sealed class FileTiles(CurrentSettings settings, IsolationState? isolation)
{
    private readonly Dictionary<Guid, OperationProgress> _progress = [];
    private readonly DownloadRate _rate = new();

    private readonly Dictionary<ProviderFileId, string> _refused = [];

    private (string OfferHash, IReadOnlyList<ProviderFileId> Files)? _order;

    public void Report(Guid operation, OperationProgress progress)
    {
        _progress[operation] = progress;
        _rate.Sample(operation, progress);
    }

    public void Refuse(ProviderFileId file, string? reason)
    {
        _refused.Remove(file);
        if (reason is not null)
        {
            _refused[file] = reason;
        }
    }

    public void Forget() => _refused.Clear();

    public FileTileList Build(ModFacts facts, ModProfile? page, bool showsOffer)
    {
        foreach (var gone in _progress.Keys.Where(id => facts.Snapshot.Unfinished.All(operation => operation.Id != id)).ToList())
        {
            _progress.Remove(gone);
        }

        var ordered = page is null ? [] : Ordered(page.Release);
        var files = ordered.Where(file => showsOffer || facts.Owned.Any(owned => owned.Id == file.Id)).ToList();
        var unlisted = facts.Owned.Where(owned => ordered.All(file => file.Id != owned.Id)).ToList();
        var recommended = ordered.FirstOrDefault(file => !file.IsRar);
        var isOnlyOne = files.Count + unlisted.Count == 1 && facts.Owned is [var only] && only.Sets.Count + only.Incomplete.Count <= 1;
        var isCurrent = page is { Freshness.IsFallback: false };

        List<FileTile> tiles =
        [
            .. files.Select(file => facts.Owned.FirstOrDefault(owned => owned.Id == file.Id) is { } owned
                ? OwnedTile(facts, owned, file, withdrawn: false, isOnlyOne)
                : OfferedTile(facts, page!, file, isRecommended: facts.Entry is null && files.Count > 1 && file == recommended)),
            .. unlisted.Select(owned => OwnedTile(facts, owned, null, withdrawn: owned.Id is not null && isCurrent, isOnlyOne)),
        ];

        if (showsOffer && files.Select(file => (file.ProviderAnalysis, file.ProviderAntivirus)).Distinct().Count() > 1)
        {
            foreach (var (tile, file) in tiles.Zip(files))
            {
                tile.ProviderChecks = Localized.Format(Strings.ModDetail_GameBananaAnalysisGameBananaAntivirus,
                    file.ProviderAnalysis ?? Strings.ModDetail_NotAvailable, file.ProviderAntivirus ?? Strings.ModDetail_NotAvailable);
            }
        }

        return new FileTileList(tiles, files, recommended, isOnlyOne);
    }

    private List<DownloadableFile> Ordered(ModRelease release)
    {
        if (_order is not { } known || known.OfferHash != release.OfferHash)
        {
            known = (release.OfferHash, [.. CollectionPlan.OptionsOf(release).Concat(release.Files.Where(file => file.IsRar))
                .OrderByDescending(file => (file.Added?.UtcTicks ?? 0) / TimeSpan.TicksPerMinute)
                .Select(file => file.Id)]);
            _order = known;
        }

        return [.. known.Files.Select(id => release.Files.First(file => file.Id == id))];
    }

    private FileTile OwnedTile(ModFacts facts, OwnedFile owned, DownloadableFile? file, bool withdrawn, bool isOnlyOne)
    {
        var entry = facts.Entry!;
        var chosen = (entry.Selection?.Sets ?? []).Select(set => set.Id).ToList();
        var on = owned.Sets.Count(set => chosen.Contains(set.Id));
        var approved = owned.Trust == TrustState.Approved;
        bool CanChange(bool isOn) => isOn ? chosen.Count > 1 : approved;

        int RankOf(VpkSet set) => chosen.Count > 1 ? chosen.IndexOf(set.Id) + 1 : 0;

        var variants = owned.Sets.Count + owned.Incomplete.Count > 1 ? VariantsOf(owned, chosen, RankOf, CanChange) : [];
        var state = owned.Sets.Count == 0 ? FileTileState.MissingPart
            : owned.Trust == TrustState.Rejected ? on > 0 ? FileTileState.ChosenBlocked : FileTileState.Blocked
            : !approved ? on > 0 ? FileTileState.ChosenToReview : FileTileState.ToReview
            : on == 0 ? FileTileState.Idle
            : facts.Snapshot.Facts.GetValueOrDefault(entry.Id)?.Chosen is not null ? FileTileState.InUse
            : FileTileState.Chosen;
        var isLast = on > 0 && chosen.Count == 1;
        var hasSwitch = !isOnlyOne && variants.Count == 0 && owned.Sets.Count == 1 && (approved || on > 0);
        return new FileTile(owned.Id, owned.Package)
        {
            Title = file?.Description ?? owned.Name,
            FileName = file?.Description is null ? null : owned.Name,
            Meta = MetaOf(file?.Added, owned.Size, variants.Count),
            State = state,
            StateText = state switch
            {
                FileTileState.MissingPart => Strings.ModFiles_MissingPart,
                FileTileState.Blocked or FileTileState.ChosenBlocked => Strings.ModFiles_Blocked,
                FileTileState.ChosenToReview => Strings.ModFiles_ChosenToReview,
                FileTileState.ToReview => Strings.ModFiles_ToReview,
                FileTileState.Idle => Strings.ModFiles_OnYourComputer,
                FileTileState.InUse when variants.Count > 0 => Localized.Format(Strings.ModFiles_InUseOf, on, variants.Count),
                FileTileState.InUse => Strings.ModFiles_InUse,
                _ => Strings.ModFiles_Chosen,
            },
            Detail = state switch
            {
                FileTileState.ToReview or FileTileState.ChosenToReview => ReviewReasonOf(owned.Report, blocked: false) ?? Strings.Library_ReasonNotDecided,
                FileTileState.ChosenBlocked => ReviewReasonOf(owned.Report, blocked: true),
                FileTileState.Idle or FileTileState.InUse or FileTileState.Chosen when withdrawn => Strings.ModFiles_NoLongerOffered,
                _ => null,
            },
            Rank = variants.Count == 0 && owned.Sets is [var single] ? RankOf(single) : 0,
            Variants = variants,
            HasSwitch = hasSwitch,
            IsOn = on > 0,
            CanSwitch = hasSwitch && CanChange(on > 0),
            SwitchText = !hasSwitch ? "" : state switch
            {
                FileTileState.InUse => Strings.ModFiles_InUse,
                FileTileState.Idle => Strings.ModFiles_UseThis,
                _ => Strings.ModFiles_Chosen,
            },
            SwitchReason = isLast && !isOnlyOne ? Strings.ModFiles_OnlyOneInUse : null,
        };
    }

    private static List<VariantRow> VariantsOf(OwnedFile owned, List<Guid> chosen, Func<VpkSet, int> rankOf, Func<bool, bool> canChange)
    {
        var paths = owned.Sets.Select(set => PathOf(set.Members[0].Label)).Concat(owned.Incomplete.Select(set => PathOf(set.Files[0].Label))).ToList();
        var folders = paths.Select(path => path.Length > 1 ? path[^2] : string.Join('/', path)).ToList();
        var names = folders.Select((name, index) => folders.Count(other => other == name) > 1 ? string.Join('/', paths[index]) : name).ToList();
        return
        [
            .. owned.Sets.Select((set, index) =>
                new VariantRow(set.Id, names[index], Formats.Size(set.Size), chosen.Contains(set.Id), rankOf(set), canChange(chosen.Contains(set.Id)), null)),
            .. owned.Incomplete.Select((set, index) =>
                new VariantRow(Guid.Empty, names[owned.Sets.Count + index], Formats.Size(set.Files.Sum(file => file.Size)), false, 0, false, Strings.ModFiles_MissingPart)),
        ];

        static string[] PathOf(IReadOnlyList<string> label) => string.Join('/', label).Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
    }

    private static string? ReviewReasonOf(InspectionReport? report, bool blocked)
    {
        if (report is null)
        {
            return Strings.Library_ReasonNoReport;
        }

        var kinds = report.Findings.Where(finding => finding.RequiresReview).Select(finding => finding.Kind).ToHashSet();
        return kinds.Contains(FindingKind.Binary) ? blocked ? Strings.ModFiles_KeptBlockedProgram : Strings.ModFiles_BringsAProgram
            : kinds.Contains(FindingKind.Script) ? blocked ? Strings.ModFiles_KeptBlockedScript : Strings.ModFiles_BringsAScript
            : null;
    }

    private FileTile OfferedTile(ModFacts facts, ModProfile page, DownloadableFile file, bool isRecommended)
    {
        var tile = new FileTile(file.Id, null)
        {
            Title = file.Description ?? file.Name,
            FileName = file.Description is null ? null : file.Name,
            Meta = MetaOf(file.Added, file.Size, 0),
            IsRecommended = isRecommended,
        };
        if (file.IsRar)
        {
            tile.State = FileTileState.Rar;
            tile.StateText = Strings.ModFiles_CannotDownload;
            tile.Detail = Strings.ModFiles_Rar;
            return tile;
        }

        TellDownload(facts, page.Release, file, tile);
        if (tile.State is FileTileState.NotDownloaded or FileTileState.Paused or FileTileState.Failed)
        {
            tile.DownloadReason = DownloadReasonOf(page);
            tile.CanDownload = tile.DownloadReason is null;
            tile.Detail = _refused.GetValueOrDefault(file.Id) ?? tile.Detail;
        }
        else
        {
            _refused.Remove(file.Id);
        }

        return tile;
    }

    private void TellDownload(ModFacts facts, ModRelease release, DownloadableFile file, FileTile tile)
    {
        var snapshot = facts.Snapshot;
        bool IsMine(DownloadJob? job) => job is not null && job.Source.File == file.Id && job.Source.OfferHash == release.OfferHash;

        if (snapshot.Unfinished.FirstOrDefault(operation => IsMine(snapshot.DownloadOf(operation))) is { } operation)
        {
            var job = snapshot.DownloadOf(operation)!;
            tile.Job = job.Id;
            (tile.State, tile.StateText, tile.Progress, tile.Figures) = Moving(operation, job);
            return;
        }

        var last = facts.Jobs.FirstOrDefault(IsMine);
        if (last?.State == DownloadState.Paused)
        {
            (tile.State, tile.StateText, tile.Job) = (FileTileState.Paused, Strings.Downloads_Paused, last.Id);
        }
        else if (last is not null && snapshot.FailedOperations.FirstOrDefault(failed => snapshot.DownloadOf(failed)?.Id == last.Id) is { } failed)
        {
            (tile.State, tile.StateText, tile.Job) = (FileTileState.Failed, Strings.Common_Failed, last.Id);
            tile.Detail = failed.Failure is { } failure ? FailureTexts.Of(failure)
                : failed.State == OperationState.Interrupted ? Strings.Activity_ItWasInterruptedBecauseFrogLock
                : Strings.Activity_FailedWithNoRecordedReason;
        }
        else
        {
            (tile.State, tile.StateText) = (FileTileState.NotDownloaded, Strings.ModFiles_NotDownloaded);
        }
    }

    private (FileTileState State, string Text, double? Progress, string? Figures) Moving(Operation operation, DownloadJob job)
    {
        if (operation.State != OperationState.Running)
        {
            return (FileTileState.Queued, Strings.Activity_Queued, null, null);
        }

        if (!_progress.TryGetValue(operation.Id, out var progress))
        {
            return job.State switch
            {
                DownloadState.Waiting => Waiting(job.RetryAt),
                DownloadState.Verifying or DownloadState.Completed => (FileTileState.Downloading, Strings.ModDetail_CheckingTheMod, 1, null),
                _ => (FileTileState.Downloading, Strings.Activity_Downloading, null, null),
            };
        }

        switch (progress.Phase)
        {
            case OperationPhase.Downloading when progress.Total > 0:
                var fraction = Math.Clamp((double)progress.Completed / progress.Total, 0, 1);
                return (FileTileState.Downloading, Localized.Format(Strings.ModDetail_DownloadingPercent, (int)Math.Floor(fraction * 100)), fraction,
                    _rate.Figures(operation.Id, progress));
            case OperationPhase.Waiting:
                return Waiting(progress.Until);
            case OperationPhase.ProviderLimited:
                return (FileTileState.Waiting, Strings.Activity_Waiting, null,
                    progress.Until is { } until ? Localized.Format(Strings.Activity_AsksYouToWaitUntil, job.Source.Item.Provider, Formats.Time(until)) : null);
            case OperationPhase.Verifying or OperationPhase.Inspecting or OperationPhase.Extracting or OperationPhase.Saving:
                return (FileTileState.Downloading, Strings.ModDetail_CheckingTheMod, 1, null);
            default:
                return (FileTileState.Downloading, Strings.Activity_Downloading, null, null);
        }

        static (FileTileState, string, double?, string?) Waiting(DateTimeOffset? at) =>
            (FileTileState.Waiting, Strings.Activity_Waiting, null, at is { } time ? Localized.Format(Strings.Activity_RetryingAt, Formats.Time(time)) : null);
    }

    private string? DownloadReasonOf(ModProfile page) =>
        !settings.Allows(DataFlow.GameBananaDownloads) ? Strings.ModDetail_YouDidNotAllowDownloads
        : page.Freshness.IsFallback ? Strings.ModDetail_SavedPageDownloadNeedsGameBanana
        : isolation?.ImportBlockedReason is { } blocked ? Localized.Format(Strings.ModDetail_WithoutIsolationFrogLockDoesNot, blocked)
        : null;

    private static string MetaOf(DateTimeOffset? added, long size, int variants)
    {
        List<string> parts = [];
        if (added is { } date)
        {
            parts.Add(Formats.LongDate(date));
        }

        parts.Add(Formats.Size(size));
        if (variants > 0)
        {
            parts.Add(Localized.Format(Strings.ModFiles_VariantsInside, variants));
        }

        return string.Join(" · ", parts);
    }
}
