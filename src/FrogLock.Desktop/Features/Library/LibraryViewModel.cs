using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Controls.Selection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment;
using FrogLock.Core.Deployment.ForeignContent;
using FrogLock.Core.Inspection;
using FrogLock.Core.Library;
using FrogLock.Core.Library.Overlaps;
using FrogLock.Core.Operations;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Explore;
using FrogLock.Desktop.Features.FilePicker;
using FrogLock.Desktop.Features.Filters;
using FrogLock.Desktop.Features.ModFiles;
using FrogLock.Desktop.Features.ModPage;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Features.Stats;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Features.Library;

public sealed partial class LibraryViewModel : ScreenViewModel
{
    private readonly IsolationState _isolation;
    private readonly AppState _state;
    private readonly InstallationState _installations;
    private readonly EditDraft _edit;
    private readonly ApplyChosen _apply;
    private readonly LibraryImages _images;
    private readonly ReadLoadRanks _ranks;
    private readonly LibraryDetails _details;
    private readonly RemoveEntry _remove;
    private readonly OperationQueue _operations;
    private readonly Overlays _overlays;
    private readonly INavigator _navigator;
    private readonly LibraryUpdates _updates;
    private readonly SwitchMod _switch;
    private readonly ILogger<LibraryViewModel> _logger;
    private readonly Dictionary<Guid, LibraryRow> _rows = [];
    private IReadOnlySet<string> _foreignDismissed = new HashSet<string>();
    private readonly Action _offersChanged;
    private List<Guid> _order = [];

    private bool _isRead;
    private CancellationToken _loads;

    private int _detailsRequest;
    private (Guid Entry, Guid? Profile, bool Chosen, Sha256? Reviewing)? _detailsContext;

    private (Guid Entry, Sha256 Package)? _reviewing;
    private string? _reviewReason;

    private Guid? _shown;

    private bool _quiet;

    private bool _syncing;

    private Dictionary<Guid, (bool Chosen, Placement? At)>? _frozen;

    public LibraryViewModel(IsolationState isolation, AppState state, InstallationState installations, EditDraft edit, LibraryDetails details,
        RemoveEntry remove, OperationQueue operations, Overlays overlays, EntryFilesViewModel entryFiles, OverlapState overlapIndex, INavigator navigator,
        ApplyChosen apply, LibraryImages images, ReadLoadRanks ranks, LibraryUpdates updates, ModPageViewModel modPage, ModFilesViewModel files, TimeProvider time,
        SwitchMod switchMod, ILogger<LibraryViewModel> logger,
        FrogLock.Core.Inspection.Media.RequestThumbnail? thumbnails = null)
    {
        _updates = updates;
        _switch = switchMod;
        _logger = logger;
        _apply = apply;
        _images = images;
        _ranks = ranks;
        _navigator = navigator;
        _isolation = isolation;
        _state = state;
        _installations = installations;
        _edit = edit;
        _details = details;
        _remove = remove;
        _operations = operations;
        _overlays = overlays;
        EntryFiles = entryFiles;
        EntryFiles.PropertyChanged += OnEntryFilesChanged;
        ModPage = modPage;
        ModPage.PageRead += OnPageRead;
        Files = files;
        Files.ReviewRequested += package =>
        {
            if (SelectedRow is { } row)
            {
                ReviewFile(row.EntryId, package);
            }
        };
        Files.UpdateRequested += _updates.OpenReview;
        _offersChanged = () => Show(_state.Snapshot);
        Filters = new FilterBarViewModel(NsfwFilter.Show, time, thumbnails, LibrarySorts);
        Filters.Changed += OnFiltersChanged;
        Filters.SortChanged += OnFiltersChanged;
        _updates.Changed += () => ShowStages(_state.Snapshot);
        _updates.NotSaved += () => Notice = Strings.Library_CouldNotSave;
        Selection = new SelectionModel<LibraryRow>(Rows) { SingleSelect = false };
        Selection.SelectionChanged += (_, _) => OnSelectionChanged();
        Selection.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Selection.AnchorIndex))
            {
                OnSelectionChanged();
            }
        };
        Rows.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsFilteredEmpty));
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(CanArrange));
        };
        overlapIndex.Changed += () =>
        {
            if (SelectedRow is { } row)
            {
                Loading = LoadDetailsAsync(row);
            }

            _conflictsOf = null;
            Conflicting = ShowConflictsAsync();
        };
    }

    private static IReadOnlyList<SortOption> LibrarySorts =>
    [
        new(BarSort.Default, Strings.Library_LoadOrder),
        new(BarSort.Name, Strings.Library_SortName),
        new(BarSort.Newest, Strings.Library_SortAdded),
        new(BarSort.Updated, Strings.Library_SortUpdated),
    ];

    public IReadOnlyList<ViewChoice> ViewChoices { get; } = [new(false, Strings.Library_Cards), new(true, Strings.Library_List)];

    public ViewChoice SelectedViewChoice
    {
        get => ViewChoices[IsListView ? 1 : 0];
        set
        {
            if (value is not null)
            {
                IsListView = value.IsList;
            }
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedViewChoice), nameof(ShowsCards), nameof(ShowsList), nameof(ReorderHint))]
    public partial bool IsListView { get; set; }

    public bool ShowsCards => IsGridShown && !IsListView && !ShowsOverlaps;

    public bool ShowsList => IsGridShown && IsListView && !ShowsOverlaps;

    public bool ShowsOverlaps => IsGridShown && Query.Status == StatusFilter.Conflicts;

    public bool CanArrange => !IsEmpty && !ShowsOverlaps;

    partial void OnIsListViewChanged(bool value)
    {
        if (value && IsSelecting)
        {
            LeaveSelecting();
        }

        _frozen = null;
        ShowRows();
    }

    public bool CanReorder => Query.Sort == BarSort.Default && ReadOnlyReason is null && _state.Snapshot.Chosen is not null;

    public string? ReorderHint => IsListView && Query.Sort != BarSort.Default && Query.Status != StatusFilter.Conflicts
        ? Localized.Format(Strings.Library_SortedByMoveHint, Filters.Sort.Text)
        : null;

    internal Task Moving { get; private set; } = Task.CompletedTask;

    internal Task Conflicting { get; private set; } = Task.CompletedTask;

    public event Action<LibraryRow>? Moved;

    internal event Action? FilesRequested;

    [ObservableProperty]
    public partial string? Announcement { get; private set; }

    [ObservableProperty]
    public partial bool IsCheckingUpdates { get; private set; }

    private readonly HashSet<Guid> _tagged = [];

    private Task _tagging = Task.CompletedTask;
    private int _conflictsRequest;

    private string? _conflictsOf;

    private int _ownMoves;

    private string? _orderAnnouncement;

    private (OverlapReport Report, ChosenLayers Layers)? _overlaps;

    private OverlapGroups? _groups;
    private HashSet<Guid> _portraitHolders = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OverlapsUnknown), nameof(ShowsNoOverlapMatch))]
    public partial OverlapGroups? Overlapping { get; private set; }

    public string? OverlapsUnknown => Overlapping is null ? Strings.Common_OverlapsNotAnalyzed : null;

    public bool ShowsNoOverlapMatch => Overlapping is { IsEmpty: true, IsFiltered: true };

    private int GlobalCount => _rows.Values.Count(row => row.ChosenAt?.Layer == Layer.Global);

    public EntryFilesViewModel EntryFiles { get; }

    public ModPageViewModel ModPage { get; }

    public ModFilesViewModel Files { get; }

    public ReplaceableCollection<LibraryRow> Rows { get; } = [];

    public SelectionModel<LibraryRow> Selection { get; }

    public FilterBarViewModel Filters { get; }

    public ObservableCollection<StatusTab> StatusTabs { get; } = [new(StatusFilter.All), new(StatusFilter.Chosen), new(StatusFilter.NotChosen)];

    public StatusTab? SelectedStatusTab
    {
        get => StatusTabs.FirstOrDefault(tab => tab.Value == Query.Status);
        set
        {
            if (value is not null)
            {
                Query = Query with { Status = value.Value };
            }
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Search), nameof(SelectedStatusTab), nameof(ShowsOverlaps), nameof(ShowsCards), nameof(ShowsList), nameof(CanArrange))]
    public partial LibraryQuery Query { get; set; } = LibraryQuery.Default;

    public string Search
    {
        get => Query.Search;
        set => Query = Query with { Search = value ?? "" };
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(OrderText), nameof(PageUpdateText), nameof(ReviewExplanation), nameof(ReviewSpoken), nameof(Figures), nameof(CheckLine), nameof(ProfileText), nameof(MoveLayerText))]
    public partial LibraryRow? SelectedRow { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGridShown), nameof(ShowsTools), nameof(ShowsCards), nameof(ShowsList), nameof(ShowsOverlaps), nameof(CanArrange))]
    public partial bool IsPageOpen { get; private set; }

    public bool IsGridShown => !IsPageOpen;

    public bool ShowsTools => !IsPageOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsBulkBar))]
    public partial bool IsSelecting { get; private set; }

    public int UpdatableCount => _rows.Values.Count(row => row.Stage == UpdateStage.Available);

    public bool CanUpdateAll => UpdatableCount > 0 && !_updates.IsBusy;

    public string UpdateAllText => Localized.Format(Strings.Library_UpdateAll, UpdatableCount);

    public bool IsUpdating => _updates.IsBusy;

    public string? UpdatingText => _updates.IsBusy
        ? Localized.Format(Strings.Library_UpdatingOf, Math.Min(_updates.Batch.Total, _updates.Batch.Done + 1), _updates.Batch.Total)
        : null;

    public string? PageUpdateText => SelectedRow is { Stage: UpdateStage.Available } ? EntryFiles.UpdateText : null;

    public string? CheckLine => EntryFiles.CheckOutcome ?? (PageUpdateText is null ? EntryFiles.UpdateText : null);

    public IReadOnlyList<StatsFigure> Figures => SelectedRow is { } row && EntryOf(row) is { } entry
        ?
        [
            new(entry.Release?.Version ?? Strings.Common_Unnumbered, Strings.Common_Version),
            new(row.Size, Strings.Library_FigureOnDisk),
            new(Formats.Date(entry.ImportedAt), Strings.Library_FigureSince),
            row.LoadNumber is { } place
                ? new(Localized.Format(Strings.Library_PlaceOf, place, _rows.Values.Count(other => other.LoadNumber is not null)), Strings.Library_FigurePlace)
                : new(RichText.Plain(Strings.Library_Deactivated), Strings.Library_FigurePlace, IsWord: true),
        ]
        : [];

    private LibraryEntry? EntryOf(LibraryRow row) => _state.Snapshot.Entries.FirstOrDefault(entry => entry.Id == row.EntryId);

    public string? ProfileText => _state.Snapshot.Chosen is { } profile ? Localized.Format(Strings.Library_InProfile, profile.Name) : null;

    public string ReviewExplanation => Details is { Report: null } details && details.EntryId == SelectedRow?.EntryId
        ? details.OutcomeText
        : Localized.Format(Strings.Library_ReviewExplanation, (ReviewedFile is null ? SelectedRow?.ReviewReason : _reviewReason) ?? Strings.Common_ReviewRequired);

    public string ReviewSpoken => ReviewedFile is { } file ? $"{Localized.Format(Strings.Library_ReviewOfFile, file)}. {ReviewExplanation}" : ReviewExplanation;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReviewExplanation), nameof(ReviewSpoken))]
    public partial string? ReviewedFile { get; private set; }

    public string? OrderText => SelectedRow?.ChosenAt is { } at
        ? Localized.Format(Strings.Library_PositionOf, at.Position + 1, _rows.Values.Count(row => row.ChosenAt?.Layer == at.Layer), (at.Layer == Layer.Global ? Strings.Common_InGlobal : Strings.Common_InTheProfile))
        : null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReviewExplanation), nameof(ReviewSpoken))]
    [NotifyCanExecuteChangedFor(nameof(ApproveCommand), nameof(KeepBlockedCommand))]
    public partial EntryDetails? Details { get; private set; }

    [ObservableProperty]
    public partial string? Notice { get; private set; }

    public bool HasSelection => SelectedRow is not null;

    public int SelectionCount => Selection.Count;

    public bool ShowsBulkBar => IsSelecting && Confirmation is null;

    public string SelectionCountText => SelectionCount == 1 ? Strings.Library_OneSelected : Localized.Format(Strings.Library_CountSelected, SelectionCount);

    public string TextBeforeCount => SplitAtCount()[0].Trim();

    public string TextAfterCount => SplitAtCount()[^1].Trim();

    private string[] SplitAtCount() => SelectionCountText.Split(SelectionCount.ToString(CultureInfo.CurrentCulture), 2);

    public string ActivateInText => _state.Snapshot.Chosen is { } profile ? Localized.Format(Strings.Library_ActivateIn, profile.Name) : Strings.Library_Enable;

    public bool CanSelectMore => SelectionCount < Rows.Count;

    public string SelectVisibleText => Localized.Format(Strings.Library_SelectTheVisible, Rows.Count);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsBulkBar))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial BulkConfirmation? Confirmation { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RetryFailedCommand))]
    public partial BulkOutcome? Outcome { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ActivateSelectionCommand), nameof(DeactivateSelectionCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveSelectionCommand), nameof(ConfirmCommand), nameof(RetryFailedCommand))]
    [NotifyCanExecuteChangedFor(nameof(ActivateAllCommand), nameof(DeactivateAllCommand))]
    public partial bool IsBusy { get; private set; }

    public bool IsEmpty => _isRead && _rows.Count == 0 && Rows.Count == 0;

    public string NoModsText => _state.Snapshot.Chosen is { } profile
        ? Localized.Format(Strings.Library_NoModsYetBody, profile.Name)
        : Strings.Library_NoModsYetBodyNoProfile;

    public bool IsFilteredEmpty => _rows.Count > 0 && Rows.Count == 0;

    public Func<CancellationToken, Task<IReadOnlyList<string>>>? PickFiles { get; set; }

    public string? ImportReason => _isolation.ImportBlockedReason;

    public string? ImportNextStep => _isolation.IsUnavailable ? Strings.Library_PressCheckNowInThe : null;

    public bool CanImport => ImportReason is null;

    public string? ReadOnlyReason => _installations.IsLoaded && _installations.Selected is null
        ? Strings.Library_WithoutAnInstallationTheLibraryIs
        : null;

    internal Task Toggling { get; private set; } = Task.CompletedTask;

    internal Task Loading { get; private set; } = Task.CompletedTask;

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        _isolation.PropertyChanged += OnIsolationChanged;
        _state.PropertyChanged += OnStateChanged;
        _installations.PropertyChanged += OnInstallationChanged;
        EntryFiles.OffersChanged += _offersChanged;
        OnIsolationChanged(this, new PropertyChangedEventArgs(null));
        _frozen = null;
        AskMissing(_state.Snapshot);
        Show(_state.Snapshot);
        ShowMod();
        _state.Refresh();
    }

    private void AskMissing(AppSnapshot snapshot)
    {
        _images.AskAgain();
        var untagged = new List<(LibraryRow Row, InstalledRelease Release)>();
        foreach (var entry in snapshot.Entries)
        {
            if (entry.Release is not { } release || !_rows.TryGetValue(entry.Id, out var row))
            {
                continue;
            }

            if (row.Thumbnail is null)
            {
                _ = ShowThumbnailAsync(row, release);
            }

            if (row.Published is null)
            {
                _ = ShowPublicationAsync(row, release);
            }

            if (!_tagged.Contains(row.EntryId))
            {
                untagged.Add((row, release));
            }
        }

        if (untagged.Count > 0 && _tagging.IsCompleted)
        {
            _tagging = ShowTagsAsync(untagged);
        }
    }

    protected override void OnDeactivated()
    {
        _isolation.PropertyChanged -= OnIsolationChanged;
        _state.PropertyChanged -= OnStateChanged;
        _installations.PropertyChanged -= OnInstallationChanged;
        EntryFiles.OffersChanged -= _offersChanged;
        ShowMod();
        _updates.ForgetDone();
        Announcement = null;
    }

    [RelayCommand(CanExecute = nameof(CanImport), AllowConcurrentExecutions = false)]
    private async Task AddLocalFileAsync(CancellationToken cancellationToken)
    {
        if (PickFiles is null)
        {
            return;
        }

        await EnqueueImportsAsync(await PickFiles(cancellationToken), cancellationToken);
    }

    [RelayCommand(CanExecute = nameof(CanImport), AllowConcurrentExecutions = true)]
    private async Task ImportDroppedAsync(IReadOnlyList<string> paths)
    {
        var mods = paths.Where(IsMod).ToList();
        var skipped = paths.Where(path => !IsMod(path)).ToList();

        Notice = skipped.Count == 0 ? null
            : (skipped.Count == 1
                ? Localized.Format(Strings.Library_NotImportedOne, Path.GetFileName(skipped[0].TrimEnd('\\', '/')))
                : Localized.Format(Strings.Library_NotImportedMany, skipped.Count))
              + " " + (mods.Count > 0 ? Strings.Library_TheRestIsImporting : Strings.Library_YourLibraryHasNotChanged);

        await EnqueueImportsAsync(mods, CancellationToken.None);
    }

    internal static IReadOnlyList<string> ModExtensions { get; } = [".zip", ".7z", ".rar", ".vpk"];

    private static bool IsMod(string path) =>
        Path.IsPathFullyQualified(path) && ModExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    private async Task EnqueueImportsAsync(IEnumerable<string> paths, CancellationToken cancellationToken)
    {
        foreach (var path in paths)
        {
            var import = new LocalModImport(Guid.CreateVersion7(), path);
            await _operations.EnqueueAsync(OperationKind.Import, null, import.ToInput(), cancellationToken);
        }
    }

    [RelayCommand]
    private void ToggleSelected(LibraryRow? row)
    {
        if ((row ?? SelectedRow) is { CanChoose: true } target && ReadOnlyReason is null)
        {
            target.IsChosen = !target.IsChosen;
        }
    }

    [RelayCommand]
    private void ShowLoadOrder()
    {
        var opened = IsPageOpen ? SelectedRow : null;
        LeaveOverlaps();
        IsListView = true;
        Filters.Sort = Filters.SortOptions.First(option => option.Value == BarSort.Default);
        IsPageOpen = false;

        if (opened is not null && !Rows.Contains(opened))
        {
            ClearFilters();
            SelectedRow = opened;
        }
    }

    [RelayCommand]
    private void BringFromOtherManager() => _overlays.Open(_installations.Selected is null ? new OnboardingRoute() : new ImportModsRoute());

    [RelayCommand]
    private void OpenExplore() => _navigator.NavigateTo(new ExploreRoute());

    [RelayCommand]
    private void SeeCollections()
    {
        _navigator.NavigateTo(new ExploreRoute());
        if (_navigator.Current is ExploreViewModel explore)
        {
            explore.SelectedSection = ExploreViewModel.Sections.First(section => section.Value == CatalogSection.Collection);
            explore.Search = "";
        }
    }

    [RelayCommand(CanExecute = nameof(CanRunAll))]
    private Task ActivateAllAsync() =>
        RunAsync(BulkAction.Activate, [.. _order.Select(id => _rows[id]).Where(row => !row.IsChosen && row.CannotChoose is null).Select(row => (row.EntryId, row.Name))]);

    [RelayCommand(CanExecute = nameof(CanRunAll))]
    private Task DeactivateAllAsync() =>
        RunAsync(BulkAction.Deactivate, [.. _order.Select(id => _rows[id]).Where(row => row.IsChosen).Select(row => (row.EntryId, row.Name))]);

    private bool CanRunAll() => !IsBusy && ReadOnlyReason is null;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task CheckUpdatesAsync()
    {
        IsCheckingUpdates = true;
        Announcement = null;
        try
        {
            var found = await _updates.CheckAllAsync(_state.Snapshot.Entries, _loads);
            Announcement = found switch
            {
                0 => Strings.Library_NoNewVersions,
                1 => Strings.Library_OneNewVersion,
                _ => Localized.Format(Strings.Library_NewVersions, found),
            };
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            IsCheckingUpdates = false;
            _state.Refresh();
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task MoveUpAsync(LibraryRow? row)
    {
        if ((row ?? SelectedRow) is not { CanGoUp: true, ChosenAt: { } at } target || Neighbor(target, -1) is not { ChosenAt: { } before })
        {
            return Task.CompletedTask;
        }

        return MoveAsync(target, before.Layer == at.Layer ? before : new Placement(Layer.Global, GlobalCount));
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task MoveDownAsync(LibraryRow? row)
    {
        if ((row ?? SelectedRow) is not { CanGoDown: true, ChosenAt: { } at } target || Neighbor(target, 1) is not { ChosenAt: { } after })
        {
            return Task.CompletedTask;
        }

        return MoveAsync(target, after.Layer == at.Layer ? after : new Placement(Layer.Profile, 0));
    }

    [RelayCommand]
    private Task MoveLayerAsync()
    {
        if (SelectedRow is not { ChosenAt: { } at } row)
        {
            return Task.CompletedTask;
        }

        return MoveAsync(row, at.Layer == Layer.Global ? new Placement(Layer.Profile, 0) : new Placement(Layer.Global, GlobalCount));
    }

    public string MoveLayerText => SelectedRow?.IsInGlobal == true ? Strings.Order_MoveToProfile : Strings.Order_MoveToGlobal;

    public Task DropAsync(LibraryRow dragged, LibraryRow target)
    {
        ArgumentNullException.ThrowIfNull(dragged);
        ArgumentNullException.ThrowIfNull(target);
        return CanReorder && dragged != target && dragged.ChosenAt is not null && target.ChosenAt is { } to
            ? MoveAsync(dragged, dragged.IsInGlobal && to.Layer == Layer.Profile ? to with { Position = to.Position + 1 } : to)
            : Task.CompletedTask;
    }

    private LibraryRow? Neighbor(LibraryRow row, int step)
    {
        for (var i = Rows.IndexOf(row) + step; i >= 0 && i < Rows.Count; i += step)
        {
            if (Rows[i].ChosenAt is not null)
            {
                return Rows[i];
            }
        }

        return null;
    }

    private Task MoveAsync(LibraryRow row, Placement to) => Moving = RunMoveAsync([row], _ => to);

    private async Task RunMoveAsync(List<LibraryRow> rows, Func<int, Placement> to, string? done = null)
    {
        var row = rows[0];
        if (to(0).Layer == Layer.Global && !row.IsInGlobal && GlobalCount >= SlotAllocator.GlobalCapacity)
        {
            Notice = Localized.Format(Strings.Order_TheOrderDidNotChange, SlotAllocator.GlobalCapacity, SlotAllocator.GlobalCapacity);
            return;
        }

        var moved = 0;
        var loads = _loads;
        _ownMoves++;
        try
        {
            ChosenLayers? chosen = null;
            for (var i = 0; i < rows.Count; i++)
            {
                chosen = await _edit.ExecuteAsync(new MoveEntry(rows[i].EntryId, to(i).Layer, to(i).Position), loads);
                moved++;
            }

            Notice = null;
            if (done is not null)
            {
                Announcement = _orderAnnouncement = done;
            }
            else if (chosen!.PlacementOf(row.EntryId) is { } now)
            {
                var number = (now.Layer == Layer.Global ? 0 : chosen.EntriesOf(Layer.Global).Count) + now.Position + 1;
                var text = (row.IsInGlobal, now.Layer) switch
                {
                    (false, Layer.Global) => Strings.Library_MovedIntoGlobal,
                    (true, Layer.Profile) => Strings.Library_MovedOutOfGlobal,
                    _ => Strings.Library_MovedTo,
                };
                Announcement = _orderAnnouncement = Localized.Format(text, row.Name, number);
            }
        }
        catch (OperationCanceledException) when (loads.IsCancellationRequested)
        {
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            var reason = ReasonOf(exception);
            Notice = moved == 0
                ? Localized.Format(Strings.Order_TheOrderDidNotChange2, reason)
                : Localized.Format(moved == 1 ? Strings.Library_MovedOnlyOne : Strings.Library_MovedOnly, moved, rows.Count, reason);
            if (moved > 0)
            {
                ForgetOrderAnnouncement();
            }
        }

        if (moved > 0)
        {
            _frozen = null;
            await ApplyOrderAsync();
        }

        if (done is null)
        {
            SelectedRow = row;
        }

        _state.Refresh();
        await _state.Refreshing;
        _ownMoves--;
        if (done is null)
        {
            Moved?.Invoke(row);
        }
    }

    private async Task ApplyOrderAsync()
    {
        try
        {
            await _apply.RequestAsync();
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            NotAppliedLog(_logger, exception);
            Notice = Notice is { } said ? said + " " + Strings.Library_SavedNotApplied : Strings.Library_SavedNotApplied;
            ForgetOrderAnnouncement();
        }
    }

    private void ForgetOrderAnnouncement()
    {
        if (Announcement is not null && Announcement == _orderAnnouncement)
        {
            Announcement = null;
        }
    }

    private string ReasonOf(Exception exception)
    {
        if (exception is InvalidOperationException)
        {
            return FailureTexts.Of(exception);
        }

        NotSavedLog(_logger, exception);
        return Strings.Library_CouldNotSave;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ShowHudPortraitsAsync() => InTurnAsync(() =>
        Overlapping?.Portraits is { CanChange: true, HudOnTop: false } portraits && RowsOf(portraits.Huds) is { Count: > 0 } huds
            ? RunMoveAsync(huds, index => new Placement(Layer.Profile, index), portraits.HudsChosen)
            : Task.CompletedTask);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ShowSkinPortraitsAsync() => InTurnAsync(() =>
        Overlapping?.Portraits is { CanChange: true, SkinsOnTop: false } portraits && RowsOf(portraits.Huds) is { Count: > 0 } huds
            ? RunMoveAsync(huds, _ => new Placement(Layer.Profile, _rows.Values.Count(row => row.ChosenAt?.Layer == Layer.Profile) - 1), Strings.Library_PortraitsNowSkins)
            : Task.CompletedTask);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task UseThoseOfAsync(SharedPair? pair) => InTurnAsync(() =>
        pair is { CanSwap: true } && _rows.GetValueOrDefault(pair.Covered) is { } covered && _rows.GetValueOrDefault(pair.Shown)?.ChosenAt is { } shown
            ? RunMoveAsync([covered], _ => shown, Localized.Format(Strings.Library_FilesNowFirst, covered.Name))
            : Task.CompletedTask);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task MoveToProfileAsync(Guid? entryId) => InTurnAsync(() =>
        entryId is { } id && _rows.GetValueOrDefault(id) is { IsInGlobal: true } row ? RunMoveAsync([row], _ => new Placement(Layer.Profile, 0)) : Task.CompletedTask);

    private Task InTurnAsync(Func<Task> move)
    {
        var before = Moving;
        return Moving = RunAsync();

        async Task RunAsync()
        {
            await Task.WhenAny(before);
            try
            {
                await move();
                await Task.WhenAny(Conflicting);
            }
            finally
            {
                Settled?.Invoke();
            }
        }
    }

    public event Action? Settled;

    private List<LibraryRow> RowsOf(IEnumerable<Guid> entries) => [.. entries.Select(id => _rows.GetValueOrDefault(id)).OfType<LibraryRow>()];

    private void LeaveOverlaps()
    {
        if (Query.Status == StatusFilter.Conflicts)
        {
            Query = Query with { Status = StatusFilter.All };
        }
    }

    private async Task ShowConflictsAsync()
    {
        var chosen = string.Join('|', _state.Snapshot.Entries
            .Select(entry => (Entry: entry, At: _rows.GetValueOrDefault(entry.Id)?.ChosenAt))
            .Where(pair => pair.At is not null)
            .OrderBy(pair => (pair.At!.Value.Layer, pair.At.Value.Position))
            .Select(pair => pair.At!.Value.Layer + ":" + pair.Entry.Id + ":" + string.Join(',', pair.Entry.Selection?.Sets.Select(set => set.Id) ?? [])));
        if (chosen == _conflictsOf)
        {
            return;
        }

        if (_conflictsOf is not null && _ownMoves == 0 && Announcement is not null && Announcement == _orderAnnouncement)
        {
            Announcement = null;
        }

        _conflictsOf = chosen;
        var request = ++_conflictsRequest;
        (OverlapReport Report, ChosenLayers Layers)? found;
        try
        {
            found = await Task.Run(_details.ChosenOverlaps);
        }
#pragma warning disable CA1031
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
            found = null;
            _conflictsOf = null;
        }

        if (request != _conflictsRequest)
        {
            return;
        }

        _overlaps = found;
        ShowOverlaps();
    }

    private void ShowOverlaps()
    {
        _groups = _overlaps is { } known ? OverlapGroups.Of(known.Report, _rows, known.Layers) : null;
        _portraitHolders = _overlaps is { } holders ? [.. holders.Report.PortraitHolders.SelectMany(copies => copies.Select(copy => copy.EntryId))] : [];
        var found = _overlaps is { } report && _groups is { } groups
            ? ModConflict.Of(report.Report, _rows.Values.ToDictionary(row => row.EntryId, row => row.Name), groups)
            : [];
        foreach (var row in _rows.Values)
        {
            row.Conflict = row.IsChosen ? found.GetValueOrDefault(row.EntryId) : null;
        }

        RefreshTabs();
        if (Query.Status == StatusFilter.Conflicts)
        {
            ShowRows();
        }
    }

    private void ShowOverlapping()
    {
        var next = _groups is not { } groups ? null
            : Query.Search.Trim().Length > 0 || Query.HasBarFilters ? groups.Where(id => _rows.GetValueOrDefault(id) is { } row && Query.Finds(row))
            : groups;
        if (next is null ? Overlapping is null : next.Matches(Overlapping))
        {
            return;
        }

        if (next is not null && Overlapping is { } now && now.Pairs.SequenceEqual(next.Pairs))
        {
            next = next with { Pairs = now.Pairs };
        }

        Overlapping = next;
    }

    [RelayCommand(CanExecute = nameof(CanDecide))]
    private Task ApproveAsync() => DecideAsync(TrustVerdict.Approved);

    [RelayCommand(CanExecute = nameof(CanKeepBlocked))]
    private Task KeepBlockedAsync() => DecideAsync(TrustVerdict.Rejected);

    private bool CanDecide() => Details is { CanApprove: true };

    private bool CanKeepBlocked() => Details is { Report: not null, Trust: not TrustState.Rejected };

    public void ReviewFile(Guid entryId, Sha256 package)
    {
        if (!IsPageOpen || SelectedRow?.EntryId != entryId)
        {
            Reveal(entryId);
        }

        if (IsPageOpen && SelectedRow is { } row && row.EntryId == entryId)
        {
            _reviewing = (entryId, package);
            ReviewedFile = null;
            Loading = LoadDetailsAsync(row);
        }
    }

    private void CloseReview()
    {
        _reviewing = null;
        ReviewedFile = null;
    }

    private void ShowMod()
    {
        var row = IsActive && IsPageOpen ? SelectedRow : null;
        if (row?.EntryId == _shown)
        {
            return;
        }

        _shown = row?.EntryId;
        if (row is null)
        {
            ModPage.Stop();
            Files.Show(null, null);
            return;
        }

        ModPage.Show(SeedOf(row));
        Files.Show(row.EntryId, ModPage.Item, ModPage.Detail?.Profile);
    }

    private ModPageSeed SeedOf(LibraryRow row) => new(EntryOf(row)?.Release?.Item)
    {
        Name = row.Name,
        Author = row.Author,
        Tag = row.Tag,
        HeroIcon = row.Hero is null ? null : row.HeroIcon,
        Cover = row.Thumbnail,
        Initials = row.Initials,
        IsSound = row.IsSound,
    };

    private void OnPageRead(ModProfile page)
    {
        if (_shown is { } shown && page.Item.Id == ModPage.Item)
        {
            Files.Show(shown, ModPage.Item, page);
        }
    }

    private void OnEntryFilesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EntryFilesViewModel.CheckOutcome) or nameof(EntryFilesViewModel.UpdateText))
        {
            OnPropertyChanged(nameof(PageUpdateText));
            OnPropertyChanged(nameof(CheckLine));
        }
    }

    [RelayCommand]
    private void ChooseInstallation() => _overlays.Open(new OnboardingRoute());

    [RelayCommand]
    private void ClearFilters()
    {
        Filters.Reset();
        Query = LibraryQuery.Default with { Sort = Filters.Sort.Value };
    }

    private void OnFiltersChanged() => Query = Query with
    {
        Heroes = [.. Filters.ChosenHeroes],
        Kinds = [.. Filters.ChosenCategories],
        Excludes = Filters.Match.Excludes,
        Nsfw = Filters.Nsfw,
        HideOutdated = Filters.HideOutdated,
        AddedSince = Filters.AddedSince,
        UpdatedSince = Filters.UpdatedSince,
        Sort = Filters.Sort.Value,
    };

    [RelayCommand(CanExecute = nameof(CanRunBulk))]
    private Task ActivateSelectionAsync() => RunAsync(BulkAction.Activate, Targets());

    [RelayCommand(CanExecute = nameof(CanRunBulk))]
    private Task DeactivateSelectionAsync() => RunAsync(BulkAction.Deactivate, Targets());

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void RemoveSelection() => Confirmation = new BulkConfirmation(BulkAction.Remove, Selected());

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private Task ConfirmAsync()
    {
        var confirmed = Confirmation!;
        Confirmation = null;
        return RunAsync(confirmed.Action, [.. confirmed.Targets.Select(row => (row.EntryId, row.Name))]);
    }

    [RelayCommand]
    private void CancelConfirmation() => Confirmation = null;

    [RelayCommand(CanExecute = nameof(CanRetry))]
    private Task RetryFailedAsync() =>
        RunAsync(Outcome!.Action, [.. Outcome.Failed.Select(item => (item.EntryId, item.Name))], retry: true);

    [RelayCommand]
    private void DismissOutcome() => Outcome = null;

    private bool CanRunBulk() => !IsBusy && Selection.Count >= 1;

    private bool CanRemove() => !IsBusy && Selection.Count >= 1;

    private bool CanConfirm() => !IsBusy && Confirmation is not null;

    private bool CanRetry() => !IsBusy && Outcome is { HasFailures: true };

    public void ToggleSelection(LibraryRow row)
    {
        var index = Rows.IndexOf(row);
        if (index < 0)
        {
            return;
        }

        _quiet = true;
        try
        {
            if (Selection.IsSelected(index))
            {
                Selection.Deselect(index);
            }
            else
            {
                Selection.Select(index);
            }

            Selection.AnchorIndex = index;
        }
        finally
        {
            _quiet = false;
        }

        OnSelectionChanged();
    }

    public void Reveal(Guid entryId)
    {
        if (IsSelecting)
        {
            LeaveSelecting();
        }

        ClearFilters();
        if (_rows.GetValueOrDefault(entryId) is { } row)
        {
            ShowPage(row);
        }
    }

    internal override object? Whereabouts => IsPageOpen ? SelectedRow?.EntryId : null;

    internal override void ReturnToPlace(object? place)
    {
        if (place is not Guid entryId || _rows.GetValueOrDefault(entryId) is not { } row)
        {
            IsPageOpen = false;
            return;
        }

        if (IsSelecting)
        {
            LeaveSelecting();
        }

        if (!Rows.Contains(row))
        {
            ClearFilters();
        }

        ShowPage(row);
    }

    internal override void ReturnToStart()
    {
        IsPageOpen = false;
        LeaveSelecting();
        Filters.Sort = Filters.SortOptions.First(option => option.Value == BarSort.Default);
        ClearFilters();
    }

    private void LeaveSelecting()
    {
        IsSelecting = false;
        Selection.Clear();
        Confirmation = null;
        OnSelectionChanged();
    }

    [RelayCommand]
    private void OpenPage(LibraryRow? row)
    {
        if (IsSelecting || (row ?? SelectedRow) is not { } target)
        {
            return;
        }

        _navigator.NavigateTo(new LibraryRoute(), target.EntryId);
    }

    private void ShowPage(LibraryRow row)
    {
        if (SelectedRow != row)
        {
            SelectedRow = row;
        }

        IsPageOpen = true;
    }

    [RelayCommand]
    private void ClosePage()
    {
        if (!_navigator.GoBackTo(new LibraryRoute(), null))
        {
            IsPageOpen = false;
        }
    }

    [RelayCommand]
    private void ToggleSelecting()
    {
        LeaveOverlaps();
        IsListView = false;
        IsSelecting = !IsSelecting;
        Selection.Clear();
        Confirmation = null;

        OnSelectionChanged();
    }

    [RelayCommand]
    private void SelectAllVisible() => Selection.SelectAll();

    [RelayCommand]
    private Task UpdateRowAsync(LibraryRow? row) => (row ?? SelectedRow) is { } target ? UpdateAsync([target.EntryId]) : Task.CompletedTask;

    [RelayCommand]
    private Task UpdateAllAsync() => UpdateAsync([.. _order.Select(id => _rows[id]).Where(row => row.Stage == UpdateStage.Available).Select(row => row.EntryId)]);

    private Task UpdateAsync(IReadOnlyList<Guid> entryIds)
    {
        Notice = null;
        return _updates.UpdateAsync(entryIds);
    }

    [RelayCommand]
    private void ForgetUpdates() => _updates.Forget();

    [RelayCommand]
    private void ResolveUpdate(LibraryRow? row)
    {
        if ((row ?? SelectedRow) is { } target)
        {
            _updates.OpenReview(target.EntryId);
        }
    }

    [RelayCommand]
    private void PickSets(LibraryRow? row)
    {
        OpenPage(row);
        if (IsPageOpen)
        {
            FilesRequested?.Invoke();
        }
    }

    [RelayCommand]
    private void SeeFiles() => FilesRequested?.Invoke();

    [RelayCommand]
    private void RemoveShown()
    {
        if (SelectedRow is { } row)
        {
            Confirmation = new BulkConfirmation(BulkAction.Remove, [row]);
        }
    }

    [ObservableProperty]
    public partial string? ForeignNotice { get; private set; }

    [RelayCommand]
    private void OpenForeignFiles() => _navigator.NavigateTo(new ToolsRoute());

    [RelayCommand]
    private void DismissForeignNotice()
    {
        _foreignDismissed = ForeignPaths(_state.Snapshot);
        ForeignNotice = null;
    }

    private static HashSet<string> ForeignPaths(AppSnapshot snapshot) =>
        snapshot.Observed is { } observed ? [.. ScanForeignContent.Execute(observed).Select(file => file.Path)] : [];

    internal void Show(AppSnapshot snapshot)
    {
        var foreign = ForeignPaths(snapshot);
        ForeignNotice = foreign.Count == 0 || foreign.SetEquals(_foreignDismissed) ? null
            : foreign.Count == 1 ? Strings.Library_ThereIs1FileIn
            : Localized.Format(Strings.Library_ThereAreFilesInFrogLocks, foreign.Count);
        var present = new HashSet<Guid>();
        var added = new List<(LibraryRow Row, InstalledRelease Release)>();
        foreach (var entry in snapshot.Entries)
        {
            present.Add(entry.Id);
            if (!_rows.TryGetValue(entry.Id, out var row))
            {
                row = new LibraryRow(entry.Id, entry.Name)
                {
                    Origin = entry.Release is null ? EntryOrigin.Local : EntryOrigin.GameBanana,
                    IsSound = entry.Release?.Item.Section == CatalogSection.Sound,
                };
                row.ChosenToggled += OnChosenToggled;
                row.PropertyChanged += OnRowChanged;
                _rows.Add(entry.Id, row);
                _ = ShowThumbnailAsync(row, entry.Release);
                if (entry.Release is { } release)
                {
                    _ = ShowPublicationAsync(row, release);
                    added.Add((row, release));
                }
            }

            row.Bytes = entry.Sets.Sum(set => set.Size);
            row.ChangedAt = entry.Release?.InstalledAt ?? entry.ImportedAt;
            var before = row.CannotChoose;
            row.Update(snapshot.Facts.GetValueOrDefault(entry.Id), snapshot.ObservedAt, snapshot.IsWriting);
            row.UpdateText = EntryFiles.BadgeOf(entry);
            if (row.CannotChoose == ChoiceBlock.ReviewRequired && (before != row.CannotChoose || row.ReviewReason is null))
            {
                _ = ShowReviewReasonAsync(row);
            }
        }

        if (added.Count > 0)
        {
            _tagging = Task.WhenAll(_tagging, ShowTagsAsync(added));
        }

        foreach (var gone in _rows.Keys.Where(id => !present.Contains(id)).ToList())
        {
            _rows[gone].ChosenToggled -= OnChosenToggled;
            _rows[gone].PropertyChanged -= OnRowChanged;
            _rows.Remove(gone);
        }

        _order = [.. snapshot.Entries.Select(entry => entry.Id)];
        _isRead |= !ReferenceEquals(snapshot, AppSnapshot.Empty);
        if (_rows.Count == 0)
        {
            IsSelecting = false;
            if (Query.IsFiltered)
            {
                ClearFilters();
            }
        }

        OfferFilters();
        ShowStages(snapshot);
        ShowRows();
        Conflicting = ShowConflictsAsync();
        OnPropertyChanged(nameof(CanReorder));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(CanArrange));
        OnPropertyChanged(nameof(NoModsText));
        OnPropertyChanged(nameof(ActivateInText));
        OnPropertyChanged(nameof(OrderText));
        if (SelectedRow is { } selected && _rows.ContainsKey(selected.EntryId))
        {
            EntryFiles.Show(selected.EntryId);
            Loading = LoadDetailsAsync(selected);
        }
        else if (IsPageOpen)
        {
            IsPageOpen = false;
        }

        _ = _updates.FinishAsync();
        if (IsActive)
        {
            _ = _updates.LookForChangesAsync(snapshot.Entries, _loads);
        }
    }

    private void ShowStages(AppSnapshot snapshot)
    {
        foreach (var entry in snapshot.Entries)
        {
            if (_rows.TryGetValue(entry.Id, out var row))
            {
                (row.Stage, row.UpdateFraction) = _updates.StageOf(entry, snapshot);
            }
        }

        OnPropertyChanged(nameof(UpdatableCount));
        OnPropertyChanged(nameof(CanUpdateAll));
        OnPropertyChanged(nameof(UpdateAllText));
        OnPropertyChanged(nameof(IsUpdating));
        OnPropertyChanged(nameof(UpdatingText));
        OnPropertyChanged(nameof(PageUpdateText));
        OnPropertyChanged(nameof(CheckLine));
        RefreshTabs();
    }

    private void RefreshTabs()
    {
        ShowOverlapping();
        var rows = _rows.Values.ToList();
        int CountOf(StatusFilter status) => status == StatusFilter.Conflicts ? Overlapping?.Count ?? 0 : Query.CountIn(status, rows);
        foreach (var optional in (StatusFilter[])[StatusFilter.Conflicts, StatusFilter.NeedsAttention])
        {
            var count = CountOf(optional);
            var shown = StatusTabs.FirstOrDefault(tab => tab.Value == optional);
            if (shown is null && (count > 0 || Query.Status == optional))
            {
                StatusTabs.Insert(optional == StatusFilter.Conflicts ? 3 : StatusTabs.Count, new(optional));
            }
            else if (shown is not null && count == 0 && Query.Status != optional)
            {
                StatusTabs.Remove(shown);
            }
        }

        foreach (var tab in StatusTabs)
        {
            tab.Count = CountOf(tab.Value);
        }
    }

    private async Task ShowReviewReasonAsync(LibraryRow row)
    {
        try
        {
            var reason = await Task.Run(() => _details.ReviewReasonOf(row.EntryId));
            if (_rows.GetValueOrDefault(row.EntryId) == row)
            {
                row.ReviewReason = reason;
            }
        }
#pragma warning disable CA1031
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
        }
    }

    private async Task ShowThumbnailAsync(LibraryRow row, InstalledRelease? release)
    {
        try
        {
            row.Thumbnail = await _images.ForAsync(release, CancellationToken.None) ?? row.Thumbnail;
        }
#pragma warning disable CA1031
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
        }
    }

    private async Task ShowPublicationAsync(LibraryRow row, InstalledRelease release)
    {
        LibraryPublication? publication;
        try
        {
            publication = await _images.PublicationAsync(release, CancellationToken.None);
        }
#pragma warning disable CA1031
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return;
        }

        if (publication is null || _rows.GetValueOrDefault(row.EntryId) != row)
        {
            return;
        }

        if (!_tagged.Contains(row.EntryId))
        {
            row.Hero = publication.Hero;
            row.HeroIcon = publication.HeroIcon;
            row.Kind = publication.Kind;
        }

        row.Author = publication.Item.Author;
        row.Published = publication.Item;
        OfferFilters();
        if (Query.HasBarFilters || Query.Search.Trim().Length > 0)
        {
            ShowRows();
        }
    }

    private void OfferFilters() => Filters.Offer(
        [.. _rows.Values.Where(row => row.Hero is not null).GroupBy(row => row.Hero!, StringComparer.Ordinal)
            .Select(group => new FilterChoice(group.Key, group.Key, group.Select(row => row.HeroIcon).OfType<Uri>().FirstOrDefault()))],
        [.. _rows.Values.Select(row => row.KindKey).OfType<string>().Distinct(StringComparer.Ordinal).Select(key => new FilterChoice(key, LibraryQuery.KindText(key)))]);

    private async Task ShowTagsAsync(IReadOnlyList<(LibraryRow Row, InstalledRelease Release)> rows)
    {
        try
        {
            await foreach (var found in _images.TagsAsync([.. rows.Select(pair => pair.Release.Item)], CancellationToken.None))
            {
                ShowTags(rows, found);
            }
        }
#pragma warning disable CA1031
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
        }
    }

    private void ShowTags(IReadOnlyList<(LibraryRow Row, InstalledRelease Release)> rows, IReadOnlyDictionary<ProviderItemId, CatalogTag> found)
    {
        foreach (var (row, release) in rows)
        {
            if (found.TryGetValue(release.Item, out var tag) && _rows.GetValueOrDefault(row.EntryId) == row)
            {
                _tagged.Add(row.EntryId);
                row.Hero = tag.Hero;
                row.HeroIcon = tag.HeroIcon ?? row.HeroIcon;
                row.Kind = tag.Kind;
            }
        }

        OfferFilters();
        if (Query.HasBarFilters)
        {
            ShowRows();
        }
    }

    partial void OnQueryChanged(LibraryQuery value)
    {
        if (value.Status == StatusFilter.Conflicts && IsSelecting)
        {
            LeaveSelecting();
        }

        OnPropertyChanged(nameof(CanReorder));
        OnPropertyChanged(nameof(ReorderHint));
        Announcement = null;
        _frozen = null;
        RefreshTabs();
        ShowRows();
    }

    partial void OnIsPageOpenChanged(bool value)
    {
        if (!value)
        {
            ShowRows();
        }

        ShowMod();
        if (!value)
        {
            ModPage.Show(null);
        }

        if (!value && _reviewing is not null)
        {
            CloseReview();
            Loading = LoadDetailsAsync(SelectedRow);
        }
    }

    partial void OnSelectedRowChanged(LibraryRow? value)
    {
        EntryFiles.Show(value?.EntryId);
        if (!_quiet)
        {
            ShowMod();
            if (_reviewing?.Entry != value?.EntryId)
            {
                CloseReview();
            }
        }

        Loading = LoadDetailsAsync(value);
        if (_syncing)
        {
            return;
        }

        _quiet = true;
        try
        {
            var index = value is null ? -1 : Rows.IndexOf(value);
            if (index < 0)
            {
                Selection.Clear();
            }
            else
            {
                Selection.SelectedIndex = index;
                Selection.AnchorIndex = index;
            }
        }
        finally
        {
            _quiet = false;
        }

        OnSelectionChanged();
    }

    private IReadOnlyList<LibraryRow> Selected() => [.. Selection.SelectedItems.OfType<LibraryRow>()];

    private IReadOnlyList<(Guid EntryId, string Name)> Targets() => [.. Selected().Select(row => (row.EntryId, row.Name))];

    private async Task RunAsync(BulkAction action, IReadOnlyList<(Guid EntryId, string Name)> targets, bool retry = false)
    {
        IsBusy = true;
        Notice = null;
        try
        {
            var (ranks, unread) = action == BulkAction.Activate ? await RanksAsync() : default;
            var failures = new Dictionary<Guid, string?>(targets.Count);
            foreach (var target in targets)
            {
                failures[target.EntryId] = unread ?? await FailureOfAsync(action, target.EntryId, ranks?.Activate(target.EntryId));
            }

            var results = targets.Select(target => new BulkItemResult(target.EntryId, target.Name, failures[target.EntryId])).ToList();
            Outcome = retry && Outcome is { } previous ? previous.Merge(results) : new BulkOutcome(action, results);
            if (action != BulkAction.Approve && results.Any(item => item.Succeeded))
            {
                await _apply.RequestAsync();
            }
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            NotAppliedLog(_logger, exception);
            Notice = Strings.Library_SavedNotApplied;
        }
        finally
        {
            IsBusy = false;
            _state.Refresh();
        }
    }

    private async Task<(LoadRanks? Ranks, string? Unread)> RanksAsync()
    {
        try
        {
            return (await _ranks.ExecuteAsync(CancellationToken.None), null);
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            return (null, ReasonOf(exception));
        }
    }

    private async Task<string?> FailureOfAsync(BulkAction action, Guid entryId, ActivateEntry? activate)
    {
        var cancellationToken = CancellationToken.None;
        try
        {
            switch (action)
            {
                case BulkAction.Activate:
                    await _edit.ExecuteAsync(activate ?? new ActivateEntry(entryId), cancellationToken);
                    return null;
                case BulkAction.Deactivate:
                    await _edit.ExecuteAsync(new DeactivateEntry(entryId), cancellationToken);
                    return null;
                case BulkAction.Approve:
                    return await ApproveEntryAsync(entryId, cancellationToken);
                default:
                    await _remove.ExecuteAsync(entryId, cancellationToken);
                    return null;
            }
        }
        catch (InvalidOperationException exception)
        {
            return FailureTexts.Of(exception);
        }
#pragma warning disable CA1031
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return Localized.Format(Strings.Library_CouldNotCompleteNothingChanged, FailureTexts.Of(exception));
        }
    }

    private async Task<string?> ApproveEntryAsync(Guid entryId, CancellationToken cancellationToken)
    {
        var details = await Task.Run(() => _details.Read(entryId), cancellationToken);
        if (details is null)
        {
            return Strings.Library_ItIsNoLongerIn;
        }

        if (details.Trust == TrustState.Approved)
        {
            return null;
        }

        if (details.Report is not { } report)
        {
            return Strings.Library_ThereIsNoReportFromThe;
        }

        await _details.DecideAsync(report, TrustVerdict.Approved, cancellationToken);
        return null;
    }

    private async Task DecideAsync(TrustVerdict verdict)
    {
        if (Details is not { Report: { } report } details || SelectedRow is not { } row || row.EntryId != details.EntryId)
        {
            return;
        }

        var loads = _loads;
        try
        {
            await _details.DecideAsync(report, verdict, loads);
            Notice = null;
            if (_reviewing?.Package == report.Artifact)
            {
                CloseReview();
            }
        }
        catch (OperationCanceledException) when (loads.IsCancellationRequested)
        {
            return;
        }
        catch (FailureException exception)
        {
            Notice = FailureTexts.Of(exception);
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            Notice = Localized.Format(Strings.Library_DecisionNotChanged, ReasonOf(exception));
        }

        _state.Refresh();
        if (SelectedRow == row)
        {
            Loading = LoadDetailsAsync(row);
        }
    }

    private void OnChosenToggled(LibraryRow row, bool chosen) => Toggling = SwitchAsync(row, chosen);

    private async Task SwitchAsync(LibraryRow row, bool chosen)
    {
        var result = await _switch.ExecuteAsync(row.EntryId, chosen);
        Notice = result.Notice;
        if (!result.IsSaved)
        {
            row.Revert(!chosen);
        }
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.Snapshot))
        {
            Show(_state.Snapshot);
        }
    }

    private void OnInstallationChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(ReadOnlyReason));
        OnPropertyChanged(nameof(CanReorder));
    }

    private void OnIsolationChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(ImportReason));
        OnPropertyChanged(nameof(ImportNextStep));
        OnPropertyChanged(nameof(CanImport));
        AddLocalFileCommand.NotifyCanExecuteChanged();
        ImportDroppedCommand.NotifyCanExecuteChanged();

        if (e.PropertyName == nameof(IsolationState.IsAvailable) && _isolation.IsAvailable)
        {
            foreach (var entry in _state.Snapshot.Entries.Where(entry => entry.Release is not null))
            {
                if (_rows.TryGetValue(entry.Id, out var row))
                {
                    _ = ShowThumbnailAsync(row, entry.Release);
                }
            }
        }
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LibraryRow.IsChosen) or nameof(LibraryRow.HasUpdate) or nameof(LibraryRow.CannotChoose) or nameof(LibraryRow.Status))
        {
            RefreshTabs();
        }

        if (e.PropertyName == nameof(LibraryRow.Kind) && sender is LibraryRow { IsChosen: true } changed && _portraitHolders.Contains(changed.EntryId))
        {
            ShowOverlaps();
        }

        if (sender == SelectedRow && e.PropertyName is nameof(LibraryRow.ReviewReason) or nameof(LibraryRow.Stage) or nameof(LibraryRow.CannotChoose) or nameof(LibraryRow.IsChosen))
        {
            OnPropertyChanged(nameof(ReviewExplanation));
            OnPropertyChanged(nameof(ReviewSpoken));
            OnPropertyChanged(nameof(PageUpdateText));
            OnPropertyChanged(nameof(CheckLine));
        }

        if (sender is LibraryRow row && row.EntryId == _shown
            && e.PropertyName is nameof(LibraryRow.Thumbnail) or nameof(LibraryRow.Hero) or nameof(LibraryRow.HeroIcon) or nameof(LibraryRow.Kind) or nameof(LibraryRow.Author))
        {
            ModPage.Show(SeedOf(row));
        }
    }

    private void ShowRows()
    {
        _frozen ??= _rows.Values.ToDictionary(row => row.EntryId, row => (row.IsChosen, row.ChosenAt));
        var visible = Query.Apply(_order.Select(id => _rows[id]), _frozen, sortsNow: IsListView, open: IsPageOpen ? SelectedRow : null);
        for (var i = 0; i < visible.Count; i++)
        {
            visible[i].Position = i + 1;
            visible[i].Total = visible.Count;
        }

        ShowPlaces(visible);
        if (visible.SequenceEqual(Rows))
        {
            return;
        }

        var kept = Selected().ToHashSet();
        var current = SelectedRow;
        _quiet = true;
        try
        {
            Rows.ReplaceAll(visible);
            if (kept.Count > 0)
            {
                using var update = Selection.BatchUpdate();
                for (var i = 0; i < visible.Count; i++)
                {
                    if (kept.Contains(visible[i]))
                    {
                        Selection.Select(i);
                    }
                }

                if (current is not null && kept.Contains(current))
                {
                    Selection.AnchorIndex = visible.IndexOf(current);
                }
            }
        }
        finally
        {
            _quiet = false;
        }

        OnSelectionChanged();
        if (IsListView && current is not null && SelectedRow is null && visible.Contains(current))
        {
            SelectedRow = current;
        }

        ShowMod();
    }

    private void ShowPlaces(IReadOnlyList<LibraryRow> visible)
    {
        var global = GlobalCount;
        var reorder = CanReorder;
        foreach (var row in _rows.Values)
        {
            row.LoadNumber = row.ChosenAt is { } at ? (at.Layer == Layer.Global ? 0 : global) + at.Position + 1 : null;
            row.CanReorder = false;
            row.CanGoUp = false;
            row.CanGoDown = false;
            row.StartsDeactivated = false;
        }

        if (Query.Sort == BarSort.Default && visible.Any(row => row.ChosenAt is not null) && visible.FirstOrDefault(row => row.ChosenAt is null) is { } off)
        {
            off.StartsDeactivated = true;
        }

        OnPropertyChanged(nameof(Figures));
        LibraryRow? previous = null;
        foreach (var row in visible.Where(row => reorder && row.ChosenAt is not null))
        {
            row.CanReorder = true;
            if (previous is not null)
            {
                row.CanGoUp = true;
                previous.CanGoDown = true;
            }

            previous = row;
        }
    }

    private void OnSelectionChanged()
    {
        if (_quiet)
        {
            return;
        }

        var anchor = Selection.AnchorIndex;
        var current = Selection.Count == 0 ? null
            : anchor >= 0 && anchor < Rows.Count && Selection.IsSelected(anchor) ? Rows[anchor]
            : SelectedRow is { } kept && Selection.SelectedItems.Contains(kept) ? kept
            : Selection.SelectedItem;
        var wasSyncing = _syncing;
        _syncing = true;
        try
        {
            SelectedRow = current;
        }
        finally
        {
            _syncing = wasSyncing;
        }

        OnPropertyChanged(nameof(SelectionCount));
        OnPropertyChanged(nameof(ShowsBulkBar));
        OnPropertyChanged(nameof(SelectionCountText));
        OnPropertyChanged(nameof(TextBeforeCount));
        OnPropertyChanged(nameof(TextAfterCount));
        OnPropertyChanged(nameof(CanSelectMore));
        OnPropertyChanged(nameof(SelectVisibleText));
        ActivateSelectionCommand.NotifyCanExecuteChanged();
        DeactivateSelectionCommand.NotifyCanExecuteChanged();
        RemoveSelectionCommand.NotifyCanExecuteChanged();
    }

    private async Task LoadDetailsAsync(LibraryRow? row)
    {
        var request = ++_detailsRequest;
        var reviewing = _reviewing?.Package;
        (Guid Entry, Guid? Profile, bool Chosen, Sha256? Reviewing)? context = row is null ? null : (row.EntryId, _state.Snapshot.Chosen?.Id, row.IsChosen, reviewing);
        if (_detailsContext != context)
        {
            _detailsContext = context;
            Details = null;
        }

        if (row is null)
        {
            return;
        }

        var activate = row.IsChosen ? null : (await _ranks.ExecuteAsync(_loads)).Activate(row.EntryId);
        var (details, file, reason) = await Task.Run(() => (_details.Read(row.EntryId, activate, reviewing),
            reviewing is null ? null : Files.NameOf(row.EntryId, reviewing), reviewing is null ? null : _details.ReviewReasonOf(row.EntryId, reviewing)), _loads);
        if (request != _detailsRequest || SelectedRow != row || _loads.IsCancellationRequested)
        {
            return;
        }

        if (reviewing is not null && details is null)
        {
            CloseReview();
            await LoadDetailsAsync(row);
            return;
        }

        _reviewReason = reason;
        Details = details;
        ReviewedFile = file;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo guardar un cambio de Mis mods")]
    private static partial void NotSavedLog(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "El orden quedó guardado, pero no se pudo pedir que se aplique")]
    private static partial void NotAppliedLog(ILogger logger, Exception exception);
}
