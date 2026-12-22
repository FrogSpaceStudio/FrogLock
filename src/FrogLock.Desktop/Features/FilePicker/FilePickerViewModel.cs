using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment;
using FrogLock.Core.Downloads;
using FrogLock.Core.Inspection;
using FrogLock.Core.Library;
using FrogLock.Core.Library.Overlaps;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.FilePicker;

public sealed partial class FilePickerViewModel(
    FilePickerRoute route,
    GetModDetail detail,
    ILibraryStore library,
    IDownloadStore downloads,
    IInspectionStore inspections,
    IPackageWorker worker,
    IRangeDownloader transfers,
    InstallFromProvider install,
    SelectVariants select,
    EditDraft edit,
    ApplyChosen apply,
    ComputeOverlaps overlaps,
    AppState state,
    Overlays overlays) : ScreenViewModel
{
    private ModRelease? _release;
    private string _itemName = "";
    private LibraryEntry? _entry;

    private Placement? _chosenAt;

    private long _available = long.MaxValue;

    public ObservableCollection<PickerRow> Rows { get; } = [];

    public ObservableCollection<PickerRow> Order { get; } = [];

    [ObservableProperty]
    public partial PickerRow? SelectedRow { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand), nameof(MoveDownCommand))]
    public partial PickerRow? SelectedOrder { get; set; }

    [ObservableProperty]
    public partial string Title { get; private set; } = Strings.FilePicker_ChooseFiles;

    [ObservableProperty]
    public partial string Heading { get; private set; } = Strings.FilePicker_ChooseFiles;

    [ObservableProperty]
    public partial bool HasItemName { get; private set; }

    [ObservableProperty]
    public partial string? Footnote { get; private set; }

    [ObservableProperty]
    public partial bool DatesDiffer { get; private set; }

    [ObservableProperty]
    public partial bool ShowsStates { get; private set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; } = true;

    [ObservableProperty]
    public partial string? Notice { get; private set; }

    [ObservableProperty]
    public partial string? Failure { get; private set; }

    [ObservableProperty]
    public partial string? Overlap { get; private set; }

    public string Intro => _entry is null
        ? Strings.FilePicker_MarkTheFilesYouWant
        : Strings.FilePicker_MarkTheVPKSetYou;

    public bool ShowsOrder => Order.Count > 1;

    public string OrderListName => Localized.Format(Strings.FilePicker_OrderListName, Order.Count);

    public string PrimaryText
    {
        get
        {
            var queued = Queued.Count;
            var files = queued == 1 ? Strings.Common_1File : Localized.Format(Strings.Common_Files, queued);
            return (SelectionChanged || Deactivating, queued) switch
            {
                (true, > 0) => Localized.Format(Strings.FilePicker_SaveAndDownload, files),
                (false, > 0) => Localized.Format(Strings.FilePicker_DownloadFiles, files),
                _ when Deactivating => Strings.FilePicker_Deactivate,
                _ when _entry is null => Strings.FilePicker_Download,
                _ => Strings.FilePicker_SaveSelection,
            };
        }
    }

    public string Tally
    {
        get
        {
            if (Queued is { Count: > 0 } queued)
            {
                var size = Formats.Size(queued.Sum(file => file.Size));
                var offered = Downloadable.Count;
                return offered == 1
                    ? Localized.Format(Strings.FilePicker_TallyOneFile, size)
                    : Localized.Format(Strings.FilePicker_TallyFiles, queued.Count, offered, size);
            }

            return Order.Count switch
            {
                0 => Strings.FilePicker_NothingMarked,
                1 => Strings.FilePicker_TallyOneSet,
                var sets => Localized.Format(Strings.FilePicker_TallySets, sets),
            };
        }
    }

    public bool ShowsMarkAll => Downloadable.Count > 1;

    public bool? AllFilesMarked => Downloadable switch
    {
        [] => false,
        var files when files.All(row => row.IsChecked) => true,
        var files when files.Any(row => row.IsChecked) => null,
        _ => false,
    };

    public string NameHeader => Rows.Any(row => row.IsSet) ? Strings.FilePicker_FileVPKSet : Strings.FilePicker_FileColumn;

    public bool CanSave => !IsLoading && MissingSpace <= 0 && (Queued.Count > 0 || SelectionChanged || Deactivating);

    public string? SaveReason => IsLoading ? null
        : MissingSpace > 0 ? Localized.Format(Strings.FilePicker_NoSpace, Formats.Size(MissingSpace))
        : CanSave ? null
        : Rows.Any(row => row.IsSet) && Order.Count == 0 ? Strings.FilePicker_ChooseTheSetYouWant
        : OnlyRar(Rows) ? Strings.FilePicker_OnlyRarFiles
        : Strings.FilePicker_MarkTheFilesYouWantTo;

    public string? Summary
    {
        get
        {
            var parts = new List<string>();
            if (Queued is { Count: > 0 } queued)
            {
                parts.Add(Localized.Format(Strings.FilePicker_SpaceNeeded, Formats.Size(queued.Sum(file => RunDownload.SpaceNeeded(file.Size)))));
            }

            if (Deactivating && _entry is { } deactivated)
            {
                var scope = _chosenAt?.Layer == Layer.Global
                    ? Strings.FilePicker_InGlobal
                    : Localized.Format(Strings.FilePicker_InTheProfile, state.Snapshot.Chosen?.Name ?? "");
                parts.Add(Localized.Format(Strings.FilePicker_NoSetMarkedDeactivates, deactivated.Name, scope));
            }
            else if (Order.Count > 0 && _entry is { } entry)
            {
                var approved = Order.All(row =>
                    TrustDecision.StateOf(inspections.DecisionsFor(entry.PackageOf(row.Set!)), worker.Inspector) == TrustState.Approved);
                parts.Add((Order.Count, approved) switch
                {
                    (1, true) => Localized.Format(Strings.FilePicker_YouWillUse, Order[0].Name),
                    (1, false) => Localized.Format(Strings.FilePicker_YouWillUseItsFile, Order[0].Name),
                    (_, true) => Localized.Format(Strings.FilePicker_YouWillUseSets, Order.Count),
                    _ => Localized.Format(Strings.FilePicker_YouWillUseSetsOneFile, Order.Count),
                });
            }

            if (SaveReason is { } reason)
            {
                parts.Add(reason);
            }

            return parts.Count == 0 ? null : string.Join(' ', parts);
        }
    }

    public string ListName => Localized.Format(Strings.FilePicker_FilesAndSetsFilesSets, Rows.Count(row => !row.IsSet), Rows.Count(row => row.IsSet));

    internal Task Loading { get; private set; } = Task.CompletedTask;

    public event Action<PickerRow>? Moved;

    private IReadOnlyList<DownloadableFile> Queued => [.. Rows.Where(row => row is { IsSet: false, CanToggle: true, IsChecked: true }).Select(row => row.File!)];

    internal static bool OnlyRar(IEnumerable<PickerRow> rows)
    {
        var pending = rows.Where(row => row.File is not null).ToList();
        return pending.Count > 0 && pending.All(row => row.File!.IsRar);
    }

    private IReadOnlyList<PickerRow> Downloadable => [.. Rows.Where(row => row is { IsSet: false, CanToggle: true })];

    private long MissingSpace => Queued.Sum(file => RunDownload.SpaceNeeded(file.Size)) - _available;

    private bool SelectionChanged => Order.Count > 0
        && !Order.Select(row => row.Set!.Id).SequenceEqual(_entry?.Selection?.Sets.Select(set => set.Id) ?? []);

    private bool Deactivating => Order.Count == 0 && _chosenAt is not null && _entry?.Selection is not null;

    protected override void OnActivated(CancellationToken loads) => Loading = LoadAsync(loads);

    [RelayCommand]
    private void ToggleSelected()
    {
        if (SelectedRow is { CanToggle: true } row)
        {
            row.IsChecked = !row.IsChecked;
        }
    }

    [RelayCommand]
    private void ToggleAllFiles()
    {
        var files = Downloadable;
        var mark = !files.All(row => row.IsChecked);
        foreach (var row in files)
        {
            row.IsChecked = mark;
        }
    }

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp() => Move(-1);

    private bool CanMoveUp() => SelectedOrder is { } row && Order.IndexOf(row) > 0;

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown() => Move(1);

    private bool CanMoveDown() => SelectedOrder is { } row && Order.IndexOf(row) is >= 0 and var at && at < Order.Count - 1;

    [RelayCommand(CanExecute = nameof(CanRestoreAuthorOrder))]
    private void RestoreAuthorOrder()
    {
        var sorted = Order.OrderBy(AuthorIndex).ToList();
        for (var index = 0; index < sorted.Count; index++)
        {
            Order.Move(Order.IndexOf(sorted[index]), index);
        }

        Rerank();
        Refresh();
    }

    private bool CanRestoreAuthorOrder() => Order.Count > 1 && !Order.SequenceEqual(Order.OrderBy(AuthorIndex));

    [RelayCommand(CanExecute = nameof(CanSave), AllowConcurrentExecutions = false)]
    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            var applies = false;
            if (_entry is { } entry && Deactivating)
            {
                await edit.ExecuteAsync(new DeactivateEntry(entry.Id), cancellationToken);
                applies = true;
            }
            else if (_entry is { } used && Order.Count > 0 && (SelectionChanged || (Queued.Count > 0 && used.Chosen is null)))
            {
                applies = SelectionChanged && _chosenAt is not null;
                await select.ExecuteAsync(used.Id, [.. Order.Select(row => row.Set!.Id)], cancellationToken);
            }

            if (Queued is { Count: > 0 } files && _release is { } release)
            {
                await install.ExecuteAsync(release, _itemName, files, cancellationToken);
            }

            if (applies)
            {
                await apply.RequestAsync();
            }

            Failure = null;
            state.Refresh();
            overlays.Close();
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            Failure = FailureTexts.Of(exception);
            state.Refresh();
        }
    }

    [RelayCommand]
    private void Cancel() => overlays.Close();

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        IsLoading = true;
        _entry = route.EntryId is { } id ? library.Find(id) : route.Item is { } item ? library.FindInstalled(item) : null;
        _chosenAt = _entry is null ? null : state.Snapshot.Facts.GetValueOrDefault(_entry.Id)?.Chosen;
        var provided = route.Item ?? _entry?.Release?.Item;
        if (provided is not null)
        {
            try
            {
                var shown = await detail.ExecuteAsync(provided, cancellationToken);
                _release = shown.Profile.Release;
                _itemName = shown.Profile.Item.Name;
                Notice = null;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (CatalogUnavailableException exception)
            {
                Notice = Localized.Format(Strings.FilePicker_CouldNotReadTheFile, FailureTexts.Catalog(exception.Failure));
            }
        }

        _itemName = _itemName.Length > 0 ? _itemName : _entry?.Name ?? "";
        Title = _itemName.Length > 0 ? Localized.Format(Strings.FilePicker_FilesOf, _itemName) : Strings.FilePicker_ChooseFiles;
        Heading = _itemName.Length > 0 ? _itemName : Strings.FilePicker_ChooseFiles;
        HasItemName = _itemName.Length > 0;
        var snapshot = state.Snapshot;
        var live = snapshot.Unfinished.Select(snapshot.DownloadOf).OfType<DownloadJob>().Select(job => job.Id).ToHashSet();
        var jobs = provided is null ? [] : downloads.ForItem(provided).Where(job => live.Contains(job.Id)
            || job.State is DownloadState.Queued or DownloadState.Running or DownloadState.Waiting or DownloadState.Verifying).ToList();
        foreach (var row in Rows)
        {
            row.PropertyChanged -= OnRowChanged;
        }

        Rows.Clear();
        Order.Clear();
        var (rows, available) = await Task.Run(() => (Build(jobs), Available()), cancellationToken);
        _available = available;
        var day = CommonDay(rows);
        DatesDiffer = day is null && rows.Any(row => !row.IsSet && row.Date.Length > 0);
        ShowsStates = rows.Any(row => row.ShowsState);
        Footnote = FootnoteOf(day);
        foreach (var row in rows)
        {
            row.ShowsDate = DatesDiffer;
            row.ReservesState = ShowsStates;
        }

        foreach (var row in rows)
        {
            row.PropertyChanged += OnRowChanged;
            Rows.Add(row);
        }

        foreach (var set in _entry?.Selection?.Sets ?? [])
        {
            if (Rows.FirstOrDefault(row => row.Set?.Id == set.Id && row.IsChecked) is { } chosen)
            {
                Order.Add(chosen);
            }
        }

        Rerank();
        SelectedRow = Rows.FirstOrDefault(row => row.CanToggle) ?? Rows.FirstOrDefault();
        SelectedOrder = Order.FirstOrDefault();
        IsLoading = false;
        OnPropertyChanged(nameof(Intro));
        Refresh();
    }

    private string? FootnoteOf(string? day)
    {
        var offered = _release?.Files ?? [];
        var parts = new List<string>();
        if (day is not null)
        {
            parts.Add(Localized.Format(offered.Count == 1 ? Strings.ModDetail_UploadedOn : Strings.FilePicker_AllUploadedOn, day));
        }

        if (offered.Select(file => (file.ProviderAnalysis, file.ProviderAntivirus)).Distinct().ToList() is [({ } analysis, { } antivirus)])
        {
            parts.Add(Localized.Format(Strings.ModDetail_GameBananaAnalysisGameBananaAntivirus, analysis, antivirus));
        }

        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    private string? CommonDay(IReadOnlyList<PickerRow> rows)
    {
        var days = (_release?.Files ?? []).Where(file => file.Added is not null).Select(file => Formats.LongDate(file.Added!.Value)).Distinct().ToList();
        return days is [var day] && rows.Where(row => !row.IsSet).All(row => row.Date.Length > 0) ? day : null;
    }

    private long Available()
    {
        try
        {
            return transfers.AvailableBytes();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return long.MaxValue;
        }
    }

    private List<PickerRow> Build(IReadOnlyList<DownloadJob> jobs)
    {
        var rows = new List<PickerRow>();
        var installed = _entry?.Release?.Files ?? [];
        var offered = _release?.Files.OrderByDescending(file => file.Added).ToList() ?? [];
        if (_entry is { Release: null } local)
        {
            AddDownloaded(rows, local, Path.GetFileName(local.Origin), local.Package, local.Sets.Sum(set => set.Size), null);
        }

        foreach (var file in offered)
        {
            if (installed.FirstOrDefault(known => known.Id == file.Id) is { } present)
            {
                AddDownloaded(rows, _entry!, present.Name, present.Content, present.Size, file.Added);
            }
            else if (jobs.Any(job => job.Source.File == file.Id && job.Source.OfferHash == _release!.OfferHash))
            {
                rows.Add(PickerRow.Queued(file.Name, file.Size, file.Added));
            }
            else
            {
                rows.Add(PickerRow.Downloadable(file));
            }
        }

        foreach (var present in installed.Where(known => offered.All(file => file.Id != known.Id)))
        {
            AddDownloaded(rows, _entry!, present.Name, present.Content, present.Size, null);
        }

        return rows;
    }

    private void AddDownloaded(List<PickerRow> rows, LibraryEntry entry, string name, Sha256 package, long size, DateTimeOffset? added)
    {
        var approved = TrustDecision.StateOf(inspections.DecisionsFor(package), worker.Inspector) == TrustState.Approved;
        rows.Add(PickerRow.Downloaded(name, size, added, approved, package));
        var current = entry.Selection?.Sets.Select(set => set.Id).ToHashSet() ?? [];
        foreach (var set in entry.Sets.Where(set => entry.PackageOf(set) == package))
        {
            rows.Add(PickerRow.Choice(set, current.Contains(set.Id)));
        }

        foreach (var incomplete in inspections.FindReport(package, worker.Inspector)?.Sets.Where(set => !set.IsComplete) ?? [])
        {
            rows.Add(PickerRow.Incomplete([.. incomplete.Files.Select(file => (file.Label, file.Chunk))], incomplete.Files.Sum(file => file.Size),
                incomplete.MissingChunks.Count));
        }
    }

    private void OnRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PickerRow.IsChecked) || sender is not PickerRow changed)
        {
            return;
        }

        if (changed.Set is not null)
        {
            if (changed.IsChecked && !Order.Contains(changed))
            {
                var after = Order.Select((row, index) => (row, index)).FirstOrDefault(pair => AuthorIndex(pair.row) > AuthorIndex(changed));
                Order.Insert(after.row is null ? Order.Count : after.index, changed);
                SelectedOrder ??= changed;
            }
            else if (!changed.IsChecked)
            {
                Order.Remove(changed);
                if (SelectedOrder == changed)
                {
                    SelectedOrder = Order.FirstOrDefault();
                }
            }

            Rerank();
        }

        Refresh();
    }

    private void Move(int by)
    {
        if (SelectedOrder is not { } row)
        {
            return;
        }

        var from = Order.IndexOf(row);
        Order.Move(from, from + by);
        Rerank();
        SelectedOrder = row;
        Refresh();
        Moved?.Invoke(row);
    }

    private int AuthorIndex(PickerRow row)
    {
        var sets = _entry?.Sets ?? [];
        for (var index = 0; index < sets.Count; index++)
        {
            if (sets[index].Id == row.Set?.Id)
            {
                return index;
            }
        }

        return int.MaxValue;
    }

    private void Rerank()
    {
        foreach (var row in Rows.Where(row => row.IsSet))
        {
            var rank = Order.IndexOf(row) + 1;
            row.Rank = rank;
            row.RankOf = Order.Count;
        }
    }

    private void Refresh()
    {
        Overlap = OverlapOf();
        OnPropertyChanged(nameof(PrimaryText));
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(SaveReason));
        OnPropertyChanged(nameof(Tally));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(AllFilesMarked));
        OnPropertyChanged(nameof(ShowsMarkAll));
        OnPropertyChanged(nameof(NameHeader));
        OnPropertyChanged(nameof(ListName));
        OnPropertyChanged(nameof(ShowsOrder));
        OnPropertyChanged(nameof(OrderListName));
        SaveCommand.NotifyCanExecuteChanged();
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
        RestoreAuthorOrderCommand.NotifyCanExecuteChanged();
    }

    private string? OverlapOf()
    {
        if (Order.Count < 2)
        {
            return null;
        }

        var report = overlaps.Execute([.. Order.Select(row => new LoadedSet(row.Set!.Id, row.Set))]);
        if (report.Overlaps is not [var first, ..])
        {
            return null;
        }

        string NameOf(Guid setId) => Order.First(row => row.Set!.Id == setId).Name;
        return Localized.Format(Strings.FilePicker_TheseTwoVariantsReplace, NameOf(first.Winner), NameOf(first.Loser));
    }
}
