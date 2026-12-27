using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Catalog;
using FrogLock.Core.Downloads;
using FrogLock.Core.Inspection;
using FrogLock.Core.Library;
using FrogLock.Core.Library.Updates;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Library;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Features.FilePicker;

public sealed partial class UpdateReviewViewModel(
    UpdateReviewRoute route,
    ILibraryStore library,
    IDownloadStore downloads,
    IInspectionStore inspections,
    IPackageWorker worker,
    UpdateChecks updates,
    InstallFromProvider install,
    DecideTrust decide,
    ApplyModUpdate apply,
    KeepCurrentFiles keep,
    AppState state,
    Overlays overlays,
    ILogger<UpdateReviewViewModel> logger) : ScreenViewModel
{
    private LibraryEntry? _entry;
    private UpdateOffer? _offer;
    private CancellationToken _loads;

    private bool _choseSets;

    public ObservableCollection<PickerRow> Installed { get; } = [];

    public ObservableCollection<PickerRow> Offered { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Inspection), nameof(CanApprove))]
    [NotifyCanExecuteChangedFor(nameof(ApproveCommand))]
    public partial PickerRow? SelectedRow { get; set; }

    [ObservableProperty]
    public partial string Title { get; private set; } = Strings.FilePicker_ReviewUpdate;

    [ObservableProperty]
    public partial string Versions { get; private set; } = "";

    [ObservableProperty]
    public partial string? Dropped { get; private set; }

    [ObservableProperty]
    public partial string? Failure { get; private set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; } = true;

    public string? Inspection => SelectedRow?.Package is { } package
        ? LibraryDetails.OutcomeOf(inspections.FindReport(package, worker.Inspector), worker.Inspector).Text
        : null;

    public bool CanApprove => SelectedRow?.Package is { } package && SelectedRow.State == StatusKind.ReviewRequired
        && inspections.FindReport(package, worker.Inspector) is { Verdict: InspectionVerdict.Completed };

    public string PrimaryText => Marked.Count > 0
        ? Marked.Count == 1 ? Strings.FilePicker_Download1FileOfThe : Localized.Format(Strings.FilePicker_DownloadFilesOfTheNew, Marked.Count)
        : Strings.FilePicker_UseTheNewVersion;

    public bool CanPrimary => !IsLoading && (Marked.Count > 0
        || (_entry?.Staged is not null && !Offered.Any(row => row.State is StatusKind.InProgress or StatusKind.ReviewRequired) && !SetsUnmarked));

    public string? PrimaryReason => IsLoading || CanPrimary ? null
        : Offered.Any(row => row.State == StatusKind.InProgress) ? Strings.FilePicker_TheNewFilesAreDownloading
        : Offered.Any(row => row.State == StatusKind.ReviewRequired)
            ? Strings.FilePicker_TheseAreNewBytesReview
        : SetsUnmarked ? Strings.FilePicker_MarkTheSetsOfThe
        : OnlyRar(Offered) ? Strings.FilePicker_OnlyRarFiles
        : Strings.FilePicker_MarkTheFilesOfThe;

    private static bool OnlyRar(IEnumerable<PickerRow> rows)
    {
        var pending = rows.Where(row => row.File is not null).ToList();
        return pending.Count > 0 && pending.All(row => row.File!.IsRar);
    }

    private bool SetsUnmarked => _entry?.Selection is { Sets.Count: > 0 }
        && Offered.Any(row => row.IsSet) && !Offered.Any(row => row is { IsSet: true, IsChecked: true });

    public bool CanKeep => _entry?.Staged is not null || Offered.Any(row => row.State == StatusKind.InProgress);

    internal Task Loading { get; private set; } = Task.CompletedTask;

    private IReadOnlyList<DownloadableFile> Marked => [.. Offered.Where(row => row is { IsSet: false, CanToggle: true, IsChecked: true }).Select(row => row.File!)];

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        state.PropertyChanged += OnStateChanged;
        Loading = LoadAsync(check: true);
    }

    protected override void OnDeactivated() => state.PropertyChanged -= OnStateChanged;

    [RelayCommand]
    private void ToggleSelected()
    {
        if (SelectedRow is { CanToggle: true } row)
        {
            row.IsChecked = !row.IsChecked;
        }
    }

    [RelayCommand(CanExecute = nameof(CanPrimary), AllowConcurrentExecutions = false)]
    private async Task PrimaryAsync()
    {
        if (_entry is not { } entry)
        {
            return;
        }

        var downloading = Marked.Count > 0 && _offer?.Current is not null;
        var visit = _loads;
        try
        {
            if (downloading)
            {
                await install.ExecuteAsync(_offer!.Current!, entry.Name, Marked, visit);
            }
            else
            {
                var marked = Offered.Where(row => row is { IsSet: true, IsChecked: true }).Select(row => row.Set!.Id).ToList();
                await apply.ExecuteAsync(entry.Id, marked.Count > 0 ? marked : null, visit);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            Failure = FailureTexts.Of(exception);
            return;
        }
        catch (OperationCanceledException) when (visit.IsCancellationRequested)
        {
            return;
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            NotSavedLog(logger, exception);
            Failure = Localized.Format(Strings.ModDetail_CouldNotInstallYourLibrary, entry.Name);
            return;
        }

        Failure = null;
        if (downloading)
        {
            state.Refresh();
            await ReloadAsync();
            return;
        }

        if (_offer is { } offer)
        {
            updates.Record(offer with { State = UpdateState.UpToDate });
        }

        state.Refresh();
        overlays.Close();
    }

    [RelayCommand(CanExecute = nameof(CanApprove))]
    private async Task ApproveAsync()
    {
        if (SelectedRow?.Package is not { } package)
        {
            return;
        }

        var visit = _loads;
        try
        {
            if (inspections.FindReport(package, worker.Inspector) is not { } report)
            {
                return;
            }

            await decide.ExecuteAsync(report, TrustVerdict.Approved, visit);
            Failure = null;
        }
        catch (InvalidOperationException exception)
        {
            Failure = FailureTexts.Of(exception);
        }
        catch (OperationCanceledException) when (visit.IsCancellationRequested)
        {
            return;
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            NotSavedLog(logger, exception);
            Failure = Localized.Format(Strings.Library_DecisionNotChanged, Strings.Library_CouldNotSave);
        }

        state.Refresh();
        await ReloadAsync();
    }

    [RelayCommand]
    private async Task KeepAsync()
    {
        var visit = _loads;
        try
        {
            await keep.ExecuteAsync(route.EntryId, visit);
        }
        catch (OperationCanceledException) when (visit.IsCancellationRequested)
        {
            return;
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            NotSavedLog(logger, exception);
            Failure = Strings.Library_CouldNotSave;
            return;
        }

        state.Refresh();
        overlays.Close();
    }

    private async Task ReloadAsync()
    {
        try
        {
            await LoadAsync(check: false);
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            ReadFailedLog(logger, exception);
        }
    }

    [RelayCommand]
    private void Close() => overlays.Close();

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.Snapshot) && !IsLoading)
        {
            Loading = LoadAsync(check: false);
        }
    }

    private async Task LoadAsync(bool check)
    {
        IsLoading = Offered.Count == 0;
        _entry = library.Find(route.EntryId);
        if (_entry is not { Release: { } installed } entry)
        {
            Failure = Strings.FilePicker_ThatEntryIsNoLonger;
            IsLoading = false;
            return;
        }

        try
        {
            if (check)
            {
                await updates.CheckAsync(entry.Id, _loads);
            }

            _offer = updates.For(entry.Id);
        }
        catch (OperationCanceledException) when (_loads.IsCancellationRequested)
        {
            return;
        }

        Title = Localized.Format(Strings.FilePicker_UpdateFor, entry.Name);
        Versions = VersionsOf(installed, _offer, entry.Staged);
        var marked = Offered.Where(row => row is { IsSet: false, CanToggle: true }).ToDictionary(row => row.File!.Id, row => row.IsChecked);
        var chosen = _choseSets ? Offered.Where(row => row is { IsSet: true, IsChecked: true }).Select(row => row.Set!.Id).ToHashSet() : null;
        Replace(Installed, [.. installed.Files.Select(file => PickerRow.Downloaded(file.Name, file.Size, null, Approved(file.Content), file.Content))]);
        var reviewed = SelectedRow?.Package;
        Replace(Offered, Build(entry, marked, chosen));
        SelectedRow = reviewed is null ? null : Offered.FirstOrDefault(row => row.Package == reviewed);
        Dropped = _offer?.DroppedFiles.Any(file => entry.Selection?.Sets.Any(set => entry.PackageOf(set) == file.Content) == true) == true
            ? Strings.FilePicker_TheNewVersionNoLonger
            : null;
        IsLoading = false;
        Refresh();
    }

    private List<PickerRow> Build(LibraryEntry entry, Dictionary<ProviderFileId, bool> marked, HashSet<Guid>? chosen)
    {
        var rows = new List<PickerRow>();
        var current = _offer?.Current;
        var staged = entry.Staged is { } known && (current is null || known.OfferHash == current.OfferHash) ? known : null;
        var jobs = downloads.ForItem(entry.Release!.Item)
            .Where(job => job.State is not (DownloadState.Completed or DownloadState.Cancelled or DownloadState.Failed) && job.Source.OfferHash != entry.Release.OfferHash)
            .ToList();
        var files = current?.Files.Select(file => (file.Id, file.Name, file.Size, file.Added, Offered: file)).ToList()
            ?? [.. staged?.Files.Select(file => (file.File.Id, file.File.Name, file.File.Size, Added: (DateTimeOffset?)null, Offered: (DownloadableFile?)null)) ?? []];
        var stagedSets = staged?.Sets ?? [];
        foreach (var (id, name, size, added, offered) in files)
        {
            if (staged?.Files.FirstOrDefault(file => file.File.Id == id) is { } arrived)
            {
                rows.Add(PickerRow.Downloaded(name, size, added, Approved(arrived.File.Content), arrived.File.Content));
                foreach (var set in arrived.Sets)
                {
                    var row = PickerRow.Choice(set);
                    row.IsChecked = chosen?.Contains(set.Id) ?? (stagedSets.Count == 1 || Carries(entry, set));
                    rows.Add(row);
                }
            }
            else if (jobs.Any(job => job.Source.File == id))
            {
                rows.Add(PickerRow.Queued(name, size, added));
            }
            else if (offered is not null)
            {
                var row = PickerRow.Downloadable(offered);
                row.IsChecked = row.CanToggle && (marked.TryGetValue(id, out var was) ? was : staged is null && (entry.Release.Files.Any(known => known.Id == id) || files.Count == 1));
                rows.Add(row);
            }
        }

        foreach (var row in rows)
        {
            row.PropertyChanged += OnRowChanged;
        }

        return rows;
    }

    private static bool Carries(LibraryEntry entry, VpkSet candidate) =>
        entry.Selection?.Sets.Any(used => used.Members.Count == candidate.Members.Count
            && used.Members.Zip(candidate.Members).All(pair => pair.First.Part == pair.Second.Part && pair.First.Label.SequenceEqual(pair.Second.Label))) == true;

    private bool Approved(Core.Common.Sha256 package) => TrustDecision.StateOf(inspections.DecisionsFor(package), worker.Inspector) == TrustState.Approved;

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PickerRow.IsChecked) || sender is not PickerRow changed)
        {
            return;
        }

        _choseSets |= changed.IsSet;
        if (changed is { IsSet: true, IsChecked: true })
        {
            foreach (var other in Offered.Where(row => row.IsSet && row != changed && row.IsChecked))
            {
                other.IsChecked = false;
            }
        }

        Refresh();
    }

    private static void Replace(ObservableCollection<PickerRow> target, List<PickerRow> rows)
    {
        target.Clear();
        foreach (var row in rows)
        {
            target.Add(row);
        }
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(PrimaryText));
        OnPropertyChanged(nameof(CanPrimary));
        OnPropertyChanged(nameof(PrimaryReason));
        OnPropertyChanged(nameof(CanKeep));
        OnPropertyChanged(nameof(Inspection));
        OnPropertyChanged(nameof(CanApprove));
        PrimaryCommand.NotifyCanExecuteChanged();
        ApproveCommand.NotifyCanExecuteChanged();
    }

    private static string VersionsOf(InstalledRelease installed, UpdateOffer? offer, StagedRelease? staged)
    {
        var have = Localized.Format(Strings.FilePicker_YouHaveVersion, installed.Version ?? Strings.Common_Unnumbered);
        return offer switch
        {
            { State: UpdateState.CouldNotCheck, Fallback: { } fallback } => $"{have} {Localized.Format(Strings.Update_CouldNotCheck, FailureTexts.Catalog(fallback))}",
            { Current: { } current } => Localized.Format(Strings.FilePicker_GameBananaOffersAsCheckedOn, have, current.Version ?? Strings.FilePicker_AnUnnumberedVersion, Formats.Date(offer.CheckedAt), Formats.Time(offer.CheckedAt), (staged is not null ? Strings.FilePicker_ItIsAlreadyDownloadedReview : "")),
            _ when staged is not null => Localized.Format(Strings.FilePicker_VersionIsAlreadyDownloadedAnd, have, staged.Version ?? Strings.Common_New),
            _ => have,
        };
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo guardar lo que se pidió en «Revisar actualización»")]
    private static partial void NotSavedLog(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo volver a leer la actualización que se revisa")]
    private static partial void ReadFailedLog(ILogger logger, Exception exception);
}
