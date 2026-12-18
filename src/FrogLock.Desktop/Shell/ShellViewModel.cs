using System.ComponentModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Deployment.MountWatch;
using FrogLock.Core.Operations;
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

    private TaskCompletionSource _watchAgain = new();
    private CancellationTokenSource? _watching;
    private bool _wasIdle;

    public ShellViewModel(INavigator navigator, GameContextViewModel context, Overlays overlays, IsolationState? isolation, string? startupFailure = null,
        CurrentSettings? settings = null, AppUpdateState? appUpdate = null)
    {
        Navigator = navigator;
        Context = context;
        Overlays = overlays;
        Isolation = isolation;
        _startupFailure = startupFailure;
        _settings = settings;
        AppUpdate = appUpdate;
        if (appUpdate is not null)
        {
            appUpdate.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(AppUpdateState.HasUpdate) or nameof(AppUpdateState.Last) or nameof(AppUpdateState.Phase))
                {
                    OnPropertyChanged(nameof(HasAppUpdate));
                    OnPropertyChanged(nameof(AppUpdateVersion));
                    OnPropertyChanged(nameof(AppUpdateName));
                }
            };
            context.PropertyChanged += (_, _) => appUpdate.GateChanged();
        }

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
                FollowBackgroundWork();
            };
        }
    }

    public event Action? BackgroundWorkFinished;

    public bool IsInBackground { get; private set; }

    public INavigator Navigator { get; }

    public GameContextViewModel Context { get; }

    public Overlays Overlays { get; }

    public IsolationState? Isolation { get; }

    public AppUpdateState? AppUpdate { get; }

    public bool HasAppUpdate => AppUpdate is { HasUpdate: true };

    public string? AppUpdateVersion => AppUpdate?.Available?.Version.Text;

    public string AppUpdateName => Localized.Format(Strings.AppUpdate_SidebarName, AppUpdateVersion ?? "");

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
            ModDetailRoute or CollectionRoute => Array.IndexOf(_destinations, new ExploreRoute()),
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

    public void ReturnToDestination()
    {
        if (DestinationIndex is var index && index >= 0 && _destinations[index] is { } route && CanNavigate)
        {
            Navigator.ReturnTo(route);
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
        OfferSetup(installations);
        for (var resumed = false; ; resumed = true)
        {
            if (!WatchesGame)
            {
                await _watchAgain.Task.WaitAsync(cancellationToken);
            }

            using var watching = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _watching = watching;
            try
            {
                if (resumed)
                {
                    await installations.EvaluateAsync(watching.Token);
                }

                await installations.PollAsync(watching.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
            }
            finally
            {
                _watching = null;
            }
        }
    }

    public void EnterBackground()
    {
        IsInBackground = true;
        _wasIdle = IsIdle;
        Overlays.Close();
        Navigator.Suspend();
        FollowBackgroundWork();
    }

    public void LeaveBackground()
    {
        IsInBackground = false;
        FollowBackgroundWork();
        Navigator.Reactivate();
        if (Context.Installations is { IsLoaded: true } installations)
        {
            OfferSetup(installations);
            Context.State?.Refresh();
        }
    }

    private bool WatchesGame => !IsInBackground || (Context.State is { } state
        && (state.Snapshot.Retired is not null
            || state.Snapshot.Unfinished.Any(operation => operation.Kind == OperationKind.Launch || operation.Kind == OperationKind.Remount)));

    private bool IsIdle => IsInBackground && !WatchesGame && Context.State is not { Snapshot.Unfinished.Count: > 0 };

    private void FollowBackgroundWork()
    {
        if (!WatchesGame)
        {
            _watching?.Cancel();
        }
        else if (_watching is null)
        {
            var again = _watchAgain;
            _watchAgain = new TaskCompletionSource();
            again.TrySetResult();
        }

        var finished = IsIdle && !_wasIdle;
        _wasIdle = IsIdle;
        if (finished)
        {
            BackgroundWorkFinished?.Invoke();
        }
    }

    private void OfferSetup(InstallationState installations)
    {
        var setup = _settings?.Get(SettingsRegistry.Setup) ?? SetupProgress.NotStarted;
        if (installations.Selected is null || setup is not (SetupProgress.NotStarted or SetupProgress.Finished))
        {
            Overlays.Open(new OnboardingRoute(OnboardingEntry.Resume));
        }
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
    private void OpenAppUpdate()
    {
        Navigator.NavigateTo(new SettingsRoute());
        if (Navigator.Current is Features.Settings.SettingsViewModel settings)
        {
            settings.ShowSection(Features.Settings.SettingsSection.Updates);
        }
    }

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
