using System.ComponentModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Deployment.MountWatch;
using FrogLock.Core.Settings;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;

namespace FrogLock.Desktop.Shell;

public sealed record GlobalBand(StatusTone Tone, string Text, string? ActionText = null, ICommand? Action = null);

public sealed partial class ShellViewModel : ObservableObject
{
    public static string RecoveryPendingText => Strings.Shell_AnOperationWasLeftHalffinishedApply;

    private static readonly Route?[] _destinations =
    [
        null, new ExploreRoute(), new LibraryRoute(), null, new ProfilesRoute(), new ActivityRoute(),
        null, null, null, null, new ToolsRoute(), new SettingsRoute(),
    ];

    private readonly string? _startupFailure;

    private readonly CurrentSettings? _settings;

    public ShellViewModel(INavigator navigator, GameContextViewModel context, Overlays overlays, IsolationState? isolation, string? startupFailure = null,
        CurrentSettings? settings = null)
    {
        Navigator = navigator;
        Context = context;
        Overlays = overlays;
        Isolation = isolation;
        _startupFailure = startupFailure;
        _settings = settings;
        navigator.PropertyChanged += OnNavigatorChanged;
        if (isolation is not null)
        {
            isolation.PropertyChanged += (_, _) => OnPropertyChanged(nameof(Band));
        }

        if (context.Recovery is { } recovery)
        {
            recovery.PropertyChanged += (_, _) => OnPropertyChanged(nameof(Band));
        }

        if (context.Installations is { } installations)
        {
            installations.PropertyChanged += (_, _) => OnPropertyChanged(nameof(Band));
        }

        if (context.State is { } state)
        {
            state.PropertyChanged += (_, _) =>
            {
                OnPropertyChanged(nameof(Band));
                OnPropertyChanged(nameof(AttentionCount));
                OnPropertyChanged(nameof(HasAttention));
                OnPropertyChanged(nameof(ActivityName));
                OnPropertyChanged(nameof(ToolsAttentionCount));
                OnPropertyChanged(nameof(HasToolsAttention));
                OnPropertyChanged(nameof(ToolsName));
            };
        }
    }

    public INavigator Navigator { get; }

    public GameContextViewModel Context { get; }

    public Overlays Overlays { get; }

    public IsolationState? Isolation { get; }

    public bool CanNavigate => _startupFailure is null;

    public int AttentionCount => Context.State?.Snapshot.AttentionCount ?? 0;

    public bool HasAttention => AttentionCount > 0;

    public string ActivityName => AttentionCount == 0
        ? Strings.Shell_ActivityControl5
        : Localized.Format(Strings.Shell_ActivityNeedAttentionControl5, AttentionCount);

    public int ToolsAttentionCount => Context.State?.Snapshot.GameAttentionCount ?? 0;

    public bool HasToolsAttention => ToolsAttentionCount > 0;

    public string ToolsName => ToolsAttentionCount == 0 ? Strings.Common_Tools : Localized.Format(Strings.Shell_ToolsNeedAttention, ToolsAttentionCount);

    public int DestinationIndex
    {
        get => Navigator.CurrentRoute switch
        {
            ModDetailRoute => Array.IndexOf(_destinations, new ExploreRoute()),
            OrderRoute => Array.IndexOf(_destinations, new LibraryRoute()),
            { } route => Array.IndexOf(_destinations, route),
            null => -1,
        };
        set
        {
            if (value >= 0 && value < _destinations.Length && _destinations[value] is { } route && CanNavigate)
            {
                Navigator.NavigateTo(route);
            }
        }
    }

    public GlobalBand? Band =>
        _startupFailure is not null ? new GlobalBand(StatusTone.Danger, _startupFailure)
        : Context.Recovery is { IsPending: true } ? new GlobalBand(StatusTone.Warn, RecoveryPendingText, Strings.Common_Review, OpenRecoveryCommand)
        : Isolation is { IsUnavailable: true } ? new GlobalBand(StatusTone.Danger,
            Strings.Shell_IsolationNotAvailableImportIs,
            Strings.Common_CheckNow, Isolation.CheckCommand)
        : Context.State?.Snapshot.Retired is not null ? Context.IsGameClosed
            ? new GlobalBand(StatusTone.Warn, Strings.Shell_AddonsStillRetired, Strings.Shell_RestoreAddons, Context.RestoreAddonsCommand)
            : new GlobalBand(StatusTone.Info, Strings.Shell_PlayingWithoutAddons)
        : Context.State?.Snapshot.Mounts?.Status == MountStatus.Lost ? new GlobalBand(StatusTone.Warn,
            Strings.Shell_SteamUpdatedDeadlockAndRemoved,
            Strings.Common_ReviewThePlan, OpenPlanCommand)
        : Context.State?.Snapshot.Mounts?.Status == MountStatus.OtherLibrary ? new GlobalBand(StatusTone.Warn,
            Strings.Shell_ThisInstallationHasModsFrom,
            Strings.Common_ViewForeignFiles, GoToToolsCommand)
        : Context.Recovery?.Result is { } result ? new GlobalBand(StatusTone.Info, result, Strings.Shell_GotIt, DismissRecoveryResultCommand)
        : null;

    public void Start()
    {
        if (CanNavigate)
        {
            Navigator.NavigateTo(new LibraryRoute());
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (Context.Installations is not { } installations)
        {
            return;
        }

        await installations.LoadAsync(cancellationToken);
        Context.State?.Refresh();
        var setup = _settings?.Get(SettingsRegistry.Setup) ?? SetupProgress.NotStarted;
        if (installations.Selected is null || setup is not (SetupProgress.NotStarted or SetupProgress.Finished))
        {
            Overlays.Open(new OnboardingRoute(OnboardingEntry.Resume));
        }

        await installations.PollAsync(cancellationToken);
    }

    [RelayCommand]
    private void OpenRecovery() => Overlays.Open(new RecoveryRoute());

    [RelayCommand]
    private void OpenPlan() => Overlays.Open(new PlanReviewRoute());

    [RelayCommand]
    private void DismissRecoveryResult() => Context.Recovery?.DismissResult();

    [RelayCommand(CanExecute = nameof(CanNavigate))]
    private void GoToLibrary() => Navigator.NavigateTo(new LibraryRoute());

    [RelayCommand(CanExecute = nameof(CanNavigate))]
    private void GoToExplore() => Navigator.NavigateTo(new ExploreRoute());

    [RelayCommand(CanExecute = nameof(CanNavigate))]
    private void GoToProfiles() => Navigator.NavigateTo(new ProfilesRoute());

    [RelayCommand(CanExecute = nameof(CanNavigate))]
    private void GoToActivity() => Navigator.NavigateTo(new ActivityRoute());

    [RelayCommand(CanExecute = nameof(CanNavigate))]
    private void GoToTools() => Navigator.NavigateTo(new ToolsRoute());

    [RelayCommand(CanExecute = nameof(CanNavigate))]
    private void GoToSettings() => Navigator.NavigateTo(new SettingsRoute());

    [RelayCommand(CanExecute = nameof(CanNavigate))]
    private void GoBack() => Navigator.GoBack();

    private void OnNavigatorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(INavigator.CurrentRoute))
        {
            OnPropertyChanged(nameof(DestinationIndex));
        }
    }
}
