using System.ComponentModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Downloads;
using FrogLock.Core.Library;
using FrogLock.Core.Library.Dependencies;
using FrogLock.Core.Library.Updates;
using FrogLock.Core.Operations;
using FrogLock.Core.Settings;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Activity;
using FrogLock.Desktop.Features.Library;
using FrogLock.Desktop.Features.ModFiles;
using FrogLock.Desktop.Features.ModPage;
using FrogLock.Desktop.Features.Stats;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Features.ModDetail;

public sealed record FactRow(string? Label, string Value)
{
    public static FactRow Of(string fact)
    {
        ArgumentNullException.ThrowIfNull(fact);
        return fact.Split([": ", "："], 2, StringSplitOptions.TrimEntries) is [{ Length: > 0 } label, var value] ? new FactRow(label, value) : new FactRow(null, fact);
    }
}

public enum DownloadStage
{
    Unavailable,

    Ready,

    InProgress,

    Installed,

    UpdateAvailable,
}

public sealed record RequirementRow(string Name, StatusKind Kind, string StateText, ProviderItemId? Item)
{
    public bool CanOpen => Item is not null && Kind != StatusKind.Prepared;

    public string AccessibleName => Localized.Format(Strings.ModDetail_Requirement, Name, StateText);
}

public sealed record DownloadResult(string Text, StatusKind Kind, FailureNoticeModel? Notice = null);

public sealed partial class ModDetailViewModel(
    ProviderItemId item,
    ModPageViewModel modPage,
    INavigator navigator,
    InstallFromProvider install,
    CurrentSettings settings,
    AppState state,
    IsolationState? isolation,
    Overlays overlays,
    UpdateChecks updates,
    ResolveRequirements requirements,
    ModFilesViewModel files,
    SwitchMod switchMod,
    ILogger<ModDetailViewModel> logger,
    OperationQueue? queue = null,
    CancelDownload? cancelDownload = null) : ScreenViewModel
{
    private readonly DateTimeOffset _visitedAt = DateTimeOffset.UtcNow;
    private string? _requestFailure;

    private (Guid Operation, string Reason)? _cancelFailure;

    private readonly Dictionary<Guid, OperationProgress> _progress = [];
    private readonly DownloadRate _rate = new();

    private CancellationToken _loads;

    private bool? _asked;
    private int _presses;

    public ProviderItemId Item => item;

    public ModPageViewModel ModPage { get; } = modPage;

    public ModFilesViewModel Files { get; } = modPage.Files = files;

    private Core.Catalog.ModDetail? Detail => ModPage.Detail;

    [ObservableProperty]
    public partial bool FilesRequested { get; set; }

    [RelayCommand]
    public void ShowFiles()
    {
        ModPage.Select(ContentTabKind.Files);
        FilesRequested = true;
    }

    public string? FilesLine => Stage == DownloadStage.Ready ? BringsFiles : null;

    public string? FilesLineRoom => IsDownloading ? BringsFiles : null;

    private string? BringsFiles => HasSeveralFiles && Files.Recommended is { } recommended
        ? Localized.Format(Strings.ModDetail_BringsFiles, FileCount, Formats.Size(recommended.Size))
        : null;

    public string? WhatDownloadDoes => Stage == DownloadStage.Ready ? DownloadOutcome : null;

    public string? WhatDownloadDoesRoom => IsDownloading ? DownloadOutcome : null;

    private string DownloadOutcome => state.Snapshot.Chosen is { } profile
        ? Localized.Format(Strings.ModDetail_WhatDownloadDoes, profile.Name)
        : Strings.ModDetail_WhatDownloadDoesNoProfile;

    public string SeeFilesText => Localized.Format(Strings.ModDetail_SeeTheFiles, FileCount);

    private int FileCount => Detail?.Profile.Release.Files.Count ?? 0;

    private bool HasSeveralFiles => FileCount > 1;

    private DownloadableFile? Offered => Detail?.Profile.Release.Files is [var only] ? only : Files.Recommended;

    public IReadOnlyList<StatsFigure> Figures =>
    [
        new(Metric(Detail?.Profile.Item.Metrics.Likes), Strings.ModDetail_LikesLabel),
        new(Metric(Detail?.Profile.Item.Metrics.Downloads), Strings.ModDetail_DownloadsLabel),
        new(Day(Detail?.Profile.Item.Added), Strings.ModDetail_PublishedLabel),
        new(Day(Detail?.Profile.Item.Updated ?? Detail?.Profile.Item.Added), Strings.ModDetail_UpdatedLabel),
    ];

    public string? Status => Detail?.Profile switch
    {
        { IsObsolete: true } profile => Localized.Format(Strings.ModDetail_TheAuthorMarkedItAs, (profile.HasUpdates ? " " + UpdatesText(profile) : "")),
        { HasUpdates: true } profile => UpdatesText(profile),
        _ => null,
    };

    public string? VersionText => Detail is null ? null : Detail.Profile.Release.Version ?? Strings.ModDetail_NotDeclared;

    public IReadOnlyList<FactRow> Facts => Detail?.Profile is not { } profile
        ? []
        :
        [
            FactRow.Of(Localized.Format(Strings.ModDetail_ViewsOnGameBanana, Metric(profile.Item.Metrics.Views))),
            FactRow.Of(Localized.Format(Strings.ModDetail_Rating, profile.Item.Rating == ContentRating.Adult ? Strings.ModDetail_AdultContentAccordingToGameBanana : Strings.Common_Unrated)),
        ];

    public IReadOnlyList<RequirementRow> Requirements => Detail?.Profile.Requirements is { Count: > 0 } declared
        ? [.. requirements.Execute(declared).Select(requirement => requirement.State switch
        {
            RequirementState.Installed => new RequirementRow(requirement.Declared.Name, StatusKind.Prepared, Strings.ModDetail_InYourLibrary, requirement.Declared.Item),
            RequirementState.Missing => new RequirementRow(requirement.Declared.Name, StatusKind.MissingContent, Strings.ModDetail_MissingFromYourLibrary, requirement.Declared.Item),
            _ => new RequirementRow(requirement.Declared.Name, StatusKind.Unchecked, Strings.ModDetail_CannotCheckLinkOutsideGameBanana, null),
        })]
        : [];

    public bool HasRequirements => Requirements.Count > 0;

    public DownloadStage Stage
    {
        get
        {
            var snapshot = state.Snapshot;
            if (Installed(snapshot) is { } entry)
            {
                return entry.Staged is not null || updates.For(entry.Id) is { IsAvailable: true } ? DownloadStage.UpdateAvailable : DownloadStage.Installed;
            }

            if (snapshot.Unfinished.Any(operation => snapshot.DownloadOf(operation)?.Source.Item == item))
            {
                return DownloadStage.InProgress;
            }

            return Detail is not { Profile.Release.Files.Count: > 0 }
                || !settings.Allows(DataFlow.GameBananaDownloads)
                || Detail.Profile.Freshness.IsFallback
                || isolation?.ImportBlockedReason is not null ? DownloadStage.Unavailable : DownloadStage.Ready;
        }
    }

    public string DownloadText => Stage switch
    {
        DownloadStage.InProgress => ProgressLabel ?? Strings.ModDetail_Download,
        DownloadStage.Ready when IsPaused(state.Snapshot) => Strings.Downloads_Resume,
        _ => Strings.ModDetail_Download,
    };

    private bool IsPaused(AppSnapshot snapshot) => snapshot.PausedDownloads.Any(job => job.Source.Item == item && job.Source.File == Offered?.Id);

    public bool CanDownload => Stage == DownloadStage.Ready;

    [ObservableProperty]
    public partial LibraryRow? Owned { get; private set; }

    public string? ProfileText => state.Snapshot.Chosen is { } profile ? Localized.Format(Strings.Library_InProfile, profile.Name) : null;

    [ObservableProperty]
    public partial string? SwitchNotice { get; private set; }

    public bool IsDownloading => Stage == DownloadStage.InProgress;

    private Operation? ShownDownload(AppSnapshot snapshot)
    {
        var mine = snapshot.Unfinished.Where(operation => snapshot.DownloadOf(operation)?.Source.Item == item).ToList();
        return mine.FirstOrDefault(operation => operation.State == OperationState.Running) ?? mine.FirstOrDefault();
    }

    private (string Label, double Fraction, string? Figures, string? Note)? Progress()
    {
        var snapshot = state.Snapshot;
        if (ShownDownload(snapshot) is not { } operation)
        {
            return null;
        }

        if (operation.State != OperationState.Running)
        {
            return (Strings.Activity_Queued, 0, null, null);
        }

        if (!_progress.TryGetValue(operation.Id, out var progress))
        {
            return (Strings.Activity_Downloading, 0, null, null);
        }

        return progress.Phase switch
        {
            OperationPhase.Downloading when progress.Total > 0 => (
                Localized.Format(Strings.ModDetail_DownloadingPercent, (int)Math.Floor(Math.Clamp((double)progress.Completed / progress.Total, 0, 1) * 100)),
                Math.Clamp((double)progress.Completed / progress.Total, 0, 1),
                _rate.Figures(operation.Id, progress), null),
            OperationPhase.Waiting => (Strings.Activity_Waiting, 0,
                progress.Until is { } retryAt ? Localized.Format(Strings.Activity_RetryingAt, Formats.Time(retryAt)) : null, null),
            OperationPhase.ProviderLimited => (Strings.Activity_Waiting, 0,
                progress.Until is { } until ? Localized.Format(Strings.Activity_AsksYouToWaitUntil, item.Provider, Formats.Time(until)) : null, null),
            OperationPhase.Verifying or OperationPhase.Inspecting or OperationPhase.Extracting or OperationPhase.Saving =>
                (Strings.ModDetail_CheckingTheMod, 1, null, Strings.ModDetail_CheckingExplains),
            _ => (Strings.Activity_Downloading, 0, null, null),
        };
    }

    public string? ProgressLabel => Progress()?.Label;

    public double ProgressFraction => Progress()?.Fraction ?? 0;

    public string? ProgressFigures => Progress()?.Figures;

    public string? ProgressNote => Progress()?.Note;

    [RelayCommand(CanExecute = nameof(IsDownloading))]
    private async Task CancelDownloadAsync()
    {
        var snapshot = state.Snapshot;
        if (cancelDownload is null || ShownDownload(snapshot) is not { } operation || snapshot.DownloadOf(operation) is not { } job)
        {
            return;
        }

        _cancelFailure = null;
        try
        {
            await cancelDownload.ExecuteAsync(job.Id, CancellationToken.None);
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            CancelFailedLog(logger, exception, item);
            _cancelFailure = (operation.Id, Strings.Library_CouldNotSave);
        }

        state.Refresh();
        Refresh();
    }

    public string? DownloadReason => Stage switch
    {
        DownloadStage.Ready or DownloadStage.InProgress or DownloadStage.Installed or DownloadStage.UpdateAvailable => null,
        _ => Detail?.Profile switch
        {
            null => null,
            { Release.Files.Count: 0 } => Strings.ModDetail_ThisModHasNoFiles,
            _ when !settings.Allows(DataFlow.GameBananaDownloads) =>
                Strings.ModDetail_YouDidNotAllowDownloads,
            { Freshness.IsFallback: true } => Strings.ModDetail_SavedPageDownloadNeedsGameBanana,
            _ => Localized.Format(Strings.ModDetail_WithoutIsolationFrogLockDoesNot, (isolation?.ImportBlockedReason ?? "")),
        },
    };

    public string? InstallStatus => Installed(state.Snapshot) is not { } entry ? null
        : updates.For(entry.Id)?.State == UpdateState.Withdrawn ? Strings.ModDetail_ThisModWasWithdrawnBy
        : Localized.Format(Strings.ModDetail_InMyModsSince, Formats.LongDate(entry.ImportedAt));

    public string? UpdateNote => Stage != DownloadStage.UpdateAvailable || Installed(state.Snapshot) is not { } entry ? null
        : entry.Staged is { } staged ? Localized.Format(Strings.Common_VersionIsAlreadyDownloadedAnd, staged.Version ?? Strings.Common_New)
        : Localized.Format(Strings.ModDetail_YouHaveVersionGameBananaOffers, entry.Release?.Version ?? Strings.Common_Unnumbered);

    public DownloadResult? Result
    {
        get
        {
            if ((_cancelFailure?.Reason ?? _requestFailure) is { } refused)
            {
                return new(refused, StatusKind.Failed);
            }

            var snapshot = state.Snapshot;
            var installed = Installed(snapshot);
            if (installed is not null && snapshot.ReviewRequired.Any(pending => pending.Id == installed.Id))
            {
                return new(snapshot.Facts.GetValueOrDefault(installed.Id)?.Chosen is not null ? Strings.ModDetail_ActiveNeedsReview : Strings.ModDetail_DownloadedNeedsReview,
                    StatusKind.ReviewRequired);
            }

            if (installed is not null && installed.ImportedAt >= _visitedAt)
            {
                return snapshot.Facts.TryGetValue(installed.Id, out var facts) && facts.Chosen is not null && snapshot.Chosen is { } profile
                    ? new(Localized.Format(Strings.ModDetail_DownloadedAndActive, profile.Name), StatusKind.Prepared)
                    : new(Strings.ModDetail_DownloadedNotActive, StatusKind.Prepared);
            }

            if (ShownDownload(snapshot) is not null)
            {
                return null;
            }

            if (installed is null && IsPaused(snapshot))
            {
                return new(Strings.Downloads_PausedDetail, StatusKind.Pending);
            }

            var failed = snapshot.FailedOperations
                .Where(operation => operation.State == OperationState.Failed && (installed is null || operation.CreatedAt >= _visitedAt)
                    && snapshot.DownloadOf(operation)?.Source.Item == item)
                .MaxBy(operation => operation.CreatedAt);
            if (failed is null)
            {
                return null;
            }

            var notice = FailureNotices.Of(failed, snapshot.DownloadOf(failed));
            return new(notice?.Sentence ?? (failed.Failure is { } failure ? FailureTexts.Of(failure)
                    : Localized.Format(Strings.ModDetail_CouldNotInstallYourLibrary, Detail?.Profile.Item.Name ?? Strings.ModDetail_TheMod)),
                StatusKind.Failed, notice);
        }
    }

    public bool HasResult => Result is not null;

    public bool HasFailureNotice => Result?.Notice is not null;

    internal Task Loading => LoadedAsync();

    private async Task LoadedAsync()
    {
        await ModPage.Loading;
        await Files.Loading;
    }

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        state.PropertyChanged += OnStateChanged;
        if (isolation is not null)
        {
            isolation.PropertyChanged += OnStateChanged;
        }

        if (queue is not null)
        {
            queue.ProgressChanged += OnProgress;
        }

        Files.PropertyChanged += OnFilesChanged;
        Files.ReviewRequested += OnReviewRequested;
        Files.UpdateRequested += OnUpdateRequested;
        ModPage.PropertyChanged += OnPageChanged;
        ModPage.PageRead += OnPageRead;
        Refresh();
        var alreadyRead = ModPage.IsReady;
        ModPage.Show(new ModPageSeed(item));
        if (alreadyRead)
        {
            ShowTilesAsync(Detail!.Profile);
        }
    }

    protected override void OnDeactivated()
    {
        state.PropertyChanged -= OnStateChanged;
        if (isolation is not null)
        {
            isolation.PropertyChanged -= OnStateChanged;
        }

        if (queue is not null)
        {
            queue.ProgressChanged -= OnProgress;
        }

        Files.PropertyChanged -= OnFilesChanged;
        Files.ReviewRequested -= OnReviewRequested;
        Files.UpdateRequested -= OnUpdateRequested;
        ModPage.PropertyChanged -= OnPageChanged;
        ModPage.PageRead -= OnPageRead;
        ModPage.Stop();
        Files.Show(null, null);
        FilesRequested = false;
    }

    private void OnPageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ModPageViewModel.Detail))
        {
            return;
        }

        OnPropertyChanged(nameof(VersionText));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(Facts));
        OnPropertyChanged(nameof(Figures));
        OnPropertyChanged(nameof(Requirements));
        OnPropertyChanged(nameof(HasRequirements));
    }

    private void OnPageRead(ModProfile page)
    {
        Refresh();
        ShowTilesAsync(page);
    }

    private Task ShowTilesAsync(ModProfile page)
    {
        Files.Show(null, item, page);
        return Files.Loading;
    }

    private void OnFilesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ModFilesViewModel.Recommended))
        {
            OnPropertyChanged(nameof(DownloadText));
            OnPropertyChanged(nameof(FilesLine));
            OnPropertyChanged(nameof(FilesLineRoom));
            OnPropertyChanged(nameof(Result));
            OnPropertyChanged(nameof(HasResult));
            OnPropertyChanged(nameof(HasFailureNotice));
        }
    }

    private void OnReviewRequested(Sha256 package)
    {
        if (Installed(state.Snapshot) is { } entry)
        {
            navigator.NavigateTo(new LibraryRoute());
            (navigator.Current as LibraryViewModel)?.ReviewFile(entry.Id, package);
        }
    }

    private void OnUpdateRequested(Guid entryId) => overlays.Open(new UpdateReviewRoute(entryId));

    private void OnProgress(Guid operation, OperationProgress progress) =>
        Dispatcher.UIThread.Post(() =>
        {
            var snapshot = state.Snapshot;
            if (snapshot.Unfinished.FirstOrDefault(known => known.Id == operation) is not { } download
                || snapshot.DownloadOf(download)?.Source.Item != item)
            {
                return;
            }

            _progress[operation] = progress;
            _rate.Sample(operation, progress);
            RefreshProgress();
        });

    private void RefreshProgress()
    {
        OnPropertyChanged(nameof(ProgressLabel));
        OnPropertyChanged(nameof(ProgressFraction));
        OnPropertyChanged(nameof(ProgressFigures));
        OnPropertyChanged(nameof(ProgressNote));
    }

    [RelayCommand(CanExecute = nameof(CanDownload), AllowConcurrentExecutions = false)]
    private async Task DownloadAsync()
    {
        if (Stage != DownloadStage.Ready || Detail is not { } shown)
        {
            return;
        }

        if (Offered is null)
        {
            await ShowTilesAsync(shown.Profile);
        }

        if (_loads.IsCancellationRequested)
        {
            return;
        }

        if (Offered is not { } file)
        {
            _requestFailure = Localized.Format(Strings.ModDetail_CouldNotInstallYourLibrary, shown.Profile.Item.Name);
            Refresh();
            return;
        }

        _cancelFailure = null;
        var visit = _loads;
        try
        {
            await install.ExecuteAsync(shown.Profile.Release, shown.Profile.Item.Name, [file], visit, pickedByFrogLock: HasSeveralFiles);
            _requestFailure = null;
        }
        catch (OperationCanceledException) when (visit.IsCancellationRequested)
        {
            _requestFailure = null;
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            RequestFailedLog(logger, exception, item);
            _requestFailure = exception is InvalidOperationException ? FailureTexts.Of(exception)
                : Localized.Format(Strings.ModDetail_CouldNotInstallYourLibrary, shown.Profile.Item.Name);
        }

        state.Refresh();
        Refresh();
    }

    [RelayCommand]
    private void OpenRequirement(RequirementRow? requirement)
    {
        if (requirement?.Item is { } required)
        {
            navigator.NavigateTo(new ModDetailRoute(required));
        }
    }

    [RelayCommand]
    private void Update()
    {
        if (Installed(state.Snapshot) is { } entry)
        {
            overlays.Open(new UpdateReviewRoute(entry.Id));
        }
    }

    [RelayCommand]
    private void ShowInLibrary()
    {
        var entry = Installed(state.Snapshot);
        navigator.NavigateTo(new LibraryRoute());
        if (entry is not null)
        {
            (navigator.Current as LibraryViewModel)?.Reveal(entry.Id);
        }
    }

    private void ShowOwned(AppSnapshot snapshot)
    {
        var entry = Installed(snapshot);
        if (Owned?.EntryId != entry?.Id)
        {
            _presses++;
            _asked = null;
            SwitchNotice = null;
            Owned?.ChosenToggled -= OnSwitched;
        }

        if (entry is null)
        {
            Owned = null;
            return;
        }

        var row = Owned?.EntryId == entry.Id ? Owned : new LibraryRow(entry.Id, entry.Name);
        row.Bytes = entry.Sets.Sum(set => set.Size);
        var wasChosen = row.IsChosen;
        row.Update(snapshot.Facts.GetValueOrDefault(entry.Id), snapshot.ObservedAt, snapshot.IsWriting, _asked);
        if (row == Owned && _asked is null && row.IsChosen != wasChosen)
        {
            SwitchNotice = null;
        }

        if (row != Owned)
        {
            row.ChosenToggled += OnSwitched;
            Owned = row;
        }
    }

    private void OnSwitched(LibraryRow row, bool on) => _ = SwitchAsync(row, on);

    private async Task SwitchAsync(LibraryRow row, bool on)
    {
        _asked = on;
        var press = ++_presses;
        var result = await switchMod.ExecuteAsync(row.EntryId, on);
        if (press != _presses)
        {
            return;
        }

        SwitchNotice = result.Notice;
        if (!result.IsSaved)
        {
            _asked = !on;
            row.Revert(!on);
        }

        await state.Refreshing;
        if (press == _presses)
        {
            _asked = null;
            Refresh();
        }
    }

    private LibraryEntry? Installed(AppSnapshot snapshot) => snapshot.Entries.FirstOrDefault(entry => entry.Release?.Item == item);

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppState.Snapshot) or nameof(IsolationState.Status) or nameof(IsolationState.IsChecking))
        {
            Refresh();
        }
    }

    private void Refresh()
    {
        var snapshot = state.Snapshot;
        foreach (var gone in _progress.Keys.Where(id => snapshot.Unfinished.All(operation => operation.Id != id)).ToList())
        {
            _progress.Remove(gone);
        }

        if (Stage is DownloadStage.InProgress or DownloadStage.Installed or DownloadStage.UpdateAvailable)
        {
            _requestFailure = null;
        }

        if (Stage != DownloadStage.InProgress || ShownDownload(snapshot)?.Id != _cancelFailure?.Operation)
        {
            _cancelFailure = null;
        }

        ShowOwned(snapshot);
        OnPropertyChanged(nameof(ProfileText));
        OnPropertyChanged(nameof(Stage));
        OnPropertyChanged(nameof(DownloadText));
        OnPropertyChanged(nameof(CanDownload));
        OnPropertyChanged(nameof(FilesLine));
        OnPropertyChanged(nameof(FilesLineRoom));
        OnPropertyChanged(nameof(SeeFilesText));
        OnPropertyChanged(nameof(WhatDownloadDoes));
        OnPropertyChanged(nameof(WhatDownloadDoesRoom));
        OnPropertyChanged(nameof(IsDownloading));
        OnPropertyChanged(nameof(DownloadReason));
        OnPropertyChanged(nameof(InstallStatus));
        OnPropertyChanged(nameof(UpdateNote));
        OnPropertyChanged(nameof(Result));
        OnPropertyChanged(nameof(HasResult));
        OnPropertyChanged(nameof(HasFailureNotice));
        RefreshProgress();
        DownloadCommand.NotifyCanExecuteChanged();
        CancelDownloadCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void Back() => navigator.Leave();

    private static string Metric(long? value) => value is { } count ? Formats.Count(count) : Strings.Common_NotAvailable;

    private static string Day(DateTimeOffset? at) => at is { } day ? Formats.LongDate(day) : Strings.Common_NotAvailable;

    private static string UpdatesText(ModProfile profile) => profile.UpdatesCount switch
    {
        0 => Strings.ModDetail_TheAuthorHasPublishedUpdates,
        1 => Strings.ModDetail_TheAuthorHasPublished1,
        var count => Localized.Format(Strings.ModDetail_TheAuthorHasPublishedUpdates2, count),
    };

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo pedir la descarga de {Item}")]
    private static partial void RequestFailedLog(ILogger logger, Exception exception, ProviderItemId item);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo cancelar la descarga de {Item}")]
    private static partial void CancelFailedLog(ILogger logger, Exception exception, ProviderItemId item);
}
