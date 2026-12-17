using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment.ForeignContent;
using FrogLock.Core.Deployment.MountWatch;
using FrogLock.Core.Installations;
using FrogLock.Core.Settings;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Features.Settings;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Onboarding;

public sealed record InstallationCandidate(GameInstallation Installation, InstallationCapabilities Capabilities)
{
    public string Root => Installation.Root;

    public string Details => Localized.Format(Strings.Common_NativeSteamBuild, Installation.BuildId);

    public bool CanApply => Capabilities.Apply.IsAvailable;

    public StatusKind ApplyStatus => CanApply ? StatusKind.Applied : StatusKind.Failed;

    public string ApplyText => CanApply ? Strings.Common_CanApply : Strings.Common_CannotApply;

    public string ApplyReason => CapabilityTexts.Reason(Capabilities.Apply);

    public bool HasApplyReason => ApplyReason.Length > 0;

    public string AccessibleName => $"{Root}. {Details}. {ApplyText}. {ApplyReason}".TrimEnd(' ', '.') + ".";
}

public sealed record ApplyReason(bool IsBlocked, string Text)
{
    public bool IsNotice => !IsBlocked;
}

public sealed record SummaryLine(string Label, StatusKind Kind, string? State, string Detail, string? Path = null)
{
    public bool HasState => State is not null;

    public bool IsPreference => State is null;

    public bool HasNote => State is not null && Detail.Length > 0;
}

public sealed partial class OnboardingViewModel : ScreenViewModel
{
    public static string NothingFound => Strings.Onboarding_WeCouldNotFindDeadlock;

    public static IReadOnlyList<SetupProgress> Steps { get; } =
        [SetupProgress.Game, SetupProgress.CurrentState, SetupProgress.Network, SetupProgress.Preferences, SetupProgress.Summary];

    private readonly OnboardingEntry _entry;
    private readonly InstallationState _installations;
    private readonly DetectInstallations _detect;
    private readonly EvaluateCapabilities _evaluate;
    private readonly IsolationState _isolation;
    private readonly Overlays _overlays;
    private readonly INavigator _navigator;
    private readonly AppState _state;
    private readonly CurrentSettings _settings;
    private readonly UpdateSetting _update;
    private readonly CatalogAccess _access;
    private readonly ApplyWaiting _applyWaiting;
    private CancellationToken _loads;

    public OnboardingViewModel(OnboardingEntry entry, InstallationState installations, DetectInstallations detect, EvaluateCapabilities evaluate,
        IsolationState isolation, Overlays overlays, AppState state, CurrentSettings settings, UpdateSetting update, RecordConsent consent,
        CatalogAccess access, INavigator navigator, ApplyWaiting applyWaiting)
    {
        _entry = entry;
        _installations = installations;
        _detect = detect;
        _evaluate = evaluate;
        _isolation = isolation;
        _overlays = overlays;
        _navigator = navigator;
        _state = state;
        _settings = settings;
        _update = update;
        _access = access;
        _applyWaiting = applyWaiting;
        Consents = [.. DataFlowDisclosure.All.Select(disclosure => new ConsentSettingItem(disclosure, settings, consent))];
        Preferences = [SettingItems.Theme(settings, update), SettingItems.AdultContent(settings, update), SettingItems.Language(settings, update)];
        CurrentStateItems = [InstallationItem, GameInfoItem, ManagedFoldersItem, IsolationItem];
        IsolationItem.ActionText = Strings.Common_CheckNow;
        Step = FirstStep();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StepNumber), nameof(StepText), nameof(StepTitle), nameof(StepAccessibleName), nameof(IsGameStep),
        nameof(IsCurrentStateStep), nameof(IsNetworkStep), nameof(IsPreferencesStep), nameof(IsSummaryStep), nameof(IsMiddleStep), nameof(CanGoBack),
        nameof(StepMarks), nameof(StepLede), nameof(ShowsUseSelected), nameof(ShowsUseAndAllowWrites))]
    [NotifyCanExecuteChangedFor(nameof(BackCommand))]
    public partial SetupProgress Step { get; private set; }

    public bool IsInstallationOnly => _entry == OnboardingEntry.ChooseInstallation;

    public bool ShowsStepNumber => !IsInstallationOnly;

    public int StepNumber => Steps.ToList().IndexOf(Step) + 1;

    public string StepText => Localized.Format(Strings.Onboarding_StepOf, StepNumber, Steps.Count);

    public string StepTitle => Step switch
    {
        SetupProgress.Game => Strings.Onboarding_LetsFindYourDeadlockInstallation,
        SetupProgress.CurrentState => Strings.Onboarding_ThisIsWhatIsIn,
        SetupProgress.Network => Strings.Onboarding_WhatLeavesYourComputer,
        SetupProgress.Preferences => Strings.Onboarding_YourPreferences,
        _ => Strings.Onboarding_SummaryOfYourSetup,
    };

    public IReadOnlyList<bool> StepMarks => [.. Steps.Select((_, index) => index < StepNumber)];

    public string StepLede => Step switch
    {
        SetupProgress.Game => Strings.Onboarding_ChoosingItWritesNothingTo,
        SetupProgress.CurrentState => Strings.Onboarding_ItWasOnlyReadNothing,
        SetupProgress.Network => Strings.Onboarding_YourLibraryYourProfilesApplying,
        SetupProgress.Preferences => Strings.Onboarding_TheyAreSavedWhenYou,
        _ => Strings.Onboarding_NothingHasBeenWrittenTo,
    };

    public string StepAccessibleName => IsInstallationOnly ? StepTitle : $"{StepText}. {StepTitle}";

    public bool IsGameStep => Step == SetupProgress.Game;

    public bool IsCurrentStateStep => Step == SetupProgress.CurrentState;

    public bool IsNetworkStep => Step == SetupProgress.Network;

    public bool IsPreferencesStep => Step == SetupProgress.Preferences;

    public bool IsSummaryStep => Step == SetupProgress.Summary;

    public bool IsMiddleStep => Step is SetupProgress.CurrentState or SetupProgress.Network or SetupProgress.Preferences;

    public bool CanGoBack => !IsInstallationOnly && Step != SetupProgress.Game;

    [RelayCommand]
    private Task ContinueAsync() => GoToAsync(Steps[Math.Min(StepNumber, Steps.Count - 1)]);

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private Task BackAsync() => GoToAsync(Steps[Math.Max(StepNumber - 2, 0)]);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task FinishAsync()
    {
        await _update.ExecuteAsync(SettingsRegistry.Setup, SetupProgress.Finished, CancellationToken.None);
        _overlays.Close();
    }

    [RelayCommand]
    private void Skip() => _overlays.Close();

    private SetupProgress FirstStep()
    {
        var saved = _settings.Get(SettingsRegistry.Setup);
        return _entry == OnboardingEntry.Resume && _installations.Selected is not null && Steps.Contains(saved) ? saved : SetupProgress.Game;
    }

    private async Task GoToAsync(SetupProgress step)
    {
        if (!IsInstallationOnly && _settings.Get(SettingsRegistry.Setup) != SetupProgress.Finished)
        {
            await _update.ExecuteAsync(SettingsRegistry.Setup, step, CancellationToken.None);
        }

        Step = step;
        ShowStep();
    }

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        _state.PropertyChanged += OnStateChanged;
        _isolation.PropertyChanged += OnIsolationChanged;
        Loading = DetectAsync(loads);
        ShowStep();
    }

    protected override void OnDeactivated()
    {
        _state.PropertyChanged -= OnStateChanged;
        _isolation.PropertyChanged -= OnIsolationChanged;
    }

    private void ShowStep()
    {
        switch (Step)
        {
            case SetupProgress.CurrentState:
                ShowCurrentState();
                break;
            case SetupProgress.Network:
                foreach (var consent in Consents)
                {
                    consent.Refresh();
                }

                break;
            case SetupProgress.Preferences:
                foreach (var preference in Preferences)
                {
                    preference.Refresh();
                }

                break;
            case SetupProgress.Summary:
                OnPropertyChanged(nameof(Summary));
                break;
        }
    }

    private string? Current => _installations.Selected?.Installation.Root;

    public ObservableCollection<InstallationCandidate> Candidates { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UseSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(UseAndAllowWritesCommand))]
    [NotifyPropertyChangedFor(nameof(SelectedReason), nameof(AsksForWrites), nameof(ShowsUseSelected), nameof(ShowsUseAndAllowWrites))]
    public partial InstallationCandidate? SelectedCandidate { get; set; }

    public ApplyReason? SelectedReason => !AsksForWrites && SelectedCandidate is { HasApplyReason: true } candidate
        ? new ApplyReason(!candidate.CanApply, candidate.ApplyReason)
        : null;

    public bool AsksForWrites => _installations.Writes is null
        && SelectedCandidate?.Capabilities.Apply.Reason is CapabilityReason.RealInstallationPending or CapabilityReason.SteamLibrariesUnknown;

    public bool ShowsUseSelected => IsGameStep && !AsksForWrites;

    public bool ShowsUseAndAllowWrites => IsGameStep && AsksForWrites;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNothingFound))]
    public partial bool IsDetecting { get; private set; }

    [ObservableProperty]
    public partial string? Rejection { get; private set; }

    public bool IsNothingFound => !IsDetecting && Candidates.Count == 0;

    public string? CurrentPath => Current;

    public string? IsolationNotice => _isolation.IsUnavailable
        ? Strings.Onboarding_PackageIsolationDidNotPass
        : null;

    public Func<CancellationToken, Task<string?>>? PickFolder { get; set; }

    internal Task Loading { get; private set; } = Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(HasSelection), AllowConcurrentExecutions = false)]
    private Task UseSelectedAsync() => SelectedCandidate!.Root == Current && !IsInstallationOnly
        ? GoToAsync(SetupProgress.CurrentState)
        : SelectAsync(SelectedCandidate.Root);

    private bool HasSelection() => SelectedCandidate is not null;

    [RelayCommand(CanExecute = nameof(HasSelection), AllowConcurrentExecutions = false)]
    private async Task UseAndAllowWritesAsync()
    {
        await _installations.DecideWritesAsync(granted: true, _loads);
        OnPropertyChanged(nameof(AsksForWrites));
        OnPropertyChanged(nameof(SelectedReason));
        OnPropertyChanged(nameof(ShowsUseSelected));
        OnPropertyChanged(nameof(ShowsUseAndAllowWrites));
        await UseSelectedAsync();
        await _applyWaiting.ExecuteAsync();
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ChooseFolderAsync()
    {
        if (PickFolder is null || await PickFolder(_loads) is not { } folder)
        {
            return;
        }

        await SelectAsync(folder);
    }

    private async Task SelectAsync(string folder)
    {
        Rejection = null;
        switch (await _installations.SelectAsync(folder, _loads))
        {
            case InstallationRejected rejected:
                Rejection = CapabilityTexts.Reason(rejected.Reason, rejected.Detail, rejected.Cause);
                break;
            default:
                OnPropertyChanged(nameof(CurrentPath));
                if (IsInstallationOnly)
                {
                    _overlays.Close();
                }
                else
                {
                    await GoToAsync(SetupProgress.CurrentState);
                }

                break;
        }
    }

    private async Task DetectAsync(CancellationToken cancellationToken)
    {
        IsDetecting = true;
        try
        {
            var current = _installations.Selected?.Installation;
            var candidates = await Task.Run(() =>
            {
                var detected = _detect.Execute().Installations.OrderByDescending(installation => installation.BuildId).ToList();
                if (current is not null && detected.All(installation => installation.Root != current.Root))
                {
                    detected.Insert(0, current);
                }

                return detected.Select(installation => new InstallationCandidate(installation, _evaluate.Execute(installation))).ToList();
            }, cancellationToken);
            Candidates.Clear();
            foreach (var candidate in candidates)
            {
                Candidates.Add(candidate);
            }

            SelectedCandidate = Candidates.FirstOrDefault(candidate => candidate.Root == Current) ?? Candidates.FirstOrDefault();
        }
        finally
        {
            IsDetecting = false;
        }
    }

    public StatusSettingItem InstallationItem { get; } = SettingItems.Installation();

    public StatusSettingItem GameInfoItem { get; } = new(SettingsSection.Game, "gameinfo.gi",
        Strings.Onboarding_FrogLockOnlyTouchesItsOwn, "");

    public StatusSettingItem ManagedFoldersItem { get; } = new(SettingsSection.Game, Strings.Onboarding_FrogLockFolders,
        Strings.Onboarding_TheFroglockFoldersInGamecitadel, "");

    public StatusSettingItem IsolationItem { get; } = SettingItems.Isolation();

    [ObservableProperty]
    public partial ApplyReason? InstallationReason { get; private set; }

    public IReadOnlyList<SettingItem> CurrentStateItems { get; }

    [RelayCommand]
    private void OpenForeignFiles()
    {
        _overlays.Close();
        _navigator.NavigateTo(new ToolsRoute());
    }

    private void ShowCurrentState()
    {
        SettingItems.ShowInstallation(InstallationItem, _installations);
        InstallationReason = InstallationItem.Notice is { } notice
            ? new ApplyReason(!_installations.Capabilities.Apply.IsAvailable, notice)
            : null;
        ShowIsolation();
        var snapshot = _state.Snapshot;
        if (_installations.Selected is null)
        {
            GameInfoItem.SetPill(StatusKind.Prepared, Strings.Common_NoInstallation);
            GameInfoItem.Detail = Strings.Onboarding_ChooseAnInstallationInStep;
            ManagedFoldersItem.SetPill(StatusKind.Prepared, Strings.Common_NoInstallation);
            ManagedFoldersItem.Detail = null;
            return;
        }

        if (snapshot.Observed is not { } observed || snapshot.Mounts is not { } mounts)
        {
            GameInfoItem.SetPill(StatusKind.Unchecked, Strings.Common_NotChecked2);
            GameInfoItem.Detail = Strings.Onboarding_ReadingTheInstallationIfIt;
            ManagedFoldersItem.SetPill(StatusKind.Unchecked, Strings.Common_NotChecked2);
            ManagedFoldersItem.Detail = null;
            return;
        }

        (StatusKind, string, string) gameInfo = mounts.Status switch
        {
            MountStatus.Unreadable => (StatusKind.Failed, Strings.Onboarding_NotRecognized,
                Strings.Onboarding_WeDoNotRecognizeThe),
            MountStatus.Lost => (StatusKind.MissingFromGame, Strings.Onboarding_FrogLockPathsMissing,
                Strings.Onboarding_TheFrogLockBlockDoesNot),
            MountStatus.OtherLibrary => (StatusKind.ChangedOutside, Strings.Onboarding_ModsFromAnotherLibrary,
                Strings.Onboarding_ThisInstallationHasModsFrom),
            _ when mounts.Mounted.Count == 0 => (StatusKind.Prepared, Strings.Onboarding_RecognizedNoFrogLockBlock,
                Strings.Onboarding_ItWillBeAddedThe),
            _ => (StatusKind.Applied, Strings.Onboarding_RecognizedWithTheFrogLockBlock,
                Localized.Format(Strings.Onboarding_TheBlockMountsFoldersThe, mounts.Mounted.Count)),
        };
        GameInfoItem.SetPill(gameInfo.Item1, gameInfo.Item2);
        GameInfoItem.Detail = gameInfo.Item3;

        var foreign = ScanForeignContent.Execute(observed);
        if (foreign.Count == 0)
        {
            ManagedFoldersItem.SetPill(StatusKind.Applied, Strings.Onboarding_NoForeignFiles);
            ManagedFoldersItem.Action = null;
            ManagedFoldersItem.Detail = null;
        }
        else
        {
            ManagedFoldersItem.SetPill(StatusKind.ChangedOutside, Localized.Format(Strings.Onboarding_ForeignFiles, foreign.Count));
            ManagedFoldersItem.Detail = Strings.Onboarding_FrogLockDidNotPlaceThem;
            ManagedFoldersItem.ActionText = Strings.Common_ViewForeignFiles;
            ManagedFoldersItem.Action = OpenForeignFilesCommand;
        }
    }

    public IReadOnlyList<ConsentSettingItem> Consents { get; }

    public string ProviderNotice => _access.IsSample
        ? Strings.Onboarding_SampleDataExploreShowsSynthetic
        : Strings.Onboarding_GameBananaCatalogAndImages;

    public bool IsSampleProvider => _access.IsSample;

    [ObservableProperty]
    public partial bool ShowsWhatIsSent { get; set; }

    public static string WhatTheSiteSees => Strings.Onboarding_WhatTheSiteSees;

    public static string TelemetryTitle => Strings.Onboarding_NoTelemetry;

    public static string TelemetryText => Strings.Onboarding_TelemetryNoneFrogLockDoesNot;

    public IReadOnlyList<ChoiceSettingItem> Preferences { get; }

    public IReadOnlyList<SummaryLine> Summary
    {
        get
        {
            var lines = new List<SummaryLine>();
            if (_installations.Selected is { } selected)
            {
                var apply = _installations.Capabilities.Apply;
                lines.Add(apply.IsAvailable
                    ? new SummaryLine(Strings.Onboarding_Installation, StatusKind.Applied, Strings.Common_CanApply, "", selected.Installation.Root)
                    : new SummaryLine(Strings.Onboarding_Installation, StatusKind.Failed, Strings.Common_CannotApply, CapabilityTexts.Reason(apply), selected.Installation.Root));
            }
            else
            {
                lines.Add(new SummaryLine(Strings.Onboarding_Installation, StatusKind.Prepared, Strings.Common_NoInstallation, Strings.Onboarding_TheLibraryStaysReadonly));
            }

            lines.Add(_isolation.Status switch
            {
                null => new SummaryLine(Strings.Onboarding_Isolation, StatusKind.Unchecked, Strings.Common_NotChecked2, Strings.Onboarding_ImportingWaitsUntilItIs),
                { Availability: Core.Inspection.IsolationAvailability.Available } status =>
                    new SummaryLine(Strings.Onboarding_Isolation, StatusKind.Applied, Strings.Common_Verified, $"{Formats.LongDate(status.CheckedAt)}, {Formats.Time(status.CheckedAt)}"),
                _ => new SummaryLine(Strings.Onboarding_Isolation, StatusKind.Failed, Strings.Common_NotAvailable, Strings.Onboarding_ImportingIsTurnedOffUntil),
            });
            foreach (var consent in Consents)
            {
                lines.Add(new SummaryLine(consent.Title, consent.DecisionKind, consent.DecisionText, ""));
            }

            foreach (var preference in Preferences)
            {
                lines.Add(new SummaryLine(preference.Title, StatusKind.Prepared, null,
                    preference.Pending is { } pending ? $"{preference.Selected?.Text}. {pending}" : preference.Selected?.Text ?? ""));
            }

            return lines;
        }
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.Snapshot) && Step == SetupProgress.CurrentState)
        {
            ShowCurrentState();
        }
    }

    private void OnIsolationChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(IsolationNotice));
        ShowIsolation();
    }

    private void ShowIsolation()
    {
        SettingItems.ShowIsolation(IsolationItem, _isolation);
        if (_isolation is { IsChecking: false, Status: { Availability: Core.Inspection.IsolationAvailability.Available } status })
        {
            IsolationItem.Detail = $"{Formats.LongDate(status.CheckedAt)}, {Formats.Time(status.CheckedAt)}";
        }
    }
}
