using System.ComponentModel;
using System.Globalization;
using Avalonia.Controls.Selection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Deployment;
using FrogLock.Core.Deployment.ForeignContent;
using FrogLock.Core.Inspection;
using FrogLock.Core.Library;
using FrogLock.Core.Operations;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.FilePicker;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Library;

public enum DetailsTab
{
    Summary,
    Files,
    Inspection,
    Overlaps,
    History,
}

public sealed record TabOption(DetailsTab Value, string Text);

public sealed partial class LibraryViewModel : ScreenViewModel
{
    private readonly IsolationState _isolation;
    private readonly AppState _state;
    private readonly InstallationState _installations;
    private readonly EditDraft _edit;
    private readonly ApplyChosen _apply;
    private readonly LibraryImages _images;
    private readonly LibraryDetails _details;
    private readonly RemoveEntry _remove;
    private readonly OperationQueue _operations;
    private readonly Overlays _overlays;
    private readonly INavigator _navigator;
    private readonly Dictionary<Guid, LibraryRow> _rows = [];
    private IReadOnlySet<string> _foreignDismissed = new HashSet<string>();
    private readonly Action _offersChanged;
    private List<Guid> _order = [];
    private CancellationToken _loads;

    private int _detailsRequest;
    private (Guid Entry, Guid? Profile, bool Chosen)? _detailsContext;

    private bool _quiet;

    private bool _syncing;

    public LibraryViewModel(IsolationState isolation, AppState state, InstallationState installations, EditDraft edit, LibraryDetails details,
        RemoveEntry remove, OperationQueue operations, Overlays overlays, EntryFilesViewModel entryFiles, OverlapState overlapIndex, INavigator navigator,
        ApplyChosen apply, LibraryImages images)
    {
        _apply = apply;
        _images = images;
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
        _offersChanged = () => Show(_state.Snapshot);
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
        };
        overlapIndex.Changed += () =>
        {
            if (SelectedRow is { } row)
            {
                Loading = LoadDetailsAsync(row);
            }
        };
    }

    public EntryFilesViewModel EntryFiles { get; }

    public ReplaceableCollection<LibraryRow> Rows { get; } = [];

    public SelectionModel<LibraryRow> Selection { get; }

    public static IReadOnlyList<StatusChoice> StatusOptions => LibraryQuery.StatusOptions;

    public static IReadOnlyList<OriginChoice> OriginOptions => LibraryQuery.OriginOptions;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedHero), nameof(HasHeroes))]
    public partial IReadOnlyList<HeroChoice> HeroOptions { get; private set; } = [new(null, Strings.Common_All)];

    public bool HasHeroes => HeroOptions.Count > 1;

    public HeroChoice SelectedHero
    {
        get => HeroOptions.FirstOrDefault(option => option.Value == Query.Hero) ?? HeroOptions[0];
        set
        {
            if (value is not null)
            {
                Query = Query with { Hero = value.Value };
            }
        }
    }

    public static IReadOnlyList<TabOption> Tabs =>
    [
        new(DetailsTab.Summary, Strings.Library_Summary),
        new(DetailsTab.Files, Strings.Common_Files3),
        new(DetailsTab.Inspection, Strings.Library_Inspection),
        new(DetailsTab.Overlaps, Strings.Common_Overlaps),
        new(DetailsTab.History, Strings.Common_History),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Search), nameof(SelectedStatus), nameof(SelectedHero), nameof(SelectedOrigin), nameof(Chips), nameof(HasChips))]
    [NotifyPropertyChangedFor(nameof(ChosenHeader), nameof(NameHeader), nameof(StatusHeader), nameof(SizeHeader))]
    public partial LibraryQuery Query { get; set; } = LibraryQuery.Default;

    public string Search
    {
        get => Query.Search;
        set => Query = Query with { Search = value ?? "" };
    }

    public StatusChoice SelectedStatus
    {
        get => StatusOptions.First(option => option.Value == Query.Status);
        set
        {
            if (value is not null)
            {
                Query = Query with { Status = value.Value };
            }
        }
    }

    public OriginChoice SelectedOrigin
    {
        get => OriginOptions.First(option => option.Value == Query.Origin);
        set
        {
            if (value is not null)
            {
                Query = Query with { Origin = value.Value };
            }
        }
    }

    public IReadOnlyList<FilterChip> Chips => Query.Chips;

    public bool HasChips => Query.IsFiltered;

    public ColumnHeader ChosenHeader => Query.HeaderOf(SortColumn.Chosen, Strings.Library_Activated);

    public ColumnHeader NameHeader => Query.HeaderOf(SortColumn.Name, Strings.Common_Name);

    public ColumnHeader StatusHeader => Query.HeaderOf(SortColumn.Status, Strings.Common_Status);

    public ColumnHeader SizeHeader => Query.HeaderOf(SortColumn.Size, Strings.Common_Size);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(OrderText))]
    public partial LibraryRow? SelectedRow { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSummaryTab), nameof(IsFilesTab), nameof(IsInspectionTab), nameof(IsOverlapsTab), nameof(IsHistoryTab))]
    public partial TabOption SelectedTab { get; set; } = Tabs[0];

    public bool IsSummaryTab => SelectedTab.Value == DetailsTab.Summary;

    public bool IsFilesTab => SelectedTab.Value == DetailsTab.Files;

    public bool IsInspectionTab => SelectedTab.Value == DetailsTab.Inspection;

    public bool IsOverlapsTab => SelectedTab.Value == DetailsTab.Overlaps;

    public bool IsHistoryTab => SelectedTab.Value == DetailsTab.History;

    public double? DetailsWidth { get; set; }

    public string? OrderText => SelectedRow?.ChosenAt is { } at
        ? Localized.Format(Strings.Library_PositionOf, at.Position + 1, _rows.Values.Count(row => row.ChosenAt?.Layer == at.Layer), (at.Layer == Layer.Global ? Strings.Common_InGlobal : Strings.Common_InTheProfile))
        : null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApproveCommand), nameof(KeepBlockedCommand))]
    public partial EntryDetails? Details { get; private set; }

    [ObservableProperty]
    public partial string? Notice { get; private set; }

    public bool HasSelection => SelectedRow is not null;

    public int SelectionCount => Selection.Count;

    public bool HasBulkSelection => Selection.Count >= 2;

    public bool ShowsBulkBar => HasBulkSelection && Confirmation is null;

    public string SelectionScope
    {
        get
        {
            var count = Selection.Count;
            if (count > 0 && count == Rows.Count)
            {
                return Query.IsFiltered
                    ? Localized.Format(Strings.Library_AllResultsSelected, count)
                    : Localized.Format(Strings.Library_AllLibraryModsSelected, count);
            }

            return count == 1 ? Strings.Library_1VisibleSelected : Localized.Format(Strings.Library_VisibleSelected, count);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsBulkBar))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial BulkConfirmation? Confirmation { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RetryFailedCommand))]
    public partial BulkOutcome? Outcome { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ActivateSelectionCommand), nameof(DeactivateSelectionCommand), nameof(ApproveSelectionCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveSelectionCommand), nameof(ConfirmCommand), nameof(RetryFailedCommand))]
    public partial bool IsBusy { get; private set; }

    public bool IsEmpty => _rows.Count == 0 && Rows.Count == 0;

    public bool IsFilteredEmpty => !IsEmpty && Rows.Count == 0;

    public string Totals => string.Create(CultureInfo.InvariantCulture,
        $"{_rows.Count} {(_rows.Count == 1 ? Strings.Common_Mod : Strings.Common_Mods)} · {ChosenCount} {(ChosenCount == 1 ? Strings.Library_Chosen3 : Strings.Library_Chosen)}");

    public Func<CancellationToken, Task<IReadOnlyList<string>>>? PickFiles { get; set; }

    public string? ImportReason => _isolation.ImportBlockedReason;

    public string? ImportNextStep => _isolation.IsUnavailable ? Strings.Library_PressCheckNowInThe : null;

    public bool CanImport => ImportReason is null;

    public string? ReadOnlyReason => _installations.IsLoaded && _installations.Selected is null
        ? Strings.Library_WithoutAnInstallationTheLibraryIs
        : null;

    internal Task Loading { get; private set; } = Task.CompletedTask;

    private int ChosenCount => _rows.Values.Count(row => row.IsChosen);

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        _isolation.PropertyChanged += OnIsolationChanged;
        _state.PropertyChanged += OnStateChanged;
        _installations.PropertyChanged += OnInstallationChanged;
        EntryFiles.OffersChanged += _offersChanged;
        OnIsolationChanged(this, new PropertyChangedEventArgs(null));
        Show(_state.Snapshot);
        _state.Refresh();
    }

    protected override void OnDeactivated()
    {
        _isolation.PropertyChanged -= OnIsolationChanged;
        _state.PropertyChanged -= OnStateChanged;
        _installations.PropertyChanged -= OnInstallationChanged;
        EntryFiles.OffersChanged -= _offersChanged;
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

    internal static IReadOnlyList<string> ModExtensions { get; } = [".zip", ".7z", ".vpk"];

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
    private void OpenOrder()
    {
        _navigator.NavigateTo(new OrderRoute());
        if (SelectedRow is { ChosenAt: not null } row && _navigator.Current is Order.OrderViewModel order)
        {
            order.Reveal(row.EntryId);
        }
    }

    [RelayCommand(CanExecute = nameof(CanDecide))]
    private Task ApproveAsync() => DecideAsync(TrustVerdict.Approved);

    [RelayCommand(CanExecute = nameof(CanKeepBlocked))]
    private Task KeepBlockedAsync() => DecideAsync(TrustVerdict.Rejected);

    private bool CanDecide() => Details is { CanApprove: true };

    private bool CanKeepBlocked() => Details is { Report: not null, Trust: not TrustState.Rejected };

    [RelayCommand]
    private void ManageFiles()
    {
        if (SelectedRow is { } row)
        {
            _overlays.Open(new FilePickerRoute(_state.Snapshot.Entries.FirstOrDefault(entry => entry.Id == row.EntryId)?.Release?.Item, row.EntryId));
        }
    }

    [RelayCommand]
    private void ChooseInstallation() => _overlays.Open(new OnboardingRoute());

    [RelayCommand]
    private void ClearFilters() => Query = Query.WithoutFilters();

    [RelayCommand]
    private void RemoveChip(FilterChip chip) => Query = Query.Without(chip.Kind);

    [RelayCommand]
    private void SortBy(SortColumn column) => Query = Query.SortedBy(column);

    [RelayCommand(CanExecute = nameof(CanRunBulk))]
    private Task ActivateSelectionAsync() => RunAsync(BulkAction.Activate, Targets());

    [RelayCommand(CanExecute = nameof(CanRunBulk))]
    private Task DeactivateSelectionAsync() => RunAsync(BulkAction.Deactivate, Targets());

    [RelayCommand(CanExecute = nameof(CanRunBulk))]
    private void ApproveSelection() => Confirmation = new BulkConfirmation(BulkAction.Approve, Selected());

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

    private bool CanRunBulk() => !IsBusy && Selection.Count >= 2;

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
        ClearFilters();
        SelectedRow = _rows.GetValueOrDefault(entryId);
        SelectedTab = Tabs.Single(tab => tab.Value == DetailsTab.Inspection);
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
        foreach (var entry in snapshot.Entries)
        {
            present.Add(entry.Id);
            if (!_rows.TryGetValue(entry.Id, out var row))
            {
                row = new LibraryRow(entry.Id, entry.Name, entry.Sets.Sum(set => set.Size))
                {
                    Origin = entry.Release is null ? EntryOrigin.Local : EntryOrigin.GameBanana,
                };
                row.ChosenToggled += OnChosenToggled;
                row.PropertyChanged += OnRowChanged;
                _rows.Add(entry.Id, row);
                _ = ShowThumbnailAsync(row, entry.Release);
                if (entry.Release is { } release)
                {
                    _ = ShowHeroAsync(row, release);
                }
            }

            row.Update(snapshot.Facts.GetValueOrDefault(entry.Id), snapshot.ObservedAt);
            row.UpdateText = EntryFiles.BadgeOf(entry);
        }

        foreach (var gone in _rows.Keys.Where(id => !present.Contains(id)).ToList())
        {
            _rows[gone].ChosenToggled -= OnChosenToggled;
            _rows[gone].PropertyChanged -= OnRowChanged;
            _rows.Remove(gone);
        }

        _order = [.. snapshot.Entries.Select(entry => entry.Id)];
        RefreshHeroOptions();
        ShowRows();
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(Totals));
        OnPropertyChanged(nameof(OrderText));
        if (SelectedRow is { } selected && _rows.ContainsKey(selected.EntryId))
        {
            EntryFiles.Show(selected.EntryId);
            Loading = LoadDetailsAsync(selected);
        }
    }

    private async Task ShowThumbnailAsync(LibraryRow row, InstalledRelease? release)
    {
        try
        {
            row.Thumbnail = await _images.ForAsync(release, CancellationToken.None);
        }
#pragma warning disable CA1031
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
            row.Thumbnail = null;
        }
    }

    private async Task ShowHeroAsync(LibraryRow row, InstalledRelease release)
    {
        string? hero;
        try
        {
            hero = await _images.HeroAsync(release, CancellationToken.None);
        }
#pragma warning disable CA1031
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return;
        }

        if (hero is null || _rows.GetValueOrDefault(row.EntryId) != row)
        {
            return;
        }

        row.Hero = hero;
        RefreshHeroOptions();
        if (Query.Hero == hero)
        {
            ShowRows();
        }
    }

    private void RefreshHeroOptions()
    {
        var heroes = _rows.Values.Select(row => row.Hero).Append(Query.Hero).OfType<string>().Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Create(CultureInfo.CurrentCulture, ignoreCase: true));
        List<HeroChoice> options = [new(null, Strings.Common_All), .. heroes.Select(hero => new HeroChoice(hero, hero))];
        if (!options.SequenceEqual(HeroOptions))
        {
            HeroOptions = options;
        }
    }

    partial void OnQueryChanged(LibraryQuery value)
    {
        RefreshHeroOptions();
        ShowRows();
    }

    partial void OnSelectedRowChanged(LibraryRow? value)
    {
        EntryFiles.Show(value?.EntryId);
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
        try
        {
            var results = new List<BulkItemResult>(targets.Count);
            foreach (var (entryId, name) in targets)
            {
                results.Add(new BulkItemResult(entryId, name, await FailureOfAsync(action, entryId)));
            }

            Outcome = retry && Outcome is { } previous ? previous.Merge(results) : new BulkOutcome(action, results);
            if (action != BulkAction.Approve)
            {
                await _apply.RequestAsync();
            }
        }
        finally
        {
            IsBusy = false;
            _state.Refresh();
        }
    }

    private async Task<string?> FailureOfAsync(BulkAction action, Guid entryId)
    {
        var cancellationToken = CancellationToken.None;
        try
        {
            switch (action)
            {
                case BulkAction.Activate:
                    await _edit.ExecuteAsync(new ActivateEntry(entryId), cancellationToken);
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

        try
        {
            await _details.DecideAsync(report, verdict, _loads);
            Notice = null;
        }
        catch (InvalidOperationException exception)
        {
            Notice = FailureTexts.Of(exception);
        }

        _state.Refresh();
        if (SelectedRow == row)
        {
            Loading = LoadDetailsAsync(row);
        }
    }

    private async void OnChosenToggled(LibraryRow row, bool chosen)
    {
        if (!await RunOrderAsync(chosen ? new ActivateEntry(row.EntryId) : new DeactivateEntry(row.EntryId)))
        {
            row.Revert(!chosen);
        }
    }

    private async Task<bool> RunOrderAsync(DraftOrder order)
    {
        try
        {
            await _edit.ExecuteAsync(order, _loads);
            Notice = null;
            await _apply.RequestAsync();
            return true;
        }
        catch (EntryNotChoosableException exception)
        {
            Notice = FailureTexts.Of(exception);
            return false;
        }
        catch (InvalidOperationException exception)
        {
            Notice = Localized.Format(Strings.Library_YourSelectionWasNotChanged, FailureTexts.Of(exception));
            return false;
        }
        finally
        {
            _state.Refresh();
        }
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.Snapshot))
        {
            Show(_state.Snapshot);
        }
    }

    private void OnInstallationChanged(object? sender, PropertyChangedEventArgs e) => OnPropertyChanged(nameof(ReadOnlyReason));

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
        if (e.PropertyName == nameof(LibraryRow.HasUpdate) && Query.Status == StatusFilter.HasUpdate)
        {
            ShowRows();
        }
    }

    private void ShowRows()
    {
        var visible = Query.Apply(_order.Select(id => _rows[id]));
        for (var i = 0; i < visible.Count; i++)
        {
            visible[i].Position = i + 1;
            visible[i].Total = visible.Count;
        }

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
        OnPropertyChanged(nameof(HasBulkSelection));
        OnPropertyChanged(nameof(ShowsBulkBar));
        OnPropertyChanged(nameof(SelectionScope));
        ActivateSelectionCommand.NotifyCanExecuteChanged();
        DeactivateSelectionCommand.NotifyCanExecuteChanged();
        ApproveSelectionCommand.NotifyCanExecuteChanged();
        RemoveSelectionCommand.NotifyCanExecuteChanged();
    }

    private async Task LoadDetailsAsync(LibraryRow? row)
    {
        var request = ++_detailsRequest;
        (Guid Entry, Guid? Profile, bool Chosen)? context = row is null ? null : (row.EntryId, _state.Snapshot.Chosen?.Id, row.IsChosen);
        if (_detailsContext != context)
        {
            _detailsContext = context;
            Details = null;
        }

        if (row is null)
        {
            return;
        }

        var details = await Task.Run(() => _details.Read(row.EntryId), _loads);
        if (request == _detailsRequest && SelectedRow == row && !_loads.IsCancellationRequested)
        {
            Details = details;
        }
    }
}
