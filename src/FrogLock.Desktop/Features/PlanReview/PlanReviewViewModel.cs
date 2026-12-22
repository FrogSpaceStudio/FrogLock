using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment;
using FrogLock.Core.Deployment.Drift;
using FrogLock.Core.Deployment.GameInfo;
using FrogLock.Core.Installations;
using FrogLock.Core.Library;
using FrogLock.Core.Library.Overlaps;
using FrogLock.Core.Operations;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Library;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.PlanReview;

public sealed record PlanPrecondition(StatusKind Kind, string Text);

public sealed record PlanLine(string Text, string? Path = null)
{
    public bool HasPath => Path is not null;
}

public sealed partial class PlanGroup(string title, StatusKind kind, IReadOnlyList<PlanLine> lines, string? summary = null) : ObservableObject
{
    public string Title { get; } = title;

    public StatusKind Kind { get; } = kind;

    public IReadOnlyList<PlanLine> Lines { get; } = lines;

    public string Summary { get; } = summary ?? lines.Count.ToString(CultureInfo.InvariantCulture);

    public bool CanExpand => Lines.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial bool IsExpanded { get; set; }

    public string AccessibleName => $"{Title}: {Summary}. {(CanExpand ? IsExpanded ? Strings.Common_Expanded : Strings.Common_Collapsed : Strings.PlanReview_NoDetails)}.";

    [RelayCommand]
    private void Toggle() => IsExpanded = CanExpand && !IsExpanded;
}

public sealed partial class PlanReviewViewModel(
    InstallationState installations,
    AppState state,
    RecoveryState recovery,
    IsolationState isolation,
    IProfileStore profiles,
    ILibraryStore library,
    PlanProfile planner,
    ReadEntryFacts readFacts,
    ReviewedPlans plans,
    OperationQueue queue,
    ApplyChosen apply,
    Overlays overlays,
    TimeProvider time,
    ComputeOverlaps overlaps,
    OverlapState overlapIndex,
    INavigator navigator) : ScreenViewModel
{
    public static readonly TimeSpan StaleCheckInterval = TimeSpan.FromSeconds(2);

    private static string Added => Strings.PlanReview_Added;

    private static string Removed => Strings.PlanReview_Removed;

    private static string OverlapsTitle => Strings.Common_Overlaps;

    private static string GlobalTitle => Strings.Common_Global;

    private const string BlockMarker = "froglock-gameinfo/1 begin";

    private const string ManagedLine = "citadel/froglock_";

    private CancellationToken _loads;
    private Calculation? _calculation;

    private OverlapReport? _overlaps;

    public ObservableCollection<PlanPrecondition> Preconditions { get; } = [];

    public ObservableCollection<PlanGroup> Groups { get; } = [];

    public ObservableCollection<PlanLine> OtherBlockers { get; } = [];

    [ObservableProperty]
    public partial bool IsTechnicalOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReady), nameof(ConfirmReason), nameof(CanConfirm), nameof(Notice))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand), nameof(NotifyCommand), nameof(AllowAndApplyCommand), nameof(RecalculateCommand))]
    public partial bool IsCalculating { get; private set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReady), nameof(ConfirmReason), nameof(CanConfirm), nameof(Notice))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand), nameof(NotifyCommand), nameof(AllowAndApplyCommand))]
    public partial string? Unavailable { get; private set; }

    public bool IsReady => !IsCalculating && Unavailable is null && _calculation is not null;

    public bool IsBlocked => Unavailable is null && _calculation is { Plan.Plan.CanApply: false };

    public string Title => IsBlocked ? Strings.PlanReview_CouldNotPutMods
        : Localized.Format(Strings.PlanReview_ApplyChangesProfile, profiles.Current()?.Name ?? Strings.Profile_InitialName);

    [ObservableProperty]
    public partial string InstallationBuild { get; private set; } = "";

    [ObservableProperty]
    public partial string InstallationPath { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Notice))]
    public partial string Summary { get; private set; } = Strings.PlanReview_CalculatingThePlan;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConfirmReason), nameof(CanConfirm), nameof(Notice))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand), nameof(NotifyCommand), nameof(AllowAndApplyCommand))]
    public partial bool IsStale { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConfirmReason), nameof(CanConfirm), nameof(Notice))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand), nameof(NotifyCommand))]
    public partial bool GameClosedDeclared { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConfirmReason), nameof(CanConfirm), nameof(Notice), nameof(RequiresClosedDeclaration), nameof(WaitsForGameClose),
        nameof(NeedsWritePermission), nameof(ConfirmText), nameof(MainCommand), nameof(ShowsNotify), nameof(AsksIfClosed))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand), nameof(NotifyCommand), nameof(AllowAndApplyCommand))]
    public partial InstallationCapabilities? Capabilities { get; private set; }

    public bool RequiresClosedDeclaration => Capabilities?.RequiresClosedDeclaration ?? false;

    public bool AsksIfClosed => RequiresClosedDeclaration && !IsBlocked;

    public bool NeedsWritePermission => Capabilities?.Apply.Reason is CapabilityReason.RealInstallationPending or CapabilityReason.SteamLibrariesUnknown;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConfirmText), nameof(MainCommand))]
    public partial bool HasForeignFiles { get; private set; }

    public string? ConfirmReason => IsCalculating ? Strings.PlanReview_CalculatingThePlan2
        : Unavailable is not null ? Unavailable
        : _calculation is not { } calculation ? Strings.PlanReview_ThereIsNoPlan
        : IsBlocked ? null
        : calculation.Plan.Plan.IsEmpty ? Strings.PlanReview_EverythingIsApplied
        : IsStale ? Strings.PlanReview_ThePlanIsOutOf
        : Capabilities is { Apply.IsAvailable: false } capabilities && !WaitsForGameClose && !NeedsWritePermission ? CapabilityTexts.Reason(capabilities.Apply)
        : calculation.Missing > 0 ? Localized.Format(Strings.PlanReview_TheGameDiskNeedsMore, Formats.Size(calculation.Missing))
        : RequiresClosedDeclaration && !GameClosedDeclared ? Strings.PlanReview_CheckIHaveClosedDeadlock
        : null;

    public bool CanConfirm => ConfirmReason is null && !IsBlocked && !NeedsWritePermission;

    public string? Notice => IsStale || ConfirmReason == Summary || (IsCalculating && _calculation is null) ? null
        : IsBlocked ? RejectionOf(_calculation!) is null ? null : Strings.PlanReview_VerifyInSteam
        : ConfirmReason ?? (NeedsWritePermission ? Strings.PlanReview_PermissionMissing : WaitsForGameClose ? CapabilityTexts.Reason(Capabilities!.Apply) : null);

    public bool WaitsForGameClose => Capabilities is { Apply.Reason: CapabilityReason.GameRunning };

    public bool ShowsNotify => WaitsForGameClose && !IsBlocked;

    public string ConfirmText => HasForeignFiles ? Strings.Common_ViewForeignFiles
        : IsBlocked ? Strings.Recovery_CheckAgain
        : NeedsWritePermission ? Strings.PlanReview_AllowAndApply
        : WaitsForGameClose ? Strings.Shell_ApplyWhenGameCloses
        : Strings.PlanReview_ApplyNow;

    public IRelayCommand MainCommand => HasForeignFiles ? OpenForeignFilesCommand
        : IsBlocked ? RecalculateCommand
        : NeedsWritePermission ? AllowAndApplyCommand
        : ConfirmCommand;

    public string CancelText => IsBlocked ? Strings.Common_Close : Strings.Common_Cancel;

    internal ProfilePlan? Plan => _calculation?.Plan;

    internal Task Loading { get; private set; } = Task.CompletedTask;

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        Loading = CalculateAsync(loads);
        _ = WatchAsync(loads);
        overlapIndex.Changed += OnIndexed;
        loads.Register(() => overlapIndex.Changed -= OnIndexed);
    }

    private void OnIndexed()
    {
        if (_calculation is not null && !IsCalculating)
        {
            Loading = ShowOverlapsAsync(_loads);
        }
    }

    private async Task ShowOverlapsAsync(CancellationToken cancellationToken)
    {
        var calculation = _calculation!;
        var report = await Task.Run(() => OverlapsOf(calculation), cancellationToken);
        if (!ReferenceEquals(calculation, _calculation))
        {
            return;
        }

        _overlaps = report;
        ShowPreconditions(calculation);
        var at = Groups.ToList().FindIndex(group => group.Title == OverlapsTitle);
        var group = OverlapGroup(calculation, report);
        if (at >= 0 && group is not null)
        {
            Groups[at] = group;
        }
        else if (at >= 0)
        {
            Groups.RemoveAt(at);
        }
        else if (group is not null)
        {
            Groups.Add(group);
        }
    }

    [RelayCommand(CanExecute = nameof(CanConfirm), AllowConcurrentExecutions = false)]
    private Task ConfirmAsync() => EnqueueAsync(notifyOnly: false);

    [RelayCommand(CanExecute = nameof(CanNotify), AllowConcurrentExecutions = false)]
    private Task NotifyAsync() => EnqueueAsync(notifyOnly: true);

    private bool CanNotify() => CanConfirm && WaitsForGameClose;

    private async Task EnqueueAsync(bool notifyOnly)
    {
        var calculation = _calculation!;
        var capabilities = await Task.Run(installations.EvaluateNow, _loads);
        Capabilities = capabilities;
        if (!CanConfirm || installations.InstallationId is not { } installationId || (notifyOnly && !WaitsForGameClose))
        {
            return;
        }

        var key = plans.Keep(new ReviewedPlan(calculation.Plan, GameClosedDeclared && capabilities.RequiresClosedDeclaration, WaitsForGameClose)
        {
            NotifyOnly = notifyOnly,
        });
        await queue.EnqueueAsync(OperationKind.Deployment, installationId, key.ToString(), _loads);
        overlays.Close();
        state.Refresh();
    }

    [RelayCommand(CanExecute = nameof(CanAllow), AllowConcurrentExecutions = false)]
    private async Task AllowAndApplyAsync()
    {
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        overlays.Close();
        overlays.Open(new WritePermissionRoute(answer));
        if (!await answer.Task)
        {
            return;
        }

        if (!installations.Capabilities.RequiresClosedDeclaration && await apply.RequestAsync())
        {
            state.Refresh();
            return;
        }

        await overlays.OpenWhenFreeAsync(new PlanReviewRoute(), CancellationToken.None);
    }

    private bool CanAllow() => NeedsWritePermission && !IsBlocked && ConfirmReason is null;

    [RelayCommand(CanExecute = nameof(CanRecalculate))]
    private Task RecalculateAsync() => Loading = CalculateAsync(_loads);

    private bool CanRecalculate() => !IsCalculating;

    [RelayCommand]
    private void Cancel() => overlays.Close();

    [RelayCommand]
    private void OpenForeignFiles()
    {
        overlays.Close();
        navigator.NavigateTo(new ToolsRoute());
    }

    private async Task CalculateAsync(CancellationToken cancellationToken)
    {
        IsCalculating = true;
        try
        {
            if (installations.Selected is not { } selected || installations.Ports is not { } ports || installations.InstallationId is not { } installationId)
            {
                Unavailable = Strings.PlanReview_WithoutAnInstallationThereIs;
                Summary = Unavailable;
                return;
            }

            if (recovery.PausesApplyAndPlay)
            {
                Unavailable = recovery.IsPending
                    ? Strings.PlanReview_AnOperationWasLeftHalffinished
                    : Strings.PlanReview_CheckingWhetherAnOperationWas;
                Summary = Unavailable;
                return;
            }

            Calculation calculation;
            try
            {
                (calculation, _overlaps) = await Task.Run(() =>
                {
                    var calculated = Calculate(installationId, ports);
                    return (calculated, OverlapsOf(calculated));
                }, cancellationToken);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Unavailable = Localized.Format(Strings.PlanReview_CouldNotReadTheGame, FailureTexts.Of(exception));
                Summary = Unavailable;
                return;
            }

            cancellationToken.ThrowIfCancellationRequested();
            _calculation = calculation;
            Unavailable = null;
            IsStale = false;
            Capabilities = calculation.Capabilities;
            InstallationBuild = Localized.Format(Strings.Common_NativeSteamBuild, calculation.Plan.Base.Build);
            InstallationPath = selected.Installation.Root;
            Show(calculation);
        }
        finally
        {
            IsCalculating = false;
            foreach (var property in (string[])[nameof(ConfirmReason), nameof(CanConfirm), nameof(Notice), nameof(IsBlocked), nameof(Title), nameof(ConfirmText), nameof(MainCommand), nameof(CancelText),
                nameof(ShowsNotify), nameof(AsksIfClosed)])
            {
                OnPropertyChanged(property);
            }

            ConfirmCommand.NotifyCanExecuteChanged();
            NotifyCommand.NotifyCanExecuteChanged();
            AllowAndApplyCommand.NotifyCanExecuteChanged();
        }
    }

    private async Task WatchAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(StaleCheckInterval, time);
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                if (IsCalculating || _calculation is not { } reviewed || installations.Ports is not { } ports || installations.InstallationId is not { } installationId)
                {
                    continue;
                }

                var current = await Task.Run(() => Calculate(installationId, ports), cancellationToken);
                Capabilities = current.Capabilities;
                ShowPreconditions(reviewed);
                if (current.Plan.Plan.PlanHash != reviewed.Plan.Plan.PlanHash || (IsOpen(current.Capabilities) && !IsOpen(reviewed.Capabilities)))
                {
                    IsStale = true;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            IsStale = true;
        }
    }

    private static bool IsOpen(InstallationCapabilities capabilities) =>
        capabilities.Game is GameRunState.Running or GameRunState.Starting or GameRunState.SteamUpdating;

    private Calculation Calculate(string installationId, InstallationPorts ports)
    {
        var observed = ports.Tree.Observe(installations.ReadBuild());
        var plan = planner.Execute(installationId, observed);
        var entries = library.Entries();
        var names = entries.ToDictionary(entry => entry.Id, entry => entry.Name);
        var facts = readFacts.Execute(observed);
        var removed = facts.Where(fact => fact.Pending == PendingChange.Remove).Select(fact => fact.EntryId).ToHashSet();
        var leaving = entries.Where(entry => removed.Contains(entry.Id))
            .SelectMany(entry => entry.Selection?.Sets ?? []).SelectMany(set => set.Members).Select(member => member.Sha256.Hex).ToHashSet(StringComparer.Ordinal);
        var required = plan.Plan.RequiredBytes + (plan.Plan.GameInfo is null ? 0 : observed.GameInfo.Length);
        var available = ports.Tree.AvailableBytes();
        return new Calculation(plan, facts, names, required, available, installations.EvaluateNow(), leaving);
    }

    private void Show(Calculation calculation)
    {
        var plan = calculation.Plan.Plan;
        ShowPreconditions(calculation);
        HasForeignFiles = plan.Blockers.OfType<ForeignFile>().Any();
        OtherBlockers.Clear();
        var blockers = LinesOf(plan.Blockers, calculation.Plan.LoadOrder, calculation.Names);
        foreach (var line in blockers.Skip(SeveralForeignFiles(plan.Blockers) ? 0 : 1))
        {
            OtherBlockers.Add(line.Path is { } path && line.Text == blockers[0].Text ? new PlanLine(path) : line);
        }

        Groups.Clear();
        foreach (var group in GroupsOf(calculation))
        {
            Groups.Add(group);
        }

        if (_overlaps is { } report && OverlapGroup(calculation, report) is { } overlapGroup)
        {
            Groups.Add(overlapGroup);
        }

        Summary = SummaryOf(calculation);
    }

    private void ShowPreconditions(Calculation calculation)
    {
        var capabilities = Capabilities ?? calculation.Capabilities;
        List<PlanPrecondition> lines = [GameLine(capabilities)];
        lines.Add(calculation.Missing > 0
            ? new PlanPrecondition(StatusKind.Failed, Localized.Format(Strings.PlanReview_ShortFreeAndNeeded, Formats.Size(calculation.Missing), Formats.Size(calculation.Available), Formats.Size(calculation.Required)))
            : new PlanPrecondition(StatusKind.Applied, Localized.Format(Strings.PlanReview_FreeNeeded, Formats.Size(calculation.Available), Formats.Size(calculation.Required))));
        lines.Add(isolation.IsAvailable
            ? new PlanPrecondition(StatusKind.Applied, Strings.PlanReview_IsolationVerified)
            : new PlanPrecondition(StatusKind.Unchecked, Strings.PlanReview_IsolationNotVerifiedItDoes));
        lines.AddRange(OverlapLines(_overlaps, calculation.Plan.LoadOrder.DistinctBy(item => item.EntryId).Count()));
        if (calculation.Plan.Plan.UnverifiedSearchPathsShape)
        {
            lines.Add(new PlanPrecondition(StatusKind.ReviewRequired, CapabilityTexts.Warning(CapabilityWarnings.UnverifiedShape)));
        }

        if (Preconditions.SequenceEqual(lines))
        {
            return;
        }

        Preconditions.Clear();
        foreach (var line in lines)
        {
            Preconditions.Add(line);
        }
    }

    private OverlapReport OverlapsOf(Calculation calculation) =>
        overlaps.Execute([.. calculation.Plan.LoadOrder.Select(item => new LoadedSet(item.EntryId, item.Set))]);

    private static List<PlanPrecondition> OverlapLines(OverlapReport? report, int mods)
    {
        if (report is null)
        {
            return [new PlanPrecondition(StatusKind.Unchecked, Strings.Common_OverlapsNotAnalyzed)];
        }

        var pending = report.NotAnalyzed.Count;
        if (report.Overlaps.Count > 0)
        {
            List<PlanPrecondition> lines = [new PlanPrecondition(StatusKind.Prepared,
                Localized.Format(Strings.PlanReview_OverlapsChangeTheSameFiles, OverlapTexts.Mods(report.Involved.Count), OverlapTexts.Files(report.SharedPaths)))];
            if (pending > 0)
            {
                lines.Add(new PlanPrecondition(StatusKind.Unchecked, Localized.Format(Strings.PlanReview_OverlapsNotAnalyzed, OverlapTexts.Mods(pending))));
            }

            return lines;
        }

        return
        [
            (pending, report.Analyzed, mods) switch
            {
                (0, _, 0) => new PlanPrecondition(StatusKind.Applied, Strings.PlanReview_OverlapsNoneNoModsAre),
                (0, _, 1) => new PlanPrecondition(StatusKind.Applied, Strings.PlanReview_OverlapsNoneOnlyOneMod),
                (0, _, _) => new PlanPrecondition(StatusKind.Applied, Localized.Format(Strings.PlanReview_OverlapsNoneAmongTheMods, mods)),
                (_, 0, _) => new PlanPrecondition(StatusKind.Unchecked, Localized.Format(Strings.PlanReview_OverlapsNotAnalyzed2, OverlapTexts.Mods(pending))),
                _ => new PlanPrecondition(StatusKind.Unchecked, Localized.Format(Strings.PlanReview_OverlapsNotAnalyzedNoneAmong, OverlapTexts.Mods(pending))),
            },
        ];
    }

    private PlanGroup? OverlapGroup(Calculation calculation, OverlapReport report)
    {
        string Name(Guid entryId) => calculation.Names.TryGetValue(entryId, out var name) ? Localized.Format(Strings.Common_Quoted, name) : Strings.PlanReview_AMod;
        List<PlanLine> lines =
        [
            .. report.Overlaps.Select(overlap => new PlanLine(Localized.Format(Strings.PlanReview_BeatsOnItComesFirst, Name(overlap.Winner), Name(overlap.Loser), OverlapTexts.Files(overlap.Paths)))),
            .. report.NotAnalyzed.Select(set => new PlanLine(Localized.Format(Strings.PlanReview_NotAnalyzed, Name(set.EntryId), NotAnalyzedReason(calculation, set)))),
        ];
        if (lines.Count == 0)
        {
            return null;
        }

        var summary = report.Overlaps.Count == 0
            ? Localized.Format(Strings.PlanReview_NotAnalyzed2, OverlapTexts.Mods(report.NotAnalyzed.Count))
            : Localized.Format(Strings.PlanReview_Across, OverlapTexts.Files(report.SharedPaths), OverlapTexts.Mods(report.Involved.Count), (report.NotAnalyzed.Count > 0 ? Localized.Format(Strings.PlanReview_NotAnalyzed3, report.NotAnalyzed.Count) : ""));
        return new PlanGroup(OverlapsTitle, report.Overlaps.Count > 0 ? StatusKind.Prepared : StatusKind.Unchecked, lines, summary);
    }

    private string NotAnalyzedReason(Calculation calculation, NotAnalyzedSet set) =>
        calculation.Plan.LoadOrder.FirstOrDefault(item => item.EntryId == set.EntryId) is { } item
            ? OverlapTexts.WhyNotAnalyzed(set.Problem, overlapIndex.FailureOf(item.Set), isolation.IsAvailable)
            : "";

    private static PlanPrecondition GameLine(InstallationCapabilities capabilities) =>
        capabilities.Game switch
        {
            GameRunState.Closed => new PlanPrecondition(StatusKind.Applied, Strings.PlanReview_GameClosed),
            GameRunState.Running or GameRunState.Starting => new PlanPrecondition(StatusKind.Failed, Strings.Capability_LaunchGameRunning),
            GameRunState.SteamUpdating => new PlanPrecondition(StatusKind.Failed, Strings.Capability_LaunchSteamUpdating),
            _ => new PlanPrecondition(StatusKind.ReviewRequired, Strings.PlanReview_WeCannotTellWhetherDeadlock),
        };

    private static List<PlanGroup> GroupsOf(Calculation calculation)
    {
        var plan = calculation.Plan.Plan;
        var groups = new List<PlanGroup>();

        var named = calculation.Facts.Where(facts => calculation.Names.ContainsKey(facts.EntryId)).ToList();
        string Name(EntryFacts facts) => calculation.Names[facts.EntryId];
        groups.Add(new PlanGroup(Strings.PlanReview_ToAdd, StatusKind.Pending,
            [.. named.Where(facts => facts.Pending == PendingChange.Add).OrderBy(facts => Order(facts.Chosen!.Value))
                .Select(facts => new PlanLine($"{Name(facts)} · {Where(facts.Chosen!.Value)}"))]));
        groups.Add(new PlanGroup(Strings.PlanReview_ToRemove, StatusKind.Pending,
            [.. named.Where(facts => facts.Pending == PendingChange.Remove).OrderBy(facts => Order(((InGame.Applied)facts.Game).At))
                .Select(facts => new PlanLine($"{Name(facts)} · {Where(((InGame.Applied)facts.Game).At)}"))]));
        groups.Add(new PlanGroup(Strings.PlanReview_ToMove, StatusKind.Pending,
            [.. named.Where(facts => facts.Pending == PendingChange.Move).OrderBy(facts => Order(facts.Chosen!.Value))
                .Select(facts => new PlanLine(Localized.Format(Strings.PlanReview_FromTo, Name(facts), Where(((InGame.Applied)facts.Game).At), Where(facts.Chosen!.Value))))]));
        if (GlobalGroup(calculation) is { } global)
        {
            groups.Add(global);
        }

        var setAside = plan.Steps.Where(step => step.Kind == StepKind.SetAside).ToList();
        if (setAside.Count > 0)
        {
            groups.Add(new PlanGroup(Strings.Common_ChangedOutside, StatusKind.ChangedOutside,
                [.. setAside.Select(step => new PlanLine(Strings.PlanReview_ChangedOutsideFrogLockSetAside, step.From.Path))]));
        }

        if (plan.GameInfo is { } gameInfo)
        {
            var diff = DiffOf(calculation.Plan.Base.GameInfo.Span, gameInfo.Bytes);
            var unmounted = plan.Unmounted.Select(entry => entry.Value).ToHashSet(StringComparer.Ordinal);
            var change = diff.Any(line => IsMarker(line, Added)) ? Strings.PlanReview_TheFrogLockBlockIsAdded
                : diff.Any(line => IsMarker(line, Removed)) ? Strings.PlanReview_TheFrogLockBlockIsRemoved
                : unmounted.Count > 0 && diff.All(line => unmounted.Any(folder => line.Path?.EndsWith(folder, StringComparison.Ordinal) == true))
                    ? Localized.Format(Strings.PlanReview_OtherManagersStopLoading, string.Join(", ", unmounted))
                : Strings.PlanReview_TheFrogLockBlockInSearchPaths;
            groups.Add(new PlanGroup("gameinfo.gi", StatusKind.Pending, diff, change));
        }
        else if (RejectionOf(calculation) is { } rejection)
        {
            groups.Add(new PlanGroup("gameinfo.gi", StatusKind.Failed, [], FailureTexts.Cause(rejection.Detail)));
        }
        else
        {
            groups.Add(new PlanGroup("gameinfo.gi", StatusKind.Prepared, [], Strings.PlanReview_NoChanges));
        }

        if (plan.EntriesBeforeBlock.Count + plan.EntriesAfterBlock.Count > 0)
        {
            groups.Add(new PlanGroup(Strings.PlanReview_Foreign, StatusKind.Unchecked,
                [
                    .. plan.EntriesBeforeBlock.Select(entry => new PlanLine(
                        Localized.Format(Strings.PlanReview_LineOfGameinfogiLoadsBefore, entry.Line), $"{entry.Key} {entry.Value}")),
                    .. plan.EntriesAfterBlock.Select(entry => new PlanLine(
                        Localized.Format(Strings.PlanReview_LineOfGameinfogiLoadsAfter, entry.Line), $"{entry.Key} {entry.Value}")),
                ],
                (plan.EntriesBeforeBlock.Count, plan.EntriesAfterBlock.Count) switch
                {
                    (var before, 0) => Localized.Format(Strings.PlanReview_SearchPathsEntriesLoadBeforeYours, before),
                    (0, var after) => Localized.Format(Strings.PlanReview_SearchPathsEntriesLoadAfterYours, after),
                    var (before, after) => Localized.Format(Strings.PlanReview_SearchPathsEntriesBeforeAndAfterYours, before, after),
                }));
        }

        if (plan.Unmounted.Count > 0)
        {
            groups.Add(new PlanGroup(Strings.Tools_OtherManagersFolders, StatusKind.Pending,
                [.. plan.Unmounted.Select(entry => new PlanLine(Localized.Format(Strings.PlanReview_LineStopsLoading, entry.Line), $"{entry.Key} {entry.Value}"))]));
        }

        return [.. groups.Where(group => group.Lines.Count > 0 || group.Title == "gameinfo.gi" || group.Title == Strings.PlanReview_Foreign || group.Title == GlobalTitle)];
    }

    private static PlanGroup? GlobalGroup(Calculation calculation)
    {
        static bool InGlobal(EntryFacts facts) =>
            facts.Chosen?.Layer == Layer.Global || facts.Game is InGame.Applied { At.Layer: Layer.Global };

        var changes = calculation.Facts.Count(facts => InGlobal(facts) && facts.Pending is PendingChange.Add or PendingChange.Remove or PendingChange.Move);
        var sets = calculation.Plan.Global.Count;
        if (sets == 0 && changes == 0)
        {
            return null;
        }

        var count = Localized.Format(Strings.PlanReview_InFroglockglobal, sets, (sets == 1 ? Strings.PlanReview_Set : Strings.PlanReview_Sets));
        return changes == 0
            ? new PlanGroup(GlobalTitle, StatusKind.Prepared, [], Localized.Format(Strings.PlanReview_NoChangesTheSameWith, count))
            : new PlanGroup(GlobalTitle, StatusKind.Pending, [],
                string.Create(CultureInfo.InvariantCulture, $"{changes} {(changes == 1 ? Strings.PlanReview_Change : Strings.PlanReview_Changes)} · {count}"));
    }

    private static string Where(Placement at) =>
        Localized.Format(Strings.PlanReview_Position, (at.Layer == Layer.Global ? Strings.Common_Global : Strings.PlanReview_Profile), at.Position + 1);

    private static (int, int) Order(Placement at) => ((int)at.Layer, at.Position);

    private static GameInfoRejection? RejectionOf(Calculation calculation) =>
        calculation.Plan.Plan.Blockers.OfType<GameInfoRejected>().FirstOrDefault()?.Rejection;

    internal static List<PlanLine> LinesOf(IReadOnlyList<PlanBlocker> blockers, IReadOnlyList<RevisionItem> loadOrder, IReadOnlyDictionary<Guid, string> names)
    {
        var foreign = blockers.OfType<ForeignFile>().Count();
        return [.. blockers.Select(blocker => blocker is ForeignFile file && foreign > 1
            ? new PlanLine(Localized.Format(Strings.PlanReview_ForeignFilesInItsFolder, foreign), file.Path)
            : LineOf(blocker, loadOrder, names)).Distinct()];
    }

    private static bool SeveralForeignFiles(IReadOnlyList<PlanBlocker> blockers) => blockers.OfType<ForeignFile>().Skip(1).Any();

    private static PlanLine LineOf(PlanBlocker blocker, IReadOnlyList<RevisionItem> loadOrder, IReadOnlyDictionary<Guid, string> names)
    {
        string NameOf(string setId) => loadOrder.FirstOrDefault(item => item.Set.Id.ToString() == setId) is { } item
            && names.TryGetValue(item.EntryId, out var name) ? Localized.Format(Strings.Common_Quoted, name) : Strings.PlanReview_ASet;
        return blocker switch
        {
            ForeignFile foreign => new PlanLine(Strings.PlanReview_ForeignFileInItsFolder, foreign.Path),
            ApprovalRequired approval => new PlanLine(
                Localized.Format(Strings.PlanReview_HasNoValidApprovalUnder, NameOf(approval.SetId))),
            MissingFromStore missing => new PlanLine(
                Localized.Format(Strings.PlanReview_ContentOfIsMissingFrom, NameOf(missing.SetId))),
            CapacityExceeded capacity => new PlanLine(Localized.Format(Strings.PlanReview_NoMoreThanSetsFit, capacity.Capacity, (capacity.Layer == Layer.Global ? Strings.Common_Global : Strings.Common_TheProfile), capacity.Sets, capacity.Sets - capacity.Capacity)),
            UnresolvedDrift drift => new PlanLine(
                drift.Drift == FileDrift.Missing
                    ? Strings.PlanReview_FrogLockHadPlacedThisFile
                    : Strings.PlanReview_ThisFileChangedOutsideFrogLock,
                drift.Path),
            GameInfoRejected => new PlanLine(Strings.PlanReview_UnknownGameConfiguration),
            _ => new PlanLine(Strings.PlanReview_ABlockerPreventsApplyingThis),
        };
    }

    private static List<PlanLine> DiffOf(ReadOnlySpan<byte> before, byte[] after)
    {
        var old = Lines(before);
        var updated = Lines(after);
        var removed = old.Except(updated, StringComparer.Ordinal).Select(line => new PlanLine(Removed, line.Trim()));
        var added = updated.Except(old, StringComparer.Ordinal).Select(line => new PlanLine(Added, line.Trim()));
        return [.. removed, .. added];

        static string[] Lines(ReadOnlySpan<byte> text) => Encoding.UTF8.GetString(text).Split('\n').Select(line => line.TrimEnd('\r')).ToArray();
    }

    internal static string BlockedSummary(IReadOnlyList<PlanBlocker> blockers, IReadOnlyList<RevisionItem> loadOrder, IReadOnlyDictionary<Guid, string> names)
    {
        var first = LinesOf(blockers, loadOrder, names)[0];
        var kept = blockers.OfType<MissingFromStore>().Any() ? Strings.PlanReview_ProfileKept : Strings.PlanReview_KeptSafe;
        return string.Join('\n', new[] { first.Text, SeveralForeignFiles(blockers) ? null : first.Path, kept }.OfType<string>());
    }

    private static string SummaryOf(Calculation calculation)
    {
        var plan = calculation.Plan.Plan;
        if (plan.IsEmpty)
        {
            return Strings.PlanReview_EverythingIsApplied;
        }

        if (!plan.CanApply)
        {
            return BlockedSummary(plan.Blockers, calculation.Plan.LoadOrder, calculation.Names);
        }

        int Count(PendingChange change) => calculation.Facts.Count(facts => facts.Pending == change);
        var parts = new List<string>();
        if (Count(PendingChange.Add) is var add and > 0)
        {
            parts.Add(add == 1 ? Strings.PlanReview_Adds1Mod : Localized.Format(Strings.PlanReview_AddsMods, add));
        }

        if (Count(PendingChange.Remove) is var remove and > 0)
        {
            parts.Add(remove == 1 ? Strings.PlanReview_Removes1Mod : Localized.Format(Strings.PlanReview_RemovesMods, remove));
        }

        if (Count(PendingChange.Move) is var move and > 0)
        {
            parts.Add(move == 1 ? Strings.PlanReview_Moves1Mod : Localized.Format(Strings.PlanReview_MovesMods, move));
        }

        List<string> sentences = parts.Count == 0 ? [] : [Sentence(parts)];
        var gameInfo = plan.GameInfo is { } step ? DiffOf(calculation.Plan.Base.GameInfo.Span, step.Bytes) : [];
        if (TakesOutUnlisted(calculation)
            || (Count(PendingChange.Remove) == 0 && gameInfo.Any(line => IsMarker(line, Removed)) && !gameInfo.Any(line => IsMarker(line, Added))))
        {
            sentences.Add(Strings.PlanReview_TakesOutUnused);
        }

        if (calculation.Facts.Any(facts => facts is { Pending: PendingChange.None, Game: InGame.Applied { Disk: not DiskState.Matches } }))
        {
            sentences.Add(Strings.PlanReview_PutsBackFiles);
        }

        if (sentences.Count == 0 && gameInfo.Any(line => line.Text == Added
            && (line.Path!.Contains(ManagedLine, StringComparison.Ordinal) || line.Path.Contains(BlockMarker, StringComparison.Ordinal))))
        {
            sentences.Add(Strings.PlanReview_GetsTheGameReady);
        }

        if (plan.Unmounted.Count > 0)
        {
            sentences.Add(Strings.PlanReview_OtherManagersStop);
        }

        return string.Join('\n', sentences);
    }

    private static string Sentence(List<string> parts)
    {
        var sentence = parts.Count == 1 ? parts[0] : Localized.Format(Strings.PlanReview_And, string.Join(", ", parts[..^1]), parts[^1]);
        return char.ToUpperInvariant(sentence[0]) + sentence[1..] + ".";
    }

    private static bool TakesOutUnlisted(Calculation calculation)
    {
        var steps = calculation.Plan.Plan.Steps;
        var published = (calculation.Plan.Base.Manifest?.Files ?? []).ToDictionary(file => file.Path, file => file.Sha256, StringComparer.Ordinal);
        var placed = steps.Where(step => step.Kind == StepKind.Place).Select(step => step.Sha256).ToHashSet(StringComparer.Ordinal);
        return steps.Any(step => step.Kind is StepKind.Retire or StepKind.SetAside && published.TryGetValue(step.From.Path, out var sha256)
            && !placed.Contains(sha256) && !calculation.Leaving.Contains(sha256));
    }

    private static bool IsMarker(PlanLine line, string text) => line.Text == text && line.Path?.Contains(BlockMarker, StringComparison.Ordinal) == true;

    private sealed record Calculation(
        ProfilePlan Plan,
        IReadOnlyList<EntryFacts> Facts,
        IReadOnlyDictionary<Guid, string> Names,
        long Required,
        long Available,
        InstallationCapabilities Capabilities,
        IReadOnlySet<string> Leaving)
    {
        public long Missing => Math.Max(0, Required - Available);
    }
}
