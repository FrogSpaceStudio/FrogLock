using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Downloads;
using FrogLock.Core.Inspection.Media;
using FrogLock.Core.Library;
using FrogLock.Core.Operations;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Explore;
using FrogLock.Desktop.Features.Launch;
using FrogLock.Desktop.Features.Library;
using FrogLock.Desktop.Features.ModDetail;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Activity;

public enum ActivityScope
{
    Downloads,

    Game,
}

public sealed record ActivityTab(int Value, string Text);

public sealed partial class ActivityViewModel(
    AppState state,
    RecoveryState recovery,
    OperationQueue queue,
    CancelOperation cancel,
    CancelDownload cancelDownload,
    RetryOperation retry,
    RemoveFailure remove,
    INavigator navigator,
    Overlays overlays,
    GetModDetail? details = null,
    RequestThumbnail? thumbnails = null,
    ActivityScope scope = ActivityScope.Downloads,
    PauseDownload? pause = null,
    ResumeDownload? resume = null,
    CollectionInstalls? collections = null,
    TimeProvider? time = null) : ScreenViewModel
{
    private static string[] ImportPhases => [Strings.Activity_CopyingToTheStore, Strings.Activity_Inspecting, Strings.Activity_Extracting, Strings.Activity_SavingToTheLibrary];

    private readonly Dictionary<Guid, OperationProgress> _progress = [];
    private DownloadRate _rate = new();

    private readonly Dictionary<Guid, OperationProgress> _received = [];

    internal bool Remembers(Guid operation) => _received.ContainsKey(operation);

    private readonly Dictionary<ProviderItemId, ThumbnailSource?> _art = [];

    private readonly HashSet<ProviderItemId> _unread = [];
    private CancellationToken _loads;

    private int? _pickedTab;

    private bool _showing;

    public ActivityScope Scope => scope;

    public bool IsDownloads => scope == ActivityScope.Downloads;

    public bool ShowsTabs => !IsDownloads;

    internal Action? ShowForeignFiles { get; set; }

    public ObservableCollection<ActivityRow> InProgress { get; } = [];

    public ObservableCollection<ActivityRow> Attention { get; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ActivityTab> Tabs { get; private set; } = [new(0, Strings.Common_InProgress), new(1, Strings.Activity_NeedsAttention)];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInProgressTab), nameof(IsAttentionTab), nameof(SelectedRow), nameof(ShowsRowHint))]
    public partial ActivityTab? SelectedTab { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedRow), nameof(ShowsRowHint))]
    public partial ActivityRow? SelectedAttention { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedRow), nameof(ShowsRowHint))]
    public partial ActivityRow? SelectedInProgress { get; set; }

    [ObservableProperty]
    public partial string? Notice { get; private set; }

    public bool IsInProgressTab => SelectedTab is not { Value: 1 };

    public bool IsAttentionTab => SelectedTab is { Value: 1 };

    public bool IsEmpty => InProgress.Count == 0;

    public bool IsAttentionEmpty => Attention.Count == 0;

    public ActivityRow? SelectedRow => IsAttentionTab ? SelectedAttention : SelectedInProgress;

    public bool ShowsRowHint => ShowsTabs && SelectedRow is null && (IsAttentionTab ? !IsAttentionEmpty : !IsEmpty);

    internal override void ReturnToStart()
    {
        Notice = null;
        SelectedInProgress = null;
        SelectedAttention = null;
        _pickedTab = null;
        Show(state.Snapshot);
    }

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        foreach (var item in _unread)
        {
            _art.Remove(item);
        }

        _unread.Clear();
        _rate = new DownloadRate();
        _pickedTab = null;
        state.PropertyChanged += OnStateChanged;
        recovery.PropertyChanged += OnStateChanged;
        queue.ProgressChanged += OnProgress;
        Show(state.Snapshot);
        state.Refresh();
    }

    protected override void OnDeactivated()
    {
        state.PropertyChanged -= OnStateChanged;
        recovery.PropertyChanged -= OnStateChanged;
        queue.ProgressChanged -= OnProgress;
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppState.Snapshot) or nameof(RecoveryState.Status))
        {
            Show(state.Snapshot);
        }
    }

    private void OnProgress(Guid operation, OperationProgress progress) =>
        Dispatcher.UIThread.Post(() =>
        {
            var starts = progress.Phase == OperationPhase.Downloading && _progress.GetValueOrDefault(operation).Phase != OperationPhase.Downloading;
            _progress[operation] = progress;
            _rate.Sample(operation, progress);
            if (progress is { Phase: OperationPhase.Downloading, Total: > 0 })
            {
                _received[operation] = progress;
            }

            if (IsActive)
            {
                if (IsDownloads)
                {
                    ShowProgress(operation);
                }
                else
                {
                    Show(state.Snapshot);
                }

                if (starts && state.Snapshot.Unfinished.FirstOrDefault(moving => moving.Id == operation) is { } download
                    && state.Snapshot.DownloadOf(download) is { Source.PickedByFrogLock: true })
                {
                    state.Refresh();
                }
            }
        });

    private void Show(AppSnapshot snapshot)
    {
        foreach (var finished in _received.Keys.Where(id => !snapshot.Unfinished.Any(operation => operation.Id == id)).ToList())
        {
            _received.Remove(finished);
        }

        if (IsDownloads)
        {
            ReadCollections(snapshot);
        }

        Replace(InProgress, [.. snapshot.Unfinished.Where(Lists).Select(operation => RowOf(operation, snapshot))], SelectedInProgress, row => SelectedInProgress = row);
        Replace(Attention,
        [
            .. snapshot.FailedOperations.Where(Lists).Select(operation => FailedRowOf(operation, snapshot)),
            .. IsDownloads ? snapshot.ReviewRequired.Select(ReviewRowOf) : [],
        ], SelectedAttention, row => SelectedAttention = row);
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsAttentionEmpty));
        if (IsDownloads)
        {
            ShowDownloads(snapshot);
            return;
        }

        _showing = true;
        try
        {
            ActivityTab[] tabs = [new(0, Count(Strings.Common_InProgress, InProgress.Count)), new(1, Count(Strings.Activity_NeedsAttention, Attention.Count))];
            if (!Tabs.SequenceEqual(tabs))
            {
                Tabs = tabs;
            }

            SelectedTab = Tabs[_pickedTab ?? (Attention.Count > 0 ? 1 : 0)];
        }
        finally
        {
            _showing = false;
        }

        OnPropertyChanged(nameof(ShowsRowHint));
    }

    partial void OnSelectedTabChanged(ActivityTab? value)
    {
        if (!_showing && value is not null)
        {
            _pickedTab = value.Value;
        }
    }

    private bool Lists(Operation operation) => operation.Kind.WritesGame == (scope == ActivityScope.Game);

    private static string Count(string text, int count) => count == 0 ? text : string.Create(CultureInfo.InvariantCulture, $"{text} {count}");

    private static void Replace(ObservableCollection<ActivityRow> rows, IReadOnlyList<ActivityRow> now, ActivityRow? selected, Action<ActivityRow?> select)
    {
        Sync(rows, now, row => row.Id, (row, other) => row.Take(other));
        select(rows.FirstOrDefault(row => row.Id == selected?.Id));
    }

    private static void Sync<T>(ObservableCollection<T> rows, IReadOnlyList<T> now, Func<T, object> idOf, Action<T, T> take)
    {
        var ids = now.Select(idOf).ToHashSet();
        for (var at = rows.Count - 1; at >= 0; at--)
        {
            if (!ids.Contains(idOf(rows[at])))
            {
                rows.RemoveAt(at);
            }
        }

        for (var at = 0; at < now.Count; at++)
        {
            var from = at;
            while (from < rows.Count && !idOf(rows[from]).Equals(idOf(now[at])))
            {
                from++;
            }

            if (from == rows.Count)
            {
                rows.Insert(at, now[at]);
                continue;
            }

            if (from != at)
            {
                rows.Move(from, at);
            }

            take(rows[at], now[at]);
        }
    }

    private ActivityRow RowOf(Operation operation, AppSnapshot snapshot)
    {
        if (snapshot.DownloadOf(operation) is { } job)
        {
            return DownloadRowOf(operation, job);
        }

        var running = operation.State == OperationState.Running;
        var progress = _progress.GetValueOrDefault(operation.Id);
        if (running && progress.Phase == OperationPhase.AwaitingGameClose)
        {
            return new ActivityRow(operation.Id, TitleOf(operation, snapshot), StatusKind.InProgress, Strings.Activity_WaitingForGameClose,
                Strings.Activity_CancelWaitChangesNothing, Strings.Common_Cancel, new AsyncRelayCommand(() => CancelAsync(operation.Id)));
        }

        if (running && progress.Phase == OperationPhase.Launching)
        {
            return new ActivityRow(operation.Id, TitleOf(operation, snapshot), StatusKind.InProgress, Strings.Activity_WaitingForDeadlockToStart,
                Strings.Activity_LaunchResultIsRecorded, null, null);
        }

        if (operation.Kind == OperationKind.FreeSpace)
        {
            return new ActivityRow(operation.Id, TitleOf(operation, snapshot), running ? StatusKind.InProgress : StatusKind.Unchecked,
                running ? Strings.Common_InProgress : Strings.Activity_Queued, Strings.Activity_FreeSpaceDetail, null, null);
        }

        if (operation.Kind == OperationKind.Migration || operation.Kind == OperationKind.RemoveOriginals || operation.Kind == OperationKind.RecycleMods)
        {
            var stops = operation.Kind == OperationKind.Migration ? Strings.Activity_CancelBringMods : Strings.Activity_CancelRemoveOriginals;
            var counted = running && progress is { Total: > 0 };
            return new ActivityRow(operation.Id, TitleOf(operation, snapshot), running ? StatusKind.InProgress : StatusKind.Unchecked,
                running ? Strings.Common_InProgress : Strings.Activity_Queued, running ? stops : Strings.Activity_ItIsQueuedCancelingIt,
                Strings.Common_Cancel, new AsyncRelayCommand(() => CancelAsync(operation.Id)))
            {
                Figures = counted ? Localized.Format(Strings.Activity_Of, progress.Completed, progress.Total) : null,
                Progress = counted ? Math.Clamp((double)progress.Completed / progress.Total, 0, 1) : null,
            };
        }

        if (operation.Kind == OperationKind.Autoexec || operation.Kind == OperationKind.ConVars)
        {
            return new ActivityRow(operation.Id, TitleOf(operation, snapshot), running ? StatusKind.InProgress : StatusKind.Unchecked,
                running ? Strings.Common_InProgress : Strings.Activity_Queued,
                operation.Kind == OperationKind.ConVars ? Strings.Activity_SaveConVarsDetail : Strings.Activity_SaveAutoexecDetail, null, null);
        }

        var deploying = operation.Kind.WritesGame;
        var phase = !running ? Strings.Activity_Queued
            : deploying ? progress is { Total: > 0 } ? Localized.Format(Strings.Activity_ApplyingStepOf, progress.Completed, progress.Total) : Strings.Activity_Preparing
            : progress.Completed < ImportPhases.Length ? ImportPhases[(int)progress.Completed] : Strings.Common_InProgress;
        var (actionText, detail) = deploying && running
            ? (Strings.Activity_UndoAfterThisStep, Strings.Activity_IfYouUndoItFrogLock)
            : (Strings.Common_Cancel, running ? Strings.Activity_CancelDiscardsWhatThisJob : Strings.Activity_ItIsQueuedCancelingIt);
        return new ActivityRow(operation.Id, TitleOf(operation, snapshot), running ? StatusKind.InProgress : StatusKind.Unchecked, phase, detail, actionText,
            new AsyncRelayCommand(() => CancelAsync(operation.Id)))
        {
            Progress = deploying && running && progress is { Total: > 0 } ? (double)progress.Completed / progress.Total : null,
        };
    }

    private ActivityRow DownloadRowOf(Operation operation, DownloadJob job)
    {
        var source = job.Source;
        var progress = _progress.GetValueOrDefault(operation.Id);
        var (kind, phase, figures) = operation.State != OperationState.Running
            ? (StatusKind.Unchecked, Strings.Activity_Queued, (string?)null)
            : PhaseOf(job, progress) switch
            {
                OperationPhase.Downloading => (StatusKind.InProgress, Strings.Activity_Downloading, _rate.Figures(operation.Id, progress)),
                OperationPhase.Waiting => (StatusKind.Unchecked, Strings.Activity_Waiting,
                    progress.Until is { } retryAt ? Localized.Format(Strings.Activity_RetryingAt, Formats.Time(retryAt)) : null),
                OperationPhase.ProviderLimited => (StatusKind.Unchecked, Strings.Activity_Waiting,
                    progress.Until is { } until ? Localized.Format(Strings.Activity_AsksYouToWaitUntil, source.Item.Provider, Formats.Time(until)) : null),
                OperationPhase.Verifying => (StatusKind.InProgress, Strings.Activity_Verifying, null),
                OperationPhase.Inspecting => (StatusKind.InProgress, Strings.Activity_Inspecting, null),
                OperationPhase.Extracting => (StatusKind.InProgress, Strings.Activity_Extracting, null),
                OperationPhase.Saving => (StatusKind.InProgress, Strings.Activity_Saving, null),
                _ => (StatusKind.InProgress, Strings.Activity_RequestingTheLink, null),
            };
        var detail = Localized.Format(Strings.Activity_FromItArrivesInYour, source.FileName, Formats.Size(source.Size), source.Item.Provider, (job.Restarted ? Strings.Activity_TheDownloadStartedOverBecause : ""));
        var known = operation.State == OperationState.Running ? ReceivedOf(operation.Id, PhaseOf(job, progress), progress) : default;
        return new ActivityRow(operation.Id, source.ItemName, kind, phase, detail, Strings.Common_Cancel,
            new AsyncRelayCommand(() => CancelDownloadAsync(job.Id)))
        {
            Figures = figures,
            Subtitle = FileText(source),
            Progress = known.Total > 0 ? Math.Clamp((double)known.Completed / known.Total, 0, 1) : null,
            Thumbnail = Art(source.Item),
            IsDownload = true,
            IsSound = source.Item.Section == CatalogSection.Sound,
        };
    }

    private ThumbnailSource? Art(ProviderItemId item)
    {
        if (_art.TryGetValue(item, out var known) || details is null || thumbnails is null)
        {
            return known;
        }

        _art[item] = null;
        _ = FindArtAsync(item);
        return null;
    }

    private async Task FindArtAsync(ProviderItemId item)
    {
        try
        {
            var detail = await details!.ExecuteAsync(item, _loads, preview: true);
            var several = detail.Profile.Release.Files.Count > 1 && _withVersions.Add(item);
            var image = detail.Profile.Item.Rating == ContentRating.Adult ? null : detail.Profile.Item.QuickImage;
            if (image is not null)
            {
                _art[item] = new ThumbnailSource(thumbnails!, image, ThumbnailSpec.Card);
            }

            if (IsActive && (several || image is not null))
            {
                Show(state.Snapshot);
            }
        }
        catch (CatalogUnavailableException exception)
        {
            if (exception.Failure.Kind is not (CatalogFailureKind.NotFound or CatalogFailureKind.Retired))
            {
                _unread.Add(item);
            }
        }
        catch (OperationCanceledException)
        {
            _art.Remove(item);
        }
    }

    private ActivityRow FailedRowOf(Operation operation, AppSnapshot snapshot)
    {
        var row = FailureRowOf(operation, snapshot);
        row.Notice = FailureNotices.Of(operation, snapshot.DownloadOf(operation));
        if (RemoveFailure.Allows(operation))
        {
            row.Remove = new AsyncRelayCommand(() => RemoveAsync(operation.Id));
            row.RemoveName = Localized.Format(Strings.Downloads_RemoveFromListNamed, Localized.Format(Strings.Common_Quoted, SubjectOf(operation, snapshot)));
        }

        if (IsDownloads)
        {
            row.Subtitle = row.Notice?.Sentence ?? row.Detail;
        }

        if (snapshot.DownloadOf(operation) is { } job)
        {
            row.Figures = _several.Contains(job.Source.Item) ? FileText(job.Source) : null;
            row.Thumbnail = Art(job.Source.Item);
            row.IsDownload = true;
            row.IsSound = job.Source.Item.Section == CatalogSection.Sound;
        }

        return row;
    }

    private ActivityRow FailureRowOf(Operation operation, AppSnapshot snapshot)
    {
        var reason = operation.Failure is { } failure ? FailureTexts.Of(failure)
            : operation.State == OperationState.Interrupted ? Strings.Activity_ItWasInterruptedBecauseFrogLock : Strings.Activity_FailedWithNoRecordedReason;
        if ((operation.Kind == OperationKind.Autoexec || operation.Kind == OperationKind.ConVars)
            && operation.Failure?.Code is not (FailureCode.AutoexecUnfinishedOperation or FailureCode.ConVarsUnfinishedOperation))
        {
            return new ActivityRow(operation.Id, TitleOf(operation, snapshot), StatusKind.Failed, Strings.Activity_NotSaved, reason, Strings.Activity_ViewConfig,
                new RelayCommand(() => navigator.NavigateTo(new ConfigRoute())));
        }

        return operation.Kind.WritesGame && recovery.IsPending
            ? new ActivityRow(operation.Id, TitleOf(operation, snapshot), StatusKind.Failed, Strings.Activity_Halffinished, reason, Strings.Activity_ViewRecovery,
                new RelayCommand(() => overlays.Open(new RecoveryRoute())))
            : operation.Kind == OperationKind.Deployment
            ? new ActivityRow(operation.Id, TitleOf(operation, snapshot), StatusKind.Failed, Strings.Activity_NotApplied, reason, Strings.Common_ReviewThePlan,
                new RelayCommand(() => overlays.Open(new PlanReviewRoute())))
            : operation.Kind == OperationKind.MoveOut
            ? new ActivityRow(operation.Id, TitleOf(operation, snapshot), StatusKind.Failed, Strings.Common_NotMoved, reason, Strings.Common_ViewForeignFiles,
                new RelayCommand(() =>
                {
                    if (ShowForeignFiles is { } show)
                    {
                        show();
                    }
                    else
                    {
                        navigator.NavigateTo(new ToolsRoute());
                    }
                }))
            : operation.Kind == OperationKind.Launch
            ? new ActivityRow(operation.Id, TitleOf(operation, snapshot), StatusKind.Failed,
                operation.Failure?.Code == FailureCode.LaunchUnconfirmed ? Strings.Activity_Unconfirmed : Strings.Activity_NotLaunched, reason, null, null)
            : operation.Kind == OperationKind.Remount
            ? new ActivityRow(operation.Id, TitleOf(operation, snapshot), StatusKind.Failed, Strings.Activity_NotRestored, reason, Strings.Common_ReviewThePlan,
                new RelayCommand(() => overlays.Open(new PlanReviewRoute())))
            : new ActivityRow(operation.Id, TitleOf(operation, snapshot), StatusKind.Failed, operation.State == OperationState.Interrupted ? Strings.Activity_Interrupted : Strings.Common_Failed, reason,
                AgainText(operation, snapshot), Again(operation, snapshot));
    }

    private static string AgainText(Operation operation, AppSnapshot snapshot) =>
        WithdrawnFrom(operation, snapshot) is null ? Strings.Common_Retry : Strings.Downloads_ChooseFile;

    private IRelayCommand Again(Operation operation, AppSnapshot snapshot) => WithdrawnFrom(operation, snapshot) is { } item
        ? new RelayCommand(() => ChooseFile(item))
        : new AsyncRelayCommand(() => RetryAsync(operation.Id));

    private void ChooseFile(ProviderItemId item)
    {
        navigator.NavigateTo(new ModDetailRoute(item));
        (navigator.Current as ModDetailViewModel)?.ShowFiles();
    }

    private static ProviderItemId? WithdrawnFrom(Operation operation, AppSnapshot snapshot) =>
        RunDownload.IsNoLongerOffered(operation.Failure) ? snapshot.DownloadOf(operation)?.Source.Item : null;

    private ActivityRow ReviewRowOf(LibraryEntry entry) =>
        new(entry.Id, entry.Name, StatusKind.ReviewRequired, Strings.Common_ReviewRequired,
            Strings.Activity_ItHasNoCurrentApproval,
            Strings.Common_Review, new RelayCommand(() => Review(entry.Id)))
        {
            Subtitle = Strings.Activity_ItHasNoCurrentApproval,
            Thumbnail = entry.Release is { } release ? Art(release.Item) : null,
            IsDownload = entry.Release is not null,
            IsSound = entry.Release?.Item.Section == CatalogSection.Sound,
        };

    private static string TitleOf(Operation operation, AppSnapshot snapshot)
    {
        if (operation.Kind == OperationKind.Deployment)
        {
            return Strings.Activity_ApplyChangesToDeadlock;
        }

        if (operation.Kind == OperationKind.Download)
        {
            return snapshot.DownloadOf(operation) is { } job ? job.Source.ItemName : Strings.Activity_DownloadAMod;
        }

        if (operation.Kind == OperationKind.Migration)
        {
            return Strings.Activity_BringMods;
        }

        if (operation.Kind == OperationKind.RemoveOriginals)
        {
            return Strings.Activity_RemoveOriginals;
        }

        if (operation.Kind == OperationKind.RecycleMods)
        {
            return Strings.Activity_RecycleMods;
        }

        if (operation.Kind == OperationKind.FreeSpace)
        {
            return Strings.Activity_FreeSpace;
        }

        if (operation.Kind == OperationKind.MoveOut)
        {
            return Strings.Activity_MoveOutForeignFiles;
        }

        if (operation.Kind == OperationKind.Launch)
        {
            return LaunchRequests.ModeOf(operation.Input) == LaunchWork.WithoutAddons ? Strings.Shell_PlayWithoutAddons : Strings.Shell_Play;
        }

        if (operation.Kind == OperationKind.Remount)
        {
            return Strings.Activity_RestoreAddons;
        }

        if (operation.Kind == OperationKind.Autoexec)
        {
            return Strings.Activity_SaveAutoexec;
        }

        if (operation.Kind == OperationKind.ConVars)
        {
            return Strings.Activity_SaveConVars;
        }

        try
        {
            var import = LocalModImport.Parse(operation.Input);
            return $"{(import.Adopted ? Strings.Common_Adopt : Strings.Activity_Import)} {Localized.Format(Strings.Common_Quoted, Path.GetFileName(import.SourcePath))}";
        }
        catch (FormatException)
        {
            return Strings.Activity_ImportAMod;
        }
    }

    private static string SubjectOf(Operation operation, AppSnapshot snapshot)
    {
        if (snapshot.DownloadOf(operation) is { } job)
        {
            return job.Source.ItemName;
        }

        try
        {
            return operation.Kind == OperationKind.Import ? Path.GetFileName(LocalModImport.Parse(operation.Input).SourcePath) : TitleOf(operation, snapshot);
        }
        catch (FormatException)
        {
            return TitleOf(operation, snapshot);
        }
    }

    private async Task CancelDownloadAsync(Guid job)
    {
        await cancelDownload.ExecuteAsync(job, _loads);
        state.Refresh();
    }

    private async Task CancelAsync(Guid operation)
    {
        await cancel.ExecuteAsync(operation, _loads);
        state.Refresh();
    }

    private async Task RetryAsync(Guid operation)
    {
        try
        {
            await retry.ExecuteAsync(operation, _loads);
            Notice = null;
        }
        catch (InvalidOperationException exception)
        {
            Notice = FailureTexts.Of(exception);
        }

        state.Refresh();
    }

    private async Task RemoveAsync(Guid operation)
    {
        await remove.ExecuteAsync(operation, _loads);
        state.Refresh();
    }

    private void Review(Guid entry)
    {
        navigator.NavigateTo(new LibraryRoute());
        (navigator.Current as LibraryViewModel)?.Reveal(entry);
    }
}
