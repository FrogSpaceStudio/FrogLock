using System.Collections.ObjectModel;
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
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Activity;

public sealed partial class ActivityViewModel
{
    private const string Unknown = "—";

    private readonly Dictionary<ProviderItemId, CollectionProgress> _collections = [];

    private readonly HashSet<ProviderItemId> _withVersions = [];

    private HashSet<ProviderItemId> _several = [];

    private Dictionary<ProviderItemId, CatalogItem> _collectionOf = [];

    private DateTimeOffset? _clearedAt;

    private double _peak;
    private Guid? _peakOf;

    private string? _place;

    private Guid? _pausable;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCurrent))]
    public partial ActivityRow? Current { get; private set; }

    public bool HasCurrent => Current is not null;

    [ObservableProperty]
    public partial string CurrentFrom { get; private set; } = "";

    [ObservableProperty]
    public partial string CurrentSpeedText { get; private set; } = Unknown;

    [ObservableProperty]
    public partial string CurrentPeakText { get; private set; } = Unknown;

    [ObservableProperty]
    public partial string CurrentRemainingText { get; private set; } = Unknown;

    [ObservableProperty]
    public partial string CurrentReceivedText { get; private set; } = "";

    [ObservableProperty]
    public partial double CurrentProgress { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentCheckText), nameof(CurrentCheckProgress))]
    public partial bool IsCurrentChecking { get; private set; }

    public string CurrentCheckText => IsCurrentChecking ? Strings.ModDetail_CheckingTheMod : Strings.Downloads_ThenCheck;

    public double CurrentCheckProgress => IsCurrentChecking ? 1 : 0;

    [ObservableProperty]
    public partial IRelayCommand? PauseCurrent { get; private set; }

    public ObservableCollection<ActivityRow> Queue { get; } = [];

    public ObservableCollection<CollectionProgress> Collections { get; } = [];

    public ObservableCollection<ActivityRow> Completed { get; } = [];

    [ObservableProperty]
    public partial string? QueueCount { get; private set; }

    [ObservableProperty]
    public partial string? AttentionCount { get; private set; }

    [ObservableProperty]
    public partial string? CompletedCount { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAttention))]
    public partial string? AttentionSummary { get; private set; }

    public bool HasAttention => AttentionSummary is not null;

    public bool HasQueue => Queue.Count + Collections.Count > 0;

    public bool HasQueueRows => Queue.Count > 0;

    public bool HasCompleted => Completed.Count > 0;

    public bool IsIdle => IsDownloads && !HasCurrent && !HasQueue && !HasAttention;

    public event Action? AttentionRequested;

    [RelayCommand]
    private void ShowAttention() => AttentionRequested?.Invoke();

    [RelayCommand]
    private void Explore() => navigator.NavigateTo(new ExploreRoute());

    [RelayCommand]
    private void ClearCompleted()
    {
        _clearedAt = (time ?? TimeProvider.System).GetUtcNow();
        Show(state.Snapshot);
    }

    private void ReadCollections(AppSnapshot snapshot)
    {
        var batches = collections?.Batches ?? [];
        _collectionOf = [];
        foreach (var batch in batches)
        {
            foreach (var item in batch.Items)
            {
                _collectionOf[item.Id] = batch.Collection;
                if (thumbnails is not null && item is { QuickImage: { } image } && item.Rating != ContentRating.Adult && _art.GetValueOrDefault(item.Id) is null)
                {
                    _art[item.Id] = new ThumbnailSource(thumbnails, image, ThumbnailSpec.Card);
                }
            }
        }

        _several =
        [
            .. snapshot.Downloads.Values.Concat(snapshot.PausedDownloads).GroupBy(job => job.Source.Item)
                .Where(jobs => jobs.Select(job => job.Source.File).Distinct().Skip(1).Any()).Select(jobs => jobs.Key),
            .. batches.SelectMany(batch => batch.WithVersions),
            .. _withVersions,
        ];
    }

    private void ShowDownloads(AppSnapshot snapshot)
    {
        var downloads = snapshot.Unfinished.Where(operation => operation.Kind == OperationKind.Download)
            .Select(operation => (Operation: operation, Job: snapshot.DownloadOf(operation))).ToList();
        ShowCollections(snapshot, downloads);

        var top = downloads.FirstOrDefault(pair => pair.Operation.State == OperationState.Running && pair.Job is not null);
        Current = top.Job is null ? null : InProgress.FirstOrDefault(row => row.Id == top.Operation.Id);
        if (top.Job is { } job)
        {
            _place = PlaceOf(job);
            ShowCurrent(top.Operation, job);
        }
        else
        {
            (PauseCurrent, _pausable) = (null, null);
        }

        var members = downloads.Where(pair => pair.Job is { } member && _collectionOf.ContainsKey(member.Source.Item)).Select(pair => pair.Operation.Id).ToHashSet();
        Sync(Queue,
        [
            .. InProgress.Where(row => row != Current && !members.Contains(row.Id)),
            .. snapshot.PausedDownloads.Where(paused => !_collectionOf.ContainsKey(paused.Source.Item)).Select(PausedRow),
        ], row => row.Id, (row, now) => row.Take(now));

        var held = snapshot.Entries.Select(entry => entry.Release?.Item).OfType<ProviderItemId>().ToHashSet();
        Sync(Completed,
        [
            .. snapshot.Recent
                .Where(operation => operation.Kind == OperationKind.Download && operation.State == OperationState.Succeeded
                    && (_clearedAt is not { } cleared || operation.FinishedAt >= cleared))
                .Select(operation => (Operation: operation, Job: snapshot.DownloadOf(operation)))
                .Where(pair => pair.Job is not null)
                .Select(pair => CompletedRow(pair.Operation, pair.Job!, held.Contains(pair.Job!.Source.Item))),
        ], row => row.Id, (row, now) => row.Take(now));

        QueueCount = CountOf(Queue.Count + Collections.Sum(collection => collection.Members.Count(member => !member.IsSettled && !IsCurrent(member))));
        AttentionCount = CountOf(Attention.Count);
        CompletedCount = CountOf(Completed.Count);
        AttentionSummary = Attention.Count == 0 ? null : AttentionText(Attention.Count);
        OnPropertyChanged(nameof(HasQueue));
        OnPropertyChanged(nameof(HasQueueRows));
        OnPropertyChanged(nameof(HasCompleted));
        OnPropertyChanged(nameof(IsIdle));
    }

    private void ShowProgress(Guid operation)
    {
        var snapshot = state.Snapshot;
        if (snapshot.Unfinished.FirstOrDefault(known => known.Id == operation) is not { } moving || InProgress.FirstOrDefault(row => row.Id == operation) is not { } row)
        {
            return;
        }

        row.Take(RowOf(moving, snapshot));
        if (snapshot.DownloadOf(moving) is not { } job)
        {
            return;
        }

        if (row == Current)
        {
            ShowCurrent(moving, job);
        }

        foreach (var member in Collections.SelectMany(collection => collection.Members).Where(member => member.Operation == operation))
        {
            member.Advance(StatusOf(moving, job));
        }
    }

    private void ShowCurrent(Operation operation, DownloadJob job)
    {
        var progress = _progress.GetValueOrDefault(operation.Id);
        var phase = PhaseOf(job, progress);
        IsCurrentChecking = IsCheck(phase);
        CurrentFrom = _place is null ? Current!.Phase : string.Join(" · ", Current!.Phase, _place);
        var known = IsCurrentChecking ? new OperationProgress(job.Source.Size, job.Source.Size) : ReceivedOf(operation.Id, phase, progress);
        CurrentProgress = known.Total > 0 ? Math.Clamp((double)known.Completed / known.Total, 0, 1) : 0;
        var received = known.Total > 0
            ? string.Join(" · ", Localized.Format(Strings.Activity_Of, Formats.Size(known.Completed), Formats.Size(known.Total)), Formats.Percent(CurrentProgress))
            : Formats.Size(job.Source.Size);
        CurrentReceivedText = phase is OperationPhase.Waiting or OperationPhase.ProviderLimited && Current.Figures is { } wait ? string.Join(" · ", received, wait) : received;
        var speed = _rate.Speed(operation.Id);
        CurrentSpeedText = SpeedText(speed);
        CurrentRemainingText = _rate.Remaining(operation.Id, progress) is { } left ? Formats.Countdown(left) : Unknown;
        if (_peakOf != operation.Id)
        {
            (_peakOf, _peak) = (operation.Id, 0);
        }

        _peak = Math.Max(_peak, speed ?? 0);
        CurrentPeakText = SpeedText(_peak > 0 ? _peak : null);
        if (IsCurrentChecking || pause is null)
        {
            (PauseCurrent, _pausable) = (null, null);
        }
        else if (_pausable != job.Id)
        {
            (PauseCurrent, _pausable) = (new AsyncRelayCommand(() => PauseAsync(job.Id)), job.Id);
        }
    }

    private OperationProgress ReceivedOf(Guid operation, OperationPhase? phase, OperationProgress progress) =>
        phase == OperationPhase.Downloading ? progress
        : phase is OperationPhase.Waiting or OperationPhase.ProviderLimited ? _received.GetValueOrDefault(operation)
        : default;

    private static string SpeedText(double? speed) => speed is { } bytes ? Localized.Format(Strings.Downloads_PerSecond, Formats.Size((long)bytes)) : Unknown;

    private static string? CountOf(int count) => count == 0 ? null : Formats.Count(count);

    private static string AttentionText(int count) =>
        count == 1 ? Strings.Downloads_NeedsAttentionOne : Localized.Format(Strings.Downloads_NeedAttention, Formats.Count(count));

    private bool IsCurrent(CollectionMember member) => Current is { } current && member.Operation == current.Id;

    private string? PlaceOf(DownloadJob job) =>
        _collectionOf.TryGetValue(job.Source.Item, out var of) && Collections.FirstOrDefault(row => row.Id == of.Id) is { } collection
            ? string.Join(" · ", Localized.Format(Strings.Activity_Of, Formats.Count(collection.Members.Count(member => member.IsSettled) + 1), Formats.Count(collection.Members.Count)),
                collection.Title)
            : null;

    private static OperationPhase? PhaseOf(DownloadJob job, OperationProgress progress) =>
        job.State is DownloadState.Verifying or DownloadState.Completed && !IsCheck(progress.Phase) ? OperationPhase.Verifying : progress.Phase;

    private static bool IsCheck(OperationPhase? phase) => phase is OperationPhase.Verifying or OperationPhase.Inspecting or OperationPhase.Extracting or OperationPhase.Saving;

    private void ShowCollections(AppSnapshot snapshot, List<(Operation Operation, DownloadJob? Job)> downloads)
    {
        var batches = collections?.Batches ?? [];
        if (batches.Count == 0)
        {
            return;
        }

        var found = Found.In(snapshot, downloads);
        var shown = new List<CollectionProgress>();
        foreach (var batch in batches)
        {
            var starting = collections!.IsStarting(batch.Collection.Id);
            List<CollectionMember> members = [.. batch.Items.Select(item => MemberOf(item, snapshot, found, starting)).OrderBy(member => member.Place)];
            if (members.TrueForAll(member => member.IsSettled))
            {
                continue;
            }

            if (!_collections.TryGetValue(batch.Collection.Id, out var row))
            {
                _collections[batch.Collection.Id] = row = new CollectionProgress(batch.Collection, new RelayCommand(() => OpenCollection(batch.Collection)));
            }

            var arrived = members.Count(member => member.HasArrived);
            var needing = members.Count(member => member.NeedsYou);
            string?[] parts =
            [
                Localized.Format(Strings.Downloads_CollectionProgress, Formats.Count(arrived), Formats.Count(members.Count)),
                members.TrueForAll(member => member.IsSettled || member.Kind == StatusKind.Pending) ? Strings.Downloads_Paused : null,
                needing > 0 ? AttentionText(needing) : null,
            ];
            row.Summary = string.Join(" · ", parts.OfType<string>());
            row.Progress = (double)arrived / members.Count;
            Sync(row.Members, members, member => member.Id, (member, now) => member.Take(now));
            shown.Add(row);
        }

        Sync(Collections, shown, row => row.Id, (_, _) => { });
    }

    private CollectionMember MemberOf(CatalogItem item, AppSnapshot snapshot, Found found, bool starting)
    {
        if (found.Moving.TryGetValue(item.Id, out var moving))
        {
            return Of(moving.Operation.State == OperationState.Running ? StatusKind.InProgress : StatusKind.Unchecked, StatusOf(moving.Operation, moving.Job),
                size: moving.Job.Source.Size, operation: moving.Operation.Id);
        }

        if (found.Paused.TryGetValue(item.Id, out var paused))
        {
            return Of(StatusKind.Pending, Strings.Downloads_Paused, resume is null ? null : Strings.Downloads_Resume,
                resume is null ? null : new AsyncRelayCommand(() => ResumeAsync(paused.Id)), paused.Source.Size);
        }

        if (found.Held.TryGetValue(item.Id, out var entry))
        {
            var size = found.Sizes.TryGetValue(item.Id, out var bytes) ? bytes : entry.Release!.Files.Sum(file => file.Size);
            return found.ToReview.Contains(entry.Id)
                ? Of(StatusKind.ReviewRequired, Strings.Explore_StateNeedsReview, Strings.Common_Review, new RelayCommand(() => Review(entry.Id)), size)
                : Of(StatusKind.Applied, Strings.Downloads_Arrived, size: size);
        }

        if (found.Failed.TryGetValue(item.Id, out var failed))
        {
            return Of(StatusKind.Failed, Strings.Common_Failed, AgainText(failed.Operation, snapshot), Again(failed.Operation, snapshot), failed.Job.Source.Size);
        }

        return starting ? Of(StatusKind.Unchecked, Strings.Activity_Queued)
            : snapshot.FailedDownloadItems.Contains(item.Id) ? Of(StatusKind.Failed, Strings.Common_Failed)
            : Of(StatusKind.Failed, Strings.Downloads_NotQueued);

        CollectionMember Of(StatusKind kind, string status, string? actionText = null, IRelayCommand? action = null, long size = 0, Guid? operation = null) =>
            new(item.Id, item.Name, kind, status, actionText, action)
            {
                Thumbnail = _art.GetValueOrDefault(item.Id),
                Size = size > 0 ? Formats.Size(size) : null,
                Operation = operation,
            };
    }

    private string StatusOf(Operation operation, DownloadJob job)
    {
        var progress = _progress.GetValueOrDefault(operation.Id);
        var phase = PhaseOf(job, progress);
        return operation.State != OperationState.Running ? Strings.Activity_Queued
            : IsCheck(phase) ? Strings.Explore_StateChecking
            : phase == OperationPhase.Downloading && progress.Total > 0 ? Formats.Percent((double)progress.Completed / progress.Total)
            : phase is OperationPhase.Waiting or OperationPhase.ProviderLimited ? Strings.Activity_Waiting
            : Strings.Common_InProgress;
    }

    private string FileText(DownloadSource source) =>
        _several.Contains(source.Item) ? string.Join(" · ", source.FileName, Formats.Size(source.Size)) : Formats.Size(source.Size);

    private ActivityRow PausedRow(DownloadJob job) =>
        new(job.Id, job.Source.ItemName, StatusKind.Pending, Strings.Downloads_Paused,
            Strings.Downloads_PausedDetail, Strings.Downloads_Resume, resume is null ? null : new AsyncRelayCommand(() => ResumeAsync(job.Id)))
        {
            Subtitle = FileText(job.Source),
            Thumbnail = Art(job.Source.Item),
            IsDownload = true,
            IsSound = job.Source.Item.Section == CatalogSection.Sound,
        };

    private ActivityRow CompletedRow(Operation operation, DownloadJob job, bool isHeld)
    {
        string?[] parts =
        [
            FileText(job.Source),
            operation.FinishedAt is { } finished ? Formats.Time(finished) : null,
            _collectionOf.TryGetValue(job.Source.Item, out var from) ? Localized.Format(Strings.Downloads_FromCollection, from.Name) : null,
        ];
        return new(operation.Id, job.Source.ItemName, StatusKind.Applied, Strings.Downloads_Downloaded,
            Localized.Format(Strings.Activity_FromItArrivesInYour, job.Source.FileName, Formats.Size(job.Source.Size), job.Source.Item.Provider, ""),
            isHeld ? Strings.ModDetail_ViewInLibrary : null, isHeld ? new RelayCommand(() => ViewInLibrary(job.Source)) : null)
        {
            Subtitle = string.Join(" · ", parts.OfType<string>()),
            Thumbnail = Art(job.Source.Item),
            IsDownload = true,
            IsSound = job.Source.Item.Section == CatalogSection.Sound,
        };
    }

    private void ViewInLibrary(DownloadSource source)
    {
        List<LibraryEntry> entries = [.. state.Snapshot.Entries.Where(entry => entry.Release?.Item == source.Item)];
        if ((entries.Find(entry => entry.Release!.Files.Any(file => file.Id == source.File)) ?? entries.FirstOrDefault()) is { } entry)
        {
            Review(entry.Id);
        }
    }

    private void OpenCollection(CatalogItem collection)
    {
        navigator.NavigateTo(new CollectionRoute(collection.Id));
        (navigator.Current as CollectionViewModel)?.Introduce(collection);
    }

    private async Task PauseAsync(Guid job)
    {
        try
        {
            await pause!.ExecuteAsync(job, _loads);
            Notice = null;
        }
        catch (InvalidOperationException exception)
        {
            Notice = FailureTexts.Of(exception);
        }

        state.Refresh();
    }

    private async Task ResumeAsync(Guid job)
    {
        try
        {
            await resume!.ExecuteAsync(job, _loads);
            Notice = null;
        }
        catch (InvalidOperationException exception)
        {
            Notice = FailureTexts.Of(exception);
        }

        state.Refresh();
    }

    private sealed record Found(
        Dictionary<ProviderItemId, (Operation Operation, DownloadJob Job)> Moving,
        Dictionary<ProviderItemId, DownloadJob> Paused,
        Dictionary<ProviderItemId, (Operation Operation, DownloadJob Job)> Failed,
        Dictionary<ProviderItemId, LibraryEntry> Held,
        HashSet<Guid> ToReview,
        Dictionary<ProviderItemId, long> Sizes)
    {
        public static Found In(AppSnapshot snapshot, IEnumerable<(Operation Operation, DownloadJob? Job)> downloads) => new(
            ByItem(downloads),
            snapshot.PausedDownloads.DistinctBy(job => job.Source.Item).ToDictionary(job => job.Source.Item),
            ByItem(snapshot.FailedOperations.Where(operation => operation.Kind == OperationKind.Download).Select(operation => (operation, snapshot.DownloadOf(operation)))),
            snapshot.Entries.Where(entry => entry.Release is not null).DistinctBy(entry => entry.Release!.Item).ToDictionary(entry => entry.Release!.Item),
            [.. snapshot.ReviewRequired.Select(entry => entry.Id)],
            snapshot.Downloads.Values.Where(job => job.State == DownloadState.Completed).DistinctBy(job => job.Source.Item)
                .ToDictionary(job => job.Source.Item, job => job.Source.Size));

        private static Dictionary<ProviderItemId, (Operation Operation, DownloadJob Job)> ByItem(IEnumerable<(Operation Operation, DownloadJob? Job)> operations)
        {
            var found = new Dictionary<ProviderItemId, (Operation Operation, DownloadJob Job)>();
            foreach (var (operation, job) in operations)
            {
                if (job is not null)
                {
                    found.TryAdd(job.Source.Item, (operation, job));
                }
            }

            return found;
        }
    }
}
