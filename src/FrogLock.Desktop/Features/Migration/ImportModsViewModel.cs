using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Common;
using FrogLock.Core.Inspection;
using FrogLock.Core.Migration;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Migration;

public enum ImportWindow
{
    Looking,
    Choosing,
    Importing,
    Done,

    Nothing,

    Blocked,
}

public sealed partial class ImportModsViewModel(ImportModsRoute route, MigrationState migration, IsolationState isolation, InstallationState installations,
    AppState state, Overlays overlays, TimeProvider time) : ScreenViewModel
{
    public const int ShownMods = 8;

    public const int ShownProfiles = 6;

    private CancellationToken _loads;
    private ImportPreview _preview = ImportPreview.Nothing;
    private ImportOrder? _order;
    private ImportOutcome? _outcome;

    public override bool FillsWindow => true;

    internal Task Loading { get; private set; } = Task.CompletedTask;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLooking), nameof(IsChoosing), nameof(IsImporting), nameof(IsDone), nameof(IsBlocked), nameof(IsNothing), nameof(ShowsPreview),
        nameof(ShowsLoadsAlone), nameof(ShowsLeave), nameof(ShowsFinish), nameof(Title), nameof(Lede))]
    [NotifyCanExecuteChangedFor(nameof(BringCommand))]
    public partial ImportWindow Window { get; private set; }

    public bool IsLooking => Window == ImportWindow.Looking;

    public bool IsChoosing => Window == ImportWindow.Choosing;

    public bool IsImporting => Window == ImportWindow.Importing;

    public bool IsDone => Window == ImportWindow.Done;

    public bool IsNothing => Window == ImportWindow.Nothing;

    public bool IsBlocked => Window == ImportWindow.Blocked;

    public bool ShowsPreview => IsChoosing || IsImporting || (IsDone && Arrived > 0);

    public bool ShowsLoadsAlone => IsChoosing || (IsNothing && route.IsFirstTime);

    public bool ShowsLeave => IsLooking || IsChoosing || IsBlocked;

    public bool ShowsFinish => IsDone || IsNothing;

    public string LeaveText => route.IsFirstTime ? Strings.Migration_StartFresh : Strings.Common_Cancel;

    public string FinishText => route.IsFirstTime ? Strings.Migration_Enter : Strings.Common_Close;

    public string Title => Window switch
    {
        ImportWindow.Importing => Strings.Migration_ImportingTitle,
        ImportWindow.Nothing => Strings.Migration_NothingTitle,
        ImportWindow.Done => Arrived == 0 ? Strings.Migration_DoneNoneTitle : MigrationTexts.Counted(Arrived, Strings.Migration_DoneTitleOne, Strings.Migration_DoneTitle),
        _ => Strings.Migration_Title,
    };

    public string Lede => Window switch
    {
        ImportWindow.Looking => Strings.Migration_LookingLede,
        ImportWindow.Choosing => Strings.Migration_Lede,
        ImportWindow.Importing => Strings.Migration_ImportingLede,
        ImportWindow.Nothing => _preview.Mods.Count == 0 ? Strings.Migration_NothingLede : Strings.Migration_NothingUsableLede,
        ImportWindow.Done => Arrived == 0 ? Strings.Migration_DoneNoneLede : Strings.Migration_DoneLede,
        _ => Problem ?? "",
    };

    [ObservableProperty]
    public partial IReadOnlyList<SourceChoice> Sources { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<string> Notes { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Lede), nameof(Notice))]
    public partial string? Problem { get; private set; }

    public string? Notice => IsChoosing ? Problem : null;

    private int Total => _order?.Mods.Count ?? 0;

    public string BringText => Total == 0 ? Strings.Migration_ChooseSources : MigrationTexts.Counted(Total, Strings.Migration_BringOne, Strings.Migration_Bring);

    public string PreviewTitle => IsDone ? Strings.Migration_Arrived : Strings.Migration_Arriving;

    [ObservableProperty]
    public partial string PreviewSummary { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<ModLine> Mods { get; private set; } = [];

    [ObservableProperty]
    public partial string? MoreMods { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProfiles))]
    public partial IReadOnlyList<ProfileLine> Profiles { get; private set; } = [];

    [ObservableProperty]
    public partial string? MoreProfiles { get; private set; }

    public bool HasProfiles => Profiles.Count > 0;

    [ObservableProperty]
    public partial IReadOnlyList<ImportStep> Steps { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(Lede), nameof(ShowsPreview))]
    public partial int Arrived { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFailures), nameof(FailuresTitle))]
    public partial IReadOnlyList<FailedLine> Failures { get; private set; } = [];

    public bool HasFailures => Failures.Count > 0;

    public string FailuresTitle => MigrationTexts.Counted(Failures.Count, Strings.Migration_OneFailed, Strings.Migration_Failed);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOriginals))]
    [NotifyCanExecuteChangedFor(nameof(RemoveOriginalsCommand))]
    public partial OriginalsNotice? Originals { get; private set; }

    public bool HasOriginals => Originals is not null;

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        migration.PropertyChanged += OnMigrationChanged;
        isolation.PropertyChanged += OnIsolationChanged;
        if (migration.Run is { } run)
        {
            Show(run);
        }
        else
        {
            Loading = LookAsync();
        }
    }

    protected override void OnDeactivated()
    {
        migration.PropertyChanged -= OnMigrationChanged;
        isolation.PropertyChanged -= OnIsolationChanged;
        if (IsDone)
        {
            migration.Forget();
        }
    }

    [RelayCommand(CanExecute = nameof(CanBring), AllowConcurrentExecutions = false)]
    private Task BringAsync() => migration.StartAsync(_preview, ChosenSources(), _order!, EmptyProfile());

    private bool CanBring() => IsChoosing && Total > 0;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task LeaveAsync()
    {
        overlays.Close();
        if (route.IsFirstTime)
        {
            await migration.StartFreshAsync();
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task CancelImportAsync() => migration.CancelAsync();

    [RelayCommand(CanExecute = nameof(CanRemoveOriginals), AllowConcurrentExecutions = false)]
    private Task RemoveOriginalsAsync() => migration.RemoveOriginalsAsync();

    private bool CanRemoveOriginals() => Originals is { CanRemove: true };

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task FinishAsync()
    {
        var answers = IsNothing && route.IsFirstTime;
        overlays.Close();
        if (answers)
        {
            await migration.StartFreshAsync();
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task RetryAsync()
    {
        if (isolation.IsUnavailable)
        {
            await isolation.CheckCommand.ExecuteAsync(null);
        }

        if (IsBlocked)
        {
            Loading = LookAsync();
        }

        await Loading;
    }

    private async Task LookAsync()
    {
        Window = ImportWindow.Looking;
        Problem = null;
        if (!isolation.IsAvailable)
        {
            if (isolation.IsUnavailable)
            {
                Block(isolation.ImportBlockedReason);
            }

            return;
        }

        try
        {
            Show(await migration.LookAsync(_loads), null);
        }
        catch (OperationCanceledException) when (_loads.IsCancellationRequested)
        {
        }
        catch (IsolationUnavailableException)
        {
            Block(isolation.ImportBlockedReason ?? Strings.Shell_ImportIsTurnedOffIsolation);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or FailureException)
        {
            Block(Localized.Format(Strings.Migration_CouldNotLook, FailureTexts.Of(exception)));
        }
    }

    private void Block(string? reason)
    {
        Problem = reason;
        Window = ImportWindow.Blocked;
    }

    private void Show(ImportPreview preview, IReadOnlySet<ModManager?>? chosen)
    {
        _preview = preview;
        Sources = [.. preview.Sources.Where(source => source.Mods > 0).Select(source => new SourceChoice(source, ShowChosen) { IsChosen = chosen?.Contains(source.Manager) != false })];
        Notes = NotesOf(preview);
        ShowChosen();
        Window = preview.HasMods ? ImportWindow.Choosing : ImportWindow.Nothing;
    }

    private static IReadOnlyList<string> NotesOf(ImportPreview preview)
    {
        var refused = preview.Mods.Where(mod => !mod.CanImport).Select(mod => mod.Name).ToList();
        return
        [
            .. preview.Sources.Where(source => source.NotRead).Select(source => Localized.Format(Strings.Migration_NotRead, MigrationTexts.NameOf(source.Manager))),
            .. preview.Sources.Where(source => source.Missing > 0).Select(source =>
                Localized.Format(source.Missing == 1 ? Strings.Migration_OneMissing : Strings.Migration_Missing, source.Missing, MigrationTexts.NameOf(source.Manager))),
            .. refused.Count == 0 ? Array.Empty<string>()
                : [Localized.Format(refused.Count == 1 ? Strings.Migration_OneRefused : Strings.Migration_Refused, refused.Count, MigrationTexts.Names(refused))],
        ];
    }

    private HashSet<ModManager?> ChosenSources() => [.. Sources.Where(source => source.IsChosen).Select(source => source.Manager)];

    private void ShowChosen()
    {
        var chosen = ChosenSources();
        _order = ImportOrder.Of(_preview, chosen, time);
        ShowPreview(chosen, _order, [], []);
        ShowProfiles(ProfilesOf(_order, EmptyProfile()));
        OnPropertyChanged(nameof(BringText));
        BringCommand.NotifyCanExecuteChanged();
    }

    private void ShowPreview(IReadOnlySet<ModManager?> chosen, ImportOrder order, IReadOnlyList<ImportFailure> failed, HashSet<Guid> review)
    {
        var ids = order.Mods.Select(mod => mod.Id).Except(failed.Select(failure => failure.Mod)).ToHashSet();
        List<FoundMod> mods = [.. _preview.Mods.Where(mod => ids.Contains(mod.Id))];
        Mods = [.. mods.Take(ShownMods).Select(mod => new ModLine(MigrationTexts.OneLine(mod.Name), SourceOf(mod, chosen), mod.IsLoaded && !review.Contains(mod.Id), mod.Item is null))];
        MoreMods = mods.Count > ShownMods ? Localized.Format(Strings.Migration_AndMore, mods.Count - ShownMods) : null;
        var repeated = mods.Count(mod => chosen.Count(mod.IsFrom) > 1);
        PreviewSummary = mods.Count == 0 ? Strings.Migration_NothingChosen
            : repeated == 0 ? MigrationTexts.Mods(mods.Count)
            : Localized.Format(repeated == 1 ? Strings.Migration_OneRepeated : Strings.Migration_Repeated, MigrationTexts.Mods(mods.Count), repeated);
    }

    private void ShowProfiles(List<(string Name, int Mods)> profiles)
    {
        Profiles = [.. profiles.Take(ShownProfiles).Select(profile => new ProfileLine(MigrationTexts.OneLine(profile.Name),
            MigrationTexts.Counted(profile.Mods, Strings.Shell_OneModChosen, Strings.Shell_ModsChosen)))];
        MoreProfiles = profiles.Count > ShownProfiles ? Localized.Format(Strings.Migration_AndMore, profiles.Count - ShownProfiles) : null;
    }

    private static string SourceOf(FoundMod mod, IReadOnlySet<ModManager?> chosen) => mod.Manager is { } manager && chosen.Contains(manager) ? MigrationTexts.NameOf(manager)
        : mod.AlsoIn.Where(other => chosen.Contains(other)).Select(other => MigrationTexts.NameOf(other)).FirstOrDefault() ?? Strings.Migration_LooseFile;

    private Guid? EmptyProfile() => state.Snapshot is { Chosen: { } chosen } snapshot && snapshot.ModCounts.GetValueOrDefault(chosen.Id) == 0 ? chosen.Id : null;

    private List<(string Name, int Mods)> ProfilesOf(ImportOrder order, Guid? loadedInto) =>
    [
        .. order.LoadedProfile is { } loaded
            ? [(state.Snapshot.Profiles.FirstOrDefault(profile => profile.Id == loadedInto)?.Name ?? loaded.Name, loaded.Mods.Count)]
            : Array.Empty<(string, int)>(),
        .. order.Profiles.Select(created => (created.Name, created.Mods.Count)),
    ];

    private List<(string Name, int Mods)> SavedProfiles(ImportRun run)
    {
        var snapshot = state.Snapshot;
        Guid?[] ids = [run.Order.LoadedProfile is null ? null : run.LoadedInto, run.Order.LoadedProfile?.Id, .. run.Order.Profiles.Select(profile => (Guid?)profile.Id)];
        return [.. ids.Select(id => snapshot.Profiles.FirstOrDefault(profile => profile.Id == id)).OfType<Core.Profiles.Profile>()
            .Select(profile => (profile.Name, Mods: snapshot.ModCounts.GetValueOrDefault(profile.Id))).Where(profile => profile.Mods > 0)];
    }

    private void Show(ImportRun run)
    {
        if (run.Stage is ImportStage.Failed or ImportStage.Cancelled)
        {
            migration.Forget();
            Show(run.Preview, run.Chosen);
            Problem = run.Stage == ImportStage.Cancelled ? Strings.Migration_Cancelled
                : Localized.Format(Strings.Migration_Stopped, run.Failure is { } failure ? FailureTexts.Of(failure) : Strings.Activity_FailedWithNoRecordedReason);
            return;
        }

        Problem = null;
        if (IsDone && run.Outcome == _outcome)
        {
            Originals = OriginalsOf(run);
        }
        else if (run is { Stage: ImportStage.Done, Outcome: { } outcome })
        {
            _outcome = outcome;
            var review = ReviewOf(run.Order);
            _preview = run.Preview;
            ShowPreview(run.Chosen, run.Order, outcome.Failed, review);
            ShowProfiles(SavedProfiles(run));
            Failures = [.. outcome.Failed.Select(failure => new FailedLine(MigrationTexts.OneLine(failure.Name), FailureTexts.Of(failure.Reason)))];
            Notes = DoneNotes(outcome, review.Count);
            Originals = OriginalsOf(run);
            Arrived = outcome.Mods;
            Window = ImportWindow.Done;
        }
        else
        {
            if (!IsImporting)
            {
                _preview = run.Preview;
                ShowPreview(run.Chosen, run.Order, [], []);
                ShowProfiles(ProfilesOf(run.Order, run.LoadedInto));
            }

            Steps = StepsOf(run);
            Window = ImportWindow.Importing;
        }

        OnPropertyChanged(nameof(PreviewTitle));
    }

    private HashSet<Guid> ReviewOf(ImportOrder order)
    {
        var ids = order.Mods.Select(mod => mod.Id).ToHashSet();
        return [.. state.Snapshot.ReviewRequired.Select(entry => entry.Id).Where(ids.Contains)];
    }

    private OriginalsNotice? OriginalsOf(ImportRun run) =>
        run.Originals.Count == 0 || run.Installation != installations.InstallationId || !ApplyChosen.CanReachTheGame(installations.Capabilities.Apply) ? null
        : new OriginalsNotice(run.Originals, run.Removal);

    private static IReadOnlyList<string> DoneNotes(ImportOutcome outcome, int review) =>
    [
        .. outcome.Already == 0 ? Array.Empty<string>() : [MigrationTexts.Counted(outcome.Already, Strings.Migration_OneAlready, Strings.Migration_Already)],
        .. review == 0 ? Array.Empty<string>() : [MigrationTexts.Counted(review, Strings.Migration_OneToReview, Strings.Migration_ToReview)],
    ];

    private List<ImportStep> StepsOf(ImportRun run)
    {
        var total = run.Order.Mods.Count;
        var copied = run.Stage != ImportStage.Copying || run.Completed >= total;
        var applying = run.Stage == ImportStage.Applying;
        var done = copied ? total : (int)run.Completed;
        List<ImportStep> steps =
        [
            new(Strings.Migration_StepCopy, Localized.Format(Strings.Activity_Of, done, total), (double)done / Math.Max(1, total), copied, !copied),
        ];
        if (ProfilesOf(run.Order, run.LoadedInto).Count is > 0 and var profiles)
        {
            steps.Add(new ImportStep(MigrationTexts.Counted(profiles, Strings.Migration_StepOneProfile, Strings.Migration_StepProfiles), null, null, copied, false));
        }

        if ((run.Order.Loaded.Count > 0 || state.Snapshot.Plan is { Items.Count: > 0 }) && ApplyChosen.CanReachTheGame(installations.Capabilities.Apply))
        {
            steps.Add(new ImportStep(Strings.Migration_StepLoadsAlone, null, null, false, applying));
        }

        return steps;
    }

    private void OnMigrationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MigrationState.Run) && migration.Run is { } run)
        {
            Show(run);
        }
    }

    private void OnIsolationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IsolationState.Status) && (IsLooking || IsBlocked) && Loading.IsCompleted)
        {
            Loading = LookAsync();
        }
    }
}
