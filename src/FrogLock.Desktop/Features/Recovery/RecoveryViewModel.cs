using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Deployment;
using FrogLock.Core.Deployment.Recovery;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Recovery;

public sealed record RecoveryFileRow(string Path, string Action, StatusKind Kind, string Position)
{
    public string AccessibleName => Localized.Format(Strings.Recovery_Now2, Path, Action, Position);
}

public sealed partial class SetAsideRow(StepPath location, string path, string reason) : ObservableObject
{
    public StepPath Location { get; } = location;

    public string Path { get; } = path;

    public string Reason { get; } = reason;

    [ObservableProperty]
    public partial bool IsChosen { get; set; } = true;
}

public sealed partial class RecoveryViewModel(RecoveryState recovery, AppState state, Overlays overlays) : ScreenViewModel
{
    private CancellationToken _loads;

    public ObservableCollection<RecoveryFileRow> Files { get; } = [];

    public ObservableCollection<SetAsideRow> SetAside { get; } = [];

    [ObservableProperty]
    public partial string Explanation { get; private set; } = Strings.Recovery_CheckingTheStateOfEach;

    [ObservableProperty]
    public partial string? UndoText { get; private set; }

    [ObservableProperty]
    public partial string? CompleteText { get; private set; }

    [ObservableProperty]
    public partial string? Suggestion { get; private set; }

    [ObservableProperty]
    public partial string? RecoveredFolder { get; private set; }

    [ObservableProperty]
    public partial string? RecoveredPath { get; private set; }

    [ObservableProperty]
    public partial string? WaitText { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand), nameof(CompleteCommand), nameof(SetAsideCommand))]
    public partial bool GameClosedDeclared { get; set; }

    [ObservableProperty]
    public partial bool AsksClosedDeclaration { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand), nameof(CompleteCommand), nameof(SetAsideCommand))]
    public partial bool IsWorking { get; private set; }

    [ObservableProperty]
    public partial bool SuggestsUndo { get; private set; }

    [ObservableProperty]
    public partial bool SuggestsComplete { get; private set; }

    [ObservableProperty]
    public partial bool HasOperation { get; private set; }

    public bool HasSetAside => SetAside.Count > 0;

    public bool IsPaused => recovery.PausesApplyAndPlay;

    [ObservableProperty]
    public partial bool ShowsFiles { get; set; }

    public string FilesToggleText => Localized.Format(Strings.Recovery_ViewTheFiles, Files.Count);

    public bool HasFiles => Files.Count > 0;

    public bool FilesFoldable => Files.Count > FilesAlwaysShown;

    public bool FilesVisible => !FilesFoldable || ShowsFiles;

    private const int FilesAlwaysShown = 5;

    partial void OnShowsFilesChanged(bool value) => OnPropertyChanged(nameof(FilesVisible));

    private InterruptedOperation? Operation => recovery.Status is RecoveryNeeded needed ? needed.Operation : null;

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        recovery.PropertyChanged += OnRecoveryChanged;
        Show();
    }

    protected override void OnDeactivated() => recovery.PropertyChanged -= OnRecoveryChanged;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private Task UndoAsync() => DecideAsync(RecoveryDirection.RollBack);

    private bool CanUndo() => !IsWorking && Operation is { Undo.Possible: true };

    [RelayCommand(CanExecute = nameof(CanComplete))]
    private Task CompleteAsync() => DecideAsync(RecoveryDirection.Complete);

    private bool CanComplete() => !IsWorking && Operation is { Complete.Possible: true };

    [RelayCommand(CanExecute = nameof(CanSetAside))]
    private async Task SetAsideAsync()
    {
        if (Operation is not { } operation)
        {
            return;
        }

        IsWorking = true;
        try
        {
            await recovery.ReconcileAsync(operation.OperationId, [.. SetAside.Where(row => row.IsChosen).Select(row => row.Location)], GameClosedDeclared, _loads);
        }
        finally
        {
            IsWorking = false;
            state.Refresh();
        }
    }

    private bool CanSetAside() => !IsWorking && SetAside.Count > 0;

    [RelayCommand]
    private Task CheckAgainAsync() => recovery.CheckAsync(_loads);

    [RelayCommand]
    private void Close() => overlays.Close();

    private async Task DecideAsync(RecoveryDirection direction)
    {
        IsWorking = true;
        try
        {
            await recovery.RunAsync(direction, GameClosedDeclared, _loads);
        }
        finally
        {
            IsWorking = false;
            state.Refresh();
        }
    }

    private void OnRecoveryChanged(object? sender, PropertyChangedEventArgs e) => Show();

    private void Show()
    {
        Files.Clear();
        SetAside.Clear();
        UndoText = CompleteText = Suggestion = WaitText = RecoveredFolder = RecoveredPath = null;
        SuggestsUndo = SuggestsComplete = AsksClosedDeclaration = false;
        HasOperation = false;
        switch (recovery.Status)
        {
            case null:
                Explanation = Strings.Recovery_CheckingTheStateOfEach;
                break;
            case NothingPending:
                Explanation = recovery.Result ?? Strings.Recovery_NoHalffinishedOperationRemainsIn;
                break;
            case RecoveryUnavailable unavailable:
                Explanation = recovery.AwaitsConfigPermission ? Strings.Recovery_AConfigOperationWasLeft : UnavailableText(unavailable);
                break;
            case RecoveryNeeded needed:
                ShowOperation(needed);
                break;
        }

        OnPropertyChanged(nameof(HasSetAside));
        OnPropertyChanged(nameof(IsPaused));
        OnPropertyChanged(nameof(FilesToggleText));
        OnPropertyChanged(nameof(HasFiles));
        OnPropertyChanged(nameof(FilesFoldable));
        OnPropertyChanged(nameof(FilesVisible));
        UndoCommand.NotifyCanExecuteChanged();
        CompleteCommand.NotifyCanExecuteChanged();
        SetAsideCommand.NotifyCanExecuteChanged();
    }

    private void ShowOperation(RecoveryNeeded needed)
    {
        var operation = needed.Operation;
        HasOperation = true;
        var moved = operation.Files.Count(file => file.Position == FilePosition.Moved);
        Explanation = Localized.Format(Strings.Recovery_WeCheckedTheStateOf, StoppedText(operation.StoppedBecause), moved, operation.Files.Count);
        UndoText = operation.Undo.Possible
            ? Strings.Recovery_UndoEachFileGoesBack
            : Localized.Format(Strings.Recovery_UndoIsNotPossible, ProblemsText(operation.Undo.Problems));
        CompleteText = operation.Complete.Possible
            ? Strings.Recovery_CompleteTheMissingStepsAre
            : Localized.Format(Strings.Recovery_CompleteIsNotPossible, ProblemsText(operation.Complete.Problems));
        RecoveredFolder = operation.RecoveredFolder.Replace('/', '\\');
        RecoveredPath = $"game\\citadel\\{RecoveredFolder}";
        SuggestsUndo = operation.Undo.Possible;
        SuggestsComplete = !operation.Undo.Possible && operation.Complete.Possible;
        Suggestion = operation.Chosen is { } chosen
            ? chosen == RecoveryDirection.RollBack
                ? Strings.Recovery_YouAlreadyChoseToUndo
                : Strings.Recovery_YouAlreadyChoseToComplete
            : SuggestsUndo ? Strings.Recovery_SuggestedUndoBecauseItReturns
            : SuggestsComplete ? Strings.Recovery_SuggestedCompleteBecauseUndoIs
            : Strings.Recovery_NeitherUndoNorCompleteCan;
        if (needed.Wait == RecoveryWait.GameNotClosed)
        {
            WaitText = Strings.Recovery_RecoveryWritesToTheFolders;
            AsksClosedDeclaration = true;
        }

        foreach (var file in operation.Files)
        {
            Files.Add(new RecoveryFileRow(PathOf(file), ActionOf(file.Kind), KindOf(file.Position), PositionOf(file)));
        }

        foreach (var location in operation.SetAsideCandidates)
        {
            var changed = operation.Undo.Problems.Concat(operation.Complete.Problems).OfType<UnexpectedFile>()
                .Any(problem => problem.Location == location && problem.ChangedOutside);
            SetAside.Add(new SetAsideRow(location, PathOf(location), changed ? Strings.Recovery_ChangedOutsideFrogLock : Strings.Recovery_FrogLockDidNotLeaveIt));
        }
    }

    private static string StoppedText(StopReason? reason) => reason switch
    {
        null => Strings.Recovery_FrogLockClosedWhileApplyingChanges,
        StopReason.GameStarted => Strings.Recovery_TheOperationStoppedBecauseDeadlock,
        StopReason.CancelRequested => Strings.Recovery_YouAskedToUndoThe,
        StopReason.StepFailed => Strings.Recovery_AStepOfTheOperation,
        StopReason.GameInfoChangedOutside => Strings.Recovery_GameinfogiChangedOutsideFrogLockWhile,
        StopReason.VerificationFailed => Strings.Recovery_WhenVerifyingTheGameDid,
        StopReason.FinishAfterCommitFailed => Strings.Recovery_TheOperationWasAlreadyConfirmed,
        _ => Strings.Recovery_TheOperationStoppedHalfway,
    };

    private static string UnavailableText(RecoveryUnavailable unavailable) => unavailable.Obstacle switch
    {
        RecoveryObstacle.InstallationBusy =>
            Strings.Recovery_AnotherFrogLockInstanceIsUsing,
        RecoveryObstacle.NewerVersion =>
            Strings.Recovery_ThisInstallationHasAnOperation,
        RecoveryObstacle.Unreadable =>
            Localized.Format(Strings.Recovery_TheOperationRecordCannotBe, unavailable.Detail),
        RecoveryObstacle.WritesBlocked =>
            Strings.Recovery_AFrogLockOperationWasLeft,
        RecoveryObstacle.GameNotClosed =>
            Strings.Recovery_ConfigWaitsForTheGame,
        _ => Localized.Format(Strings.Recovery_RecoveryFailedWhatWasDone,
            unavailable.Cause is { } cause ? FailureTexts.Cause(cause) : unavailable.Detail),
    };

    private static string ProblemsText(IReadOnlyList<RecoveryProblem> problems) =>
        string.Join(" ", problems.Select(problem => problem switch
        {
            UnexpectedFile unexpected => $"{PathOf(unexpected.Location)} {(unexpected.ChangedOutside ? Strings.Recovery_ChangedOutsideFrogLock2 : Strings.Recovery_IsNotFromFrogLock)}.",
            FileMissing missing => Localized.Format(Strings.Recovery_IsMissing, missing.Path.Replace('/', '\\')),
            GameInfoProblem gameInfo => GameInfoText(gameInfo.Issue),
            BuildChanged build => Localized.Format(Strings.Recovery_SteamUpdatedTheGameBuild, build.Planned, build.Current),
            _ => Strings.Recovery_ThereIsAProblemWith,
        }).Distinct());

    private static string GameInfoText(GameInfoIssue issue) => issue switch
    {
        GameInfoIssue.ChangedOutside => Strings.Recovery_GameinfogiChangedOutsideFrogLock,
        GameInfoIssue.ReplacedAnotherVersion => Strings.Recovery_TheGameinfogiThatWasReplaced,
        GameInfoIssue.Unreadable => Strings.Recovery_GameinfogiCannotBeUnderstood,
        GameInfoIssue.CopyMissing => Strings.Recovery_TheCopyOfThePrevious,
        _ => Strings.Recovery_TheNewPreparedGameinfogiIs,
    };

    private static string PathOf(RecoveryFile file) => (file.Before ?? file.After ?? file.Location?.Path ?? "").Replace('/', '\\');

    private static string PathOf(StepPath location) => location.Area switch
    {
        PathArea.Game => location.Path.Replace('/', '\\'),
        PathArea.Store => Strings.Recovery_FrogLockStore,
        _ => $"froglock_state\\{location.Area.ToString().ToLowerInvariant()}\\…\\{location.Path.Replace('/', '\\')}",
    };

    private static string ActionOf(StepKind kind) => kind switch
    {
        StepKind.Place => Strings.Recovery_Adding,
        StepKind.Retire => Strings.Recovery_Removing,
        StepKind.SetAside => Strings.Recovery_SettingAsideChangedOutside,
        StepKind.RenumberOut or StepKind.RenumberIn => Strings.Recovery_ChangingPosition,
        _ => Strings.Recovery_Preparing,
    };

    private static StatusKind KindOf(FilePosition position) => position switch
    {
        FilePosition.Moved => StatusKind.Applied,
        FilePosition.NotMoved => StatusKind.Prepared,
        FilePosition.Halfway => StatusKind.InProgress,
        FilePosition.Missing => StatusKind.MissingFromGame,
        FilePosition.ChangedOutside => StatusKind.ChangedOutside,
        _ => StatusKind.Unchecked,
    };

    private static string PositionOf(RecoveryFile file) => file.Position switch
    {
        FilePosition.Moved => Strings.Recovery_WhereTheOperationLeavesIt,
        FilePosition.NotMoved => Strings.Recovery_WhereItWas,
        FilePosition.Halfway => Strings.Recovery_PartlyMoved,
        FilePosition.Missing => Strings.Recovery_NotThere,
        FilePosition.ChangedOutside => Strings.Common_ChangedOutside,
        _ => Strings.Recovery_SetAside,
    };
}
