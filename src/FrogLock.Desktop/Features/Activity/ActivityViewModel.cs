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
using FrogLock.Desktop.Features.Launch;
using FrogLock.Desktop.Features.Library;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Activity;

public sealed record ActivityRow(Guid Id, string Title, StatusKind Kind, string Phase, string Detail, string? ActionText, IRelayCommand? Action)
{
    public string? Figures { get; init; }

    public string? Subtitle { get; init; }

    public double? Progress { get; init; }

    public ThumbnailSource? Thumbnail { get; init; }

    public bool IsDownload { get; init; }

    public bool HasAction => Action is not null;

    public bool HasFigures => Figures is not null;

    public bool HasSubtitle => Subtitle is not null;

    public bool HasProgress => Progress is not null;

    public double ProgressValue => Progress ?? 0;

    public string AccessibleName => $"{Title}. {Phase}. {(Figures is null ? "" : Figures + ". ")}{Detail}".TrimEnd(' ', '.') + ".";

    public bool Shows(ActivityRow other) => other is not null && (this with { Action = other.Action }).Equals(other);
}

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
    INavigator navigator,
    Overlays overlays,
    GetModDetail? details = null,
    RequestThumbnail? thumbnails = null,
    ActivityScope scope = ActivityScope.Downloads) : ScreenViewModel
{
    private static string[] ImportPhases => [Strings.Activity_CopyingToTheStore, Strings.Activity_Inspecting, Strings.Activity_Extracting, Strings.Activity_SavingToTheLibrary];

    private readonly Dictionary<Guid, OperationProgress> _progress = [];
    private readonly DownloadRate _rate = new();

    private readonly Dictionary<ProviderItemId, ThumbnailSource?> _art = [];
    private CancellationToken _loads;

    private int? _pickedTab;

    private bool _showing;

    public ActivityScope Scope => scope;

    public bool ShowsTitle => scope == ActivityScope.Downloads;

    public string TabsName => scope == ActivityScope.Downloads ? Strings.Activity_ActivityTabs : Strings.Tools_GameChangesTabs;

    public string InProgressHint => scope == ActivityScope.Downloads ? Strings.Activity_InProgressHint : Strings.Tools_GameChangesInProgressHint;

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

    public bool ShowsRowHint => SelectedRow is null && !(IsAttentionTab ? IsAttentionEmpty : IsEmpty);

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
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
            _progress[operation] = progress;
            _rate.Sample(operation, progress);
            if (IsActive)
            {
                Show(state.Snapshot);
            }
        });

    private void Show(AppSnapshot snapshot)
    {
        Replace(InProgress, [.. snapshot.Unfinished.Where(Lists).Select(operation => RowOf(operation, snapshot))], SelectedInProgress, row => SelectedInProgress = row);
        var attention = snapshot.FailedOperations.Where(Lists).Select(operation => FailedRowOf(operation, snapshot))
            .Concat(scope == ActivityScope.Downloads ? snapshot.ReviewRequired.Select(ReviewRowOf) : [])
            .ToList();
        Replace(Attention, attention, SelectedAttention, row => SelectedAttention = row);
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

        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsAttentionEmpty));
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

    private static void Replace(ObservableCollection<ActivityRow> rows, List<ActivityRow> updated, ActivityRow? selected, Action<ActivityRow?> select)
    {
        if (rows.Select(row => row.Id).SequenceEqual(updated.Select(row => row.Id)))
        {
            for (var index = 0; index < updated.Count; index++)
            {
                if (!rows[index].Shows(updated[index]))
                {
                    rows[index] = updated[index];
                }
            }
        }
        else
        {
            rows.Clear();
            foreach (var row in updated)
            {
                rows.Add(row);
            }
        }

        select(rows.FirstOrDefault(row => row.Id == selected?.Id));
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
            : progress.Phase switch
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
        var downloading = operation.State == OperationState.Running && progress is { Phase: OperationPhase.Downloading, Total: > 0 };
        return new ActivityRow(operation.Id, DownloadTitle(job), kind, phase, detail, Strings.Common_Cancel,
            new AsyncRelayCommand(() => CancelDownloadAsync(job.Id)))
        {
            Figures = figures,
            Subtitle = string.Join(" · ", source.FileName, Formats.Size(source.Size)),
            Progress = downloading ? Math.Clamp((double)progress.Completed / progress.Total, 0, 1) : null,
            Thumbnail = Art(source.Item),
            IsDownload = true,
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
            var detail = await details!.ExecuteAsync(item, _loads);
            if (detail.Profile.Item is { QuickImage: { } image } shown && shown.Rating != ContentRating.Adult)
            {
                _art[item] = new ThumbnailSource(thumbnails!, image, ThumbnailSpec.Card);
                if (IsActive)
                {
                    Show(state.Snapshot);
                }
            }
        }
        catch (CatalogUnavailableException)
        {
        }
        catch (OperationCanceledException)
        {
            _art.Remove(item);
        }
    }

    private ActivityRow FailedRowOf(Operation operation, AppSnapshot snapshot)
    {
        var reason = operation.Failure is { } failure ? FailureTexts.Of(failure)
            : operation.State == OperationState.Interrupted ? Strings.Activity_ItWasInterruptedBecauseFrogLock : Strings.Activity_FailedWithNoRecordedReason;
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
                Strings.Common_Retry, new AsyncRelayCommand(() => RetryAsync(operation.Id)));
    }

    private ActivityRow ReviewRowOf(LibraryEntry entry) =>
        new(entry.Id, Localized.Format(Strings.Common_Quoted, entry.Name), StatusKind.ReviewRequired, Strings.Common_ReviewRequired,
            Strings.Activity_ItHasNoCurrentApproval,
            Strings.Common_Review, new RelayCommand(() => Review(entry.Id)))
        {
            Thumbnail = entry.Release is { } release ? Art(release.Item) : null,
            IsDownload = entry.Release is not null,
        };

    private static string TitleOf(Operation operation, AppSnapshot snapshot)
    {
        if (operation.Kind == OperationKind.Deployment)
        {
            return Strings.Activity_ApplyChangesToDeadlock;
        }

        if (operation.Kind == OperationKind.Download)
        {
            return snapshot.DownloadOf(operation) is { } job ? DownloadTitle(job) : Strings.Activity_DownloadAMod;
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

    private static string DownloadTitle(DownloadJob job) => Localized.Format(Strings.Activity_Download, job.Source.ItemName);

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

    private void Review(Guid entry)
    {
        navigator.NavigateTo(new LibraryRoute());
        (navigator.Current as LibraryViewModel)?.Reveal(entry);
    }
}
