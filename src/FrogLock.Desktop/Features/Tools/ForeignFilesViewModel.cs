using System.ComponentModel;
using System.Globalization;
using System.Text;
using Avalonia.Controls.Selection;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Deployment;
using FrogLock.Core.Deployment.ForeignContent;
using FrogLock.Core.Library;
using FrogLock.Core.Operations;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Library;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Tools;

public sealed record ForeignConfirmation(string Title, string Body, string ConfirmText, IReadOnlyList<RowFile> Adopt, PendingMoveOut? MoveOut);

public sealed record ForeignOutcome(StatusKind Kind, string Summary, string Detail);

public sealed record ForeignChip(bool IsKind, string Text)
{
    public string AccessibleName => Localized.Format(Strings.Library_RemoveTheFilter, Text);
}

public sealed partial class ForeignFilesViewModel : ObservableObject
{
    private readonly AppState _state;
    private readonly InstallationState _installations;
    private readonly RecoveryState _recovery;
    private readonly IsolationState _isolation;
    private readonly OperationQueue _queue;
    private readonly AdoptForeignFiles _adopt;
    private readonly PendingMoveOuts _moveOuts;
    private readonly Overlays _overlays;
    private readonly Action<Operation> _operationChanged;
    private IReadOnlyList<ForeignRow> _all = [];
    private CancellationToken _loads;
    private (Guid Operation, string Destination)? _moving;
    private int _reads;

    public ForeignFilesViewModel(AppState state, InstallationState installations, RecoveryState recovery, IsolationState isolation, OperationQueue queue,
        AdoptForeignFiles adopt, PendingMoveOuts moveOuts, Overlays overlays)
    {
        _state = state;
        _installations = installations;
        _recovery = recovery;
        _isolation = isolation;
        _queue = queue;
        _adopt = adopt;
        _moveOuts = moveOuts;
        _overlays = overlays;
        _operationChanged = operation => Dispatcher.UIThread.Post(() => OnOperationChanged(operation));
        Selection = new SelectionModel<ForeignRow>(Rows) { SingleSelect = false };
        Selection.SelectionChanged += (_, _) => OnSelectionChanged();
        Selection.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Selection.AnchorIndex))
            {
                OnSelectionChanged();
            }
        };
    }

    public static IReadOnlyList<KindChoice> KindOptions => ForeignRows.KindOptions;

    public static IReadOnlyList<MountChoice> MountOptions => ForeignRows.MountOptions;

    public ReplaceableCollection<ForeignRow> Rows { get; } = [];

    public SelectionModel<ForeignRow> Selection { get; }

    [ObservableProperty]
    public partial KindChoice SelectedKind { get; set; } = ForeignRows.KindOptions[0];

    [ObservableProperty]
    public partial MountChoice SelectedMount { get; set; } = ForeignRows.MountOptions[0];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty), nameof(HasRows))]
    public partial bool IsLoading { get; private set; } = true;

    [ObservableProperty]
    public partial string? ReadFailure { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCurrent))]
    public partial ForeignRow? Current { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfirming))]
    public partial ForeignConfirmation? Confirmation { get; private set; }

    [ObservableProperty]
    public partial ForeignOutcome? Outcome { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial bool GameClosedDeclared { get; set; }

    [ObservableProperty]
    public partial string? Notice { get; private set; }

    public Func<CancellationToken, Task<string?>>? PickFolder { get; set; }

    public bool HasCurrent => Current is not null;

    public bool IsConfirming => Confirmation is not null;

    public bool HasInstallation => _installations.Selected is not null;

    public bool HasRows => !IsLoading && _all.Count > 0;

    public bool IsEmpty => !IsLoading && HasInstallation && ReadFailure is null && _all.Count == 0;

    public bool IsFilteredEmpty => HasRows && Rows.Count == 0;

    public IReadOnlyList<ForeignChip> Chips
    {
        get
        {
            var chips = new List<ForeignChip>();
            if (SelectedKind.Value != KindFilter.All)
            {
                chips.Add(new ForeignChip(true, Localized.Format(Strings.Tools_TypeChip, SelectedKind.Text)));
            }

            if (SelectedMount.Value != MountFilter.All)
            {
                chips.Add(new ForeignChip(false, Localized.Format(Strings.Tools_MountChip, SelectedMount.Text)));
            }

            return chips;
        }
    }

    public bool HasChips => SelectedKind.Value != KindFilter.All || SelectedMount.Value != MountFilter.All;

    public bool HasSelection => Selection.SelectedItems.Count > 0;

    public string Totals
    {
        get
        {
            var blocking = _all.Count(row => row.MovesOut);
            return Localized.Format(Strings.Tools_Apply, _all.Count, (_all.Count == 1 ? Strings.Tools_Item : Strings.Tools_Items), blocking, (blocking == 1 ? Strings.Tools_Blocks : Strings.Tools_Block));
        }
    }

    public string SelectionScope
    {
        get
        {
            var selected = Selected;
            if (selected.Count == 0)
            {
                return Strings.Tools_SelectRowsToAdoptTheir;
            }

            var adoptable = selected.Sum(row => row.Adoptable.Count);
            var refused = selected.SelectMany(row => row.Files).Count(file => file.Refusal is not null) + selected.Count(row => row.Files.Count == 0);
            var text = new StringBuilder(string.Create(CultureInfo.InvariantCulture, $"{selected.Count} {(selected.Count == 1 ? Strings.Tools_Selected : Strings.Tools_Selected2)}: "));
            text.Append(adoptable == 0 ? Strings.Tools_NoneCanBeAdopted : string.Create(CultureInfo.InvariantCulture, $"{adoptable} {(adoptable == 1 ? Strings.Tools_VPKCanBeAdopted : Strings.Tools_VPKsCanBeAdopted)}"));
            if (refused > 0)
            {
                text.Append(Localized.Format(Strings.Tools_Cannot, refused));
            }

            return text.Append('.').ToString();
        }
    }

    public string? AdoptReason => _isolation.ImportBlockedReason is { } isolation ? Localized.Format(Strings.Tools_AdoptingImportsACopy, isolation)
        : Selected.Sum(row => row.Adoptable.Count) == 0 ? Strings.Tools_SelectRowsWithAVPK
        : null;

    public bool CanAdopt => AdoptReason is null && !IsConfirming;

    public string? MoveOutReason => !_all.Any(row => row.MovesOut) ? Strings.Tools_FrogLocksFoldersOnlyHoldWhat
        : _recovery.PauseReason is { } paused ? paused
        : _state.Snapshot.Unfinished.Any(operation => operation.Kind.WritesGame) ? Strings.Tools_AGameChangeIsIn
        : !_installations.Capabilities.Apply.IsAvailable ? CapabilityTexts.Reason(_installations.Capabilities.Apply)
        : null;

    public bool CanMoveOut => MoveOutReason is null && !IsConfirming;

    public bool RequiresClosedDeclaration => Confirmation?.MoveOut is not null && _installations.Capabilities.RequiresClosedDeclaration;

    private List<ForeignRow> Selected => [.. Selection.SelectedItems.OfType<ForeignRow>()];

    internal void Activate(CancellationToken loads)
    {
        _loads = loads;
        _state.PropertyChanged += OnStateChanged;
        _installations.PropertyChanged += OnInstallationChanged;
        _recovery.PropertyChanged += OnGateChanged;
        _isolation.PropertyChanged += OnGateChanged;
        _queue.Changed += _operationChanged;
        Read();
    }

    internal void Deactivate()
    {
        _state.PropertyChanged -= OnStateChanged;
        _installations.PropertyChanged -= OnInstallationChanged;
        _recovery.PropertyChanged -= OnGateChanged;
        _isolation.PropertyChanged -= OnGateChanged;
        _queue.Changed -= _operationChanged;
    }

    internal Task Reading { get; private set; } = Task.CompletedTask;

    [RelayCommand]
    private void Refresh() => _state.Refresh();

    [RelayCommand]
    private void ChooseInstallation() => _overlays.Open(new OnboardingRoute());

    [RelayCommand]
    private void Adopt()
    {
        var files = Selected.SelectMany(row => row.Adoptable).DistinctBy(file => file.FullPath, StringComparer.OrdinalIgnoreCase).ToList();
        if (AdoptReason is not null || files.Count == 0)
        {
            return;
        }

        var body = new StringBuilder(Strings.Tools_EachOneIsCopiedTo);
        foreach (var file in files)
        {
            body.Append(CultureInfo.InvariantCulture, $"\n· {file.Path} ({Formats.Size(file.Size)})");
        }

        Show(new ForeignConfirmation(Count(files.Count, Strings.Common_Adopt), body.ToString(), Count(files.Count, Strings.Common_Adopt), files, null));
    }

    [RelayCommand]
    private async Task MoveOutAsync(CancellationToken cancellationToken)
    {
        if (MoveOutReason is not null || PickFolder is null || _installations.Selected is not { } selected || _installations.Ports is not { } ports)
        {
            return;
        }

        var destination = await PickFolder(cancellationToken);
        if (destination is null)
        {
            return;
        }

        destination = Path.GetFullPath(destination);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(selected.Installation.Root));
        if (destination.Equals(root, StringComparison.OrdinalIgnoreCase) || destination.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            Notice = Localized.Format(Strings.Tools_IsInsideTheDeadlockInstallation, destination);
            return;
        }

        Notice = null;
        var installationId = selected.Id.ToString();
        var build = _installations.ReadBuild();
        BaseState observed;
        try
        {
            observed = await Task.Run(() => ports.Tree.Observe(build), cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Notice = Localized.Format(Strings.Tools_CouldNotReadTheGame, FailureTexts.Cause(exception));
            return;
        }

        var plan = DeploymentPlanner.PlanMoveOut(observed);
        if (plan.IsEmpty)
        {
            Notice = Strings.Tools_NothingLeftToMoveFrogLocks;
            _state.Refresh();
            return;
        }

        var published = (observed.Manifest?.Files ?? []).Select(entry => entry.Path).ToHashSet(StringComparer.Ordinal);
        var body = new StringBuilder(Localized.Format(Strings.Tools_DestinationEachFileIsCopied, destination));
        foreach (var step in plan.Steps)
        {
            body.Append(CultureInfo.InvariantCulture, $"\n· {step.From.Path} ({Formats.Size(step.Size)})");
            if (published.Contains(step.From.Path))
            {
                body.Append(Strings.Tools_FrogLockPlacedItAndIt);
            }
        }

        GameClosedDeclared = false;
        Show(new ForeignConfirmation(Count(plan.Steps.Count, Strings.Tools_MoveOut2), body.ToString(), Count(plan.Steps.Count, Strings.Tools_MoveOut2), [],
            new PendingMoveOut(installationId, plan, observed, destination, false)));
    }

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private async Task ConfirmAsync()
    {
        if (Confirmation is not { } confirmation)
        {
            return;
        }

        Confirmation = null;
        try
        {
            if (confirmation.MoveOut is { } moveOut)
            {
                var key = _moveOuts.Keep(moveOut with { GameClosedDeclared = GameClosedDeclared });
                var operation = await _queue.EnqueueAsync(OperationKind.MoveOut, moveOut.InstallationId, key.ToString(), _loads);
                _moving = (operation.Id, moveOut.Destination);
                Outcome = new ForeignOutcome(StatusKind.InProgress, Strings.Tools_MovingOut,
                    Localized.Format(Strings.Tools_EachFileIsCopiedTo, moveOut.Destination));
            }
            else
            {
                var imports = await _adopt.ExecuteAsync([.. confirmation.Adopt.Select(file => file.FullPath)], _loads);
                Outcome = new ForeignOutcome(StatusKind.InProgress, Count(imports.Count, Strings.Tools_Adopting),
                    Strings.Tools_EachOneIsCopiedToYour);
            }
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            Outcome = new ForeignOutcome(StatusKind.Failed, Strings.Tools_NothingWasDone, Localized.Format(Strings.Tools_TheGameDidNotChange, FailureTexts.Of(exception)));
        }

        RefreshGates();
    }

    private bool CanConfirm() => Confirmation is not null && (!RequiresClosedDeclaration || GameClosedDeclared);

    [RelayCommand]
    private void CancelConfirmation()
    {
        Confirmation = null;
        RefreshGates();
    }

    [RelayCommand]
    private void DismissOutcome() => Outcome = null;

    [RelayCommand]
    private void RemoveChip(ForeignChip chip)
    {
        ArgumentNullException.ThrowIfNull(chip);
        if (chip.IsKind)
        {
            SelectedKind = ForeignRows.KindOptions[0];
        }
        else
        {
            SelectedMount = ForeignRows.MountOptions[0];
        }
    }

    [RelayCommand]
    private void ClearFilters()
    {
        SelectedKind = ForeignRows.KindOptions[0];
        SelectedMount = ForeignRows.MountOptions[0];
    }

    partial void OnSelectedKindChanged(KindChoice value) => ApplyFilters();

    partial void OnSelectedMountChanged(MountChoice value) => ApplyFilters();

    partial void OnConfirmationChanged(ForeignConfirmation? value)
    {
        OnPropertyChanged(nameof(RequiresClosedDeclaration));
        ConfirmCommand.NotifyCanExecuteChanged();
    }

    private void Show(ForeignConfirmation confirmation)
    {
        Outcome = null;
        Confirmation = confirmation;
        RefreshGates();
    }

    private static string Count(int count, string verb) =>
        string.Create(CultureInfo.InvariantCulture, $"{verb} {count} {(count == 1 ? Strings.Common_File : Strings.Common_Files2)}");

    private void Read()
    {
        var snapshot = _state.Snapshot;
        var ports = _installations.Ports;
        var read = ++_reads;
        if (snapshot.Observed is not { } observed || ports is null)
        {
            IsLoading = _installations.Selected is not null && snapshot.Observed is null && ports is not null;
            ReadFailure = _installations.Selected is not null && ports is null ? Strings.Tools_FrogLockCannotOpenTheGame : null;
            Show([]);
            return;
        }

        IsLoading = _all.Count == 0;
        Reading = ReadAsync(read, observed, snapshot, ports.Tree);
    }

    private async Task ReadAsync(int read, BaseState observed, AppSnapshot snapshot, IManagedTree tree)
    {
        try
        {
            var rows = await Task.Run(() => ForeignRows.From(observed, ScanForeignContent.Folders(observed, tree), snapshot.Mounts, tree.ManagedRoot), _loads);
            if (read == _reads)
            {
                ReadFailure = null;
                Show(rows);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (read == _reads)
            {
                ReadFailure = Localized.Format(Strings.Tools_InsufficientPermissionCouldNotRead, FailureTexts.Cause(exception));
                Show([]);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Show(IReadOnlyList<ForeignRow> rows)
    {
        _all = rows;
        IsLoading = false;
        ApplyFilters();
        OnPropertyChanged(nameof(Totals));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(HasInstallation));
        RefreshGates();
    }

    private void ApplyFilters()
    {
        var keep = Selected.Select(row => (row.Kind, row.Path)).ToHashSet();
        var anchor = Current is { } current ? (current.Kind, current.Path) : default;
        var visible = _all.Where(row => ForeignRows.Matches(row, SelectedKind.Value, SelectedMount.Value)).ToList();
        Selection.Clear();
        Rows.ReplaceAll(visible);
        for (var index = 0; index < visible.Count; index++)
        {
            if (keep.Contains((visible[index].Kind, visible[index].Path)))
            {
                Selection.Select(index);
            }
        }

        Current = visible.FirstOrDefault(row => (row.Kind, row.Path) == anchor);

        OnPropertyChanged(nameof(IsFilteredEmpty));
        OnPropertyChanged(nameof(Chips));
        OnPropertyChanged(nameof(HasChips));
        OnSelectionChanged();
    }

    private void OnSelectionChanged()
    {
        if (Selection.SelectedItems.Count == 0)
        {
            Current = null;
        }
        else if (Selection.AnchorIndex is var anchor && anchor >= 0 && anchor < Rows.Count)
        {
            Current = Rows[anchor];
        }

        OnPropertyChanged(nameof(SelectionScope));
        OnPropertyChanged(nameof(HasSelection));
        RefreshGates();
    }

    private void RefreshGates()
    {
        OnPropertyChanged(nameof(AdoptReason));
        OnPropertyChanged(nameof(CanAdopt));
        OnPropertyChanged(nameof(MoveOutReason));
        OnPropertyChanged(nameof(CanMoveOut));
        OnPropertyChanged(nameof(RequiresClosedDeclaration));
        ConfirmCommand.NotifyCanExecuteChanged();
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.Snapshot))
        {
            Read();
        }
    }

    private void OnInstallationChanged(object? sender, PropertyChangedEventArgs e) => RefreshGates();

    private void OnGateChanged(object? sender, PropertyChangedEventArgs e) => RefreshGates();

    private void OnOperationChanged(Operation operation)
    {
        if (_moving is not { } moving || operation.Id != moving.Operation || operation.State is OperationState.Queued or OperationState.Running)
        {
            return;
        }

        _moving = null;
        var result = _moveOuts.ResultOf(operation.Id);
        Outcome = operation.State == OperationState.Succeeded && result is not null
            ? new ForeignOutcome(StatusKind.Applied, result.Copies.Count == 1 ? Strings.Tools_Moved1File : Count(result.Copies.Count, Strings.Common_Moved),
                Localized.Format(Strings.Tools_TheyAreInEachWith, moving.Destination, (result.LeftSetAside.Count > 0
                    ? Localized.Format(Strings.Tools_WereAlsoLeftSetAside, result.LeftSetAside.Count)
                    : "")))
            : new ForeignOutcome(StatusKind.Failed, Strings.Common_NotMoved, operation.Failure is { } failure ? FailureTexts.Of(failure) : Strings.Tools_TheOperationDidNotFinish);
        _state.Refresh();
    }
}
