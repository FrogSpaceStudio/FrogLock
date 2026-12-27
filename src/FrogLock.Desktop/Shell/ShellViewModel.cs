using System.ComponentModel;
using System.Windows.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Deployment.MountWatch;
using FrogLock.Core.Operations;
using FrogLock.Core.Settings;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Config;
using FrogLock.Desktop.Features.Migration;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;

namespace FrogLock.Desktop.Shell;

public sealed record GlobalBand(StatusTone Tone, string Text, string? ActionText = null, ICommand? Action = null);

public sealed partial class ShellViewModel : ObservableObject
{
    public static string RecoveryPendingText => Strings.Shell_AnOperationWasLeftHalffinishedApply;

    private static readonly Route?[] _destinations =
    [
        new HomeRoute(), new ExploreRoute(), new LibraryRoute(), new ProfilesRoute(), new ActivityRoute(),
        new StatsRoute(), null, new ConfigRoute(), new ToolsRoute(), new SettingsRoute(),
    ];

    private readonly string? _startupFailure;

    private readonly CurrentSettings? _settings;

    private readonly MigrationState? _migration;

    private readonly ApplyWhenReady? _restore;

    private bool _offersSetup;

    private bool _importOffered;

    private TaskCompletionSource _watchAgain = new();
    private CancellationTokenSource? _watching;
    private bool _wasIdle;

    public ShellViewModel(INavigator navigator, GameContextViewModel context, Overlays overlays, IsolationState? isolation, string? startupFailure = null,
        CurrentSettings? settings = null, AppUpdateState? appUpdate = null, MigrationState? migration = null,
        ApplyWhenReady? restore = null)
    {
        Navigator = navigator;
        Context = context;
        Overlays = overlays;
        Isolation = isolation;
        _startupFailure = startupFailure;
        _settings = settings;
        _migration = migration;
        _restore = restore;
        if (restore is not null)
        {
            restore.Changed += () => OnPropertyChanged(nameof(Band));
        }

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
        overlays.PropertyChanged += (_, _) =>
        {
            _importOffered |= overlays.Current is ImportModsViewModel;
            OfferImport();
        };
        if (isolation is not null)
        {
            isolation.PropertyChanged += (_, _) =>
            {
                OnPropertyChanged(nameof(Band));
                OfferImport();
            };
        }

        if (context.Recovery is { } recovery)
        {
            recovery.PropertyChanged += (_, _) => OnPropertyChanged(nameof(Band));
        }

        if (context.Installations is { } installations)
        {
            installations.PropertyChanged += (_, e) =>
            {
                OnPropertyChanged(nameof(Band));
                if (e.PropertyName == nameof(InstallationState.Selected) && _offersSetup && !IsInBackground)
                {
                    _importOffered = false;
                    Dispatcher.UIThread.Post(() => OfferSetup(installations));
                }
            };
        }

        if (context.ConVars is { } conVars)
        {
            conVars.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ConVarsState.Saving))
                {
                    FollowBackgroundWork();
                }
            };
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
                OnPropertyChanged(nameof(DestinationIndex));
                FollowBackgroundWork();
            };
        }
    }

    public event Action? BackgroundWorkFinished;

    internal Task Offering { get; private set; } = Task.CompletedTask;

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
            ToolsRoute when !HasToolsAttention => Array.IndexOf(_destinations, new SettingsRoute()),
            { } route => Array.IndexOf(_destinations, route.Destination),
            null => -1,
        };
        set
        {
            if (value >= 0 && value < _destinations.Length && _destinations[value] is { } route && CanNavigate)
            {
                Navigator.ResumeAt(route);
            }
        }
    }

    public void ReturnToStart()
    {
        if (CanNavigate && Navigator.CurrentRoute is ToolsRoute && !HasToolsAttention)
        {
            Navigator.NavigateTo(new SettingsRoute());
        }
        else if (CanNavigate)
        {
            Navigator.ReturnToStart();
        }
    }

    private void Choose(Route destination)
    {
        if (Navigator.CurrentRoute?.Destination == destination)
        {
            ReturnToStart();
        }
        else
        {
            Navigator.ResumeAt(destination);
        }
    }

    public GlobalBand? Band =>
        _startupFailure is not null ? new GlobalBand(StatusTone.Danger, _startupFailure)
        : Context.Recovery is { IsPending: true } ? new GlobalBand(StatusTone.Warn, RecoveryPendingText, Strings.Common_Review, OpenRecoveryCommand)
        : Isolation is { IsUnavailable: true } ? new GlobalBand(StatusTone.Danger,
            Strings.Shell_IsolationNotAvailableImportIs,
            Strings.Common_CheckNow, Isolation.CheckCommand)
        : Context.State?.Snapshot is { IsDeploying: true } ? null
        : Context.State?.Snapshot.Retired is not null ? Context.IsGameClosed
            ? new GlobalBand(StatusTone.Warn, Strings.Shell_AddonsStillRetired, Strings.Shell_RestoreAddons, Context.RestoreAddonsCommand)
            : new GlobalBand(StatusTone.Info, Strings.Shell_PlayingWithoutAddons)
        : Context.State?.Snapshot.Mounts?.Status == MountStatus.Lost ? _restore is { MayRestoreMounts: true } ? null
            : new GlobalBand(StatusTone.Warn, Strings.Shell_ModsNotLoading, Strings.Shell_PutThemBack, OpenPlanCommand)
        : Context.State?.Snapshot.Mounts?.Status == MountStatus.OtherLibrary ? new GlobalBand(StatusTone.Warn,
            Strings.Shell_ThisInstallationHasModsFrom,
            Strings.Common_ViewForeignFiles, GoToToolsCommand)
        : Context.Recovery?.Result is { } result ? new GlobalBand(StatusTone.Info, result, Strings.Shell_GotIt, DismissRecoveryResultCommand)

        : null;

    public void Start(Route? first = null)
    {
        if (CanNavigate)
        {
            Navigator.NavigateTo(first ?? new HomeRoute());
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (Context.Installations is not { } installations)
        {
            return;
        }

        await installations.LoadAsync(cancellationToken);
        await installations.LocateAsync(cancellationToken);
        Context.State?.Refresh();
        _offersSetup = true;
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
        _importOffered = false;
        FollowBackgroundWork();
        Navigator.Reactivate();
        if (Context.Installations is { IsLoaded: true } installations)
        {
            OfferSetup(installations);
        }

        ReadAgain();
    }

    public void ReadAgain()
    {
        if (Context.Installations is { IsLoaded: true })
        {
            Context.State?.Refresh();
        }
    }

    private bool WatchesGame => !IsInBackground || Context.ConVars is { Saving: ConVarsSaving.WaitingForGame } || (Context.State is { } state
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
        if (installations.Selected is null)
        {
            Overlays.Open(new OnboardingRoute());
        }
        else if (AsksForWrites(installations))
        {
            Overlays.Open(new WritePermissionRoute());
        }
        else if (_migration?.Run is not null)
        {
            Overlays.Open(new ImportModsRoute());
        }
        else
        {
            OfferImport();
        }
    }

    private bool AsksForWrites(InstallationState installations) =>
        installations.NeedsWritePermission && _settings?.Get(SettingsRegistry.WritePermissionAnswered) == false;

    private void OfferImport()
    {
        if (!_importOffered && CanOfferImport())
        {
            _importOffered = true;
            Offering = LookForImportAsync();
        }
    }

    private bool CanOfferImport() => _offersSetup && !IsInBackground && _migration is not null && Overlays.Current is null
        && Isolation is { IsAvailable: true, IsChecking: false }
        && Context.Installations is { Selected: not null } installations && !AsksForWrites(installations)
        && _settings?.Get(SettingsRegistry.LoadsAlone) == false;

    private async Task LookForImportAsync()
    {
        if (await _migration!.MayHaveModsAsync())
        {
            if (CanOfferImport())
            {
                Overlays.Open(new ImportModsRoute(IsFirstTime: true));
            }
            else if (Overlays.Current is not ImportModsViewModel)
            {
                _importOffered = false;
            }
        }
    }

    [RelayCommand]
    private void OpenRecovery() => Overlays.Open(new RecoveryRoute());

    [RelayCommand]
    private void OpenPlan() => Overlays.Open(new PlanReviewRoute());

    [RelayCommand]
    private void DismissRecoveryResult() => Context.Recovery?.DismissResult();


    [RelayCommand(CanExecute = nameof(CanNavigate))]
    private void GoToLibrary() => Choose(new LibraryRoute());

    [RelayCommand(CanExecute = nameof(CanNavigate))]
    private void GoToExplore() => Choose(new ExploreRoute());

    [RelayCommand(CanExecute = nameof(CanNavigate))]
    private void GoToProfiles() => Choose(new ProfilesRoute());

    [RelayCommand(CanExecute = nameof(CanNavigate))]
    private void GoToActivity() => Choose(new ActivityRoute());

    [RelayCommand(CanExecute = nameof(CanNavigate))]
    private void GoToTools() => Navigator.NavigateTo(new ToolsRoute());

    [RelayCommand(CanExecute = nameof(CanNavigate))]
    private void GoToSettings() => Choose(new SettingsRoute());

    [RelayCommand(CanExecute = nameof(CanNavigate))]
    private void OpenAppUpdate() => Features.Settings.OpenSettings.Version(Navigator);

    [RelayCommand(CanExecute = nameof(CanNavigate))]
    private void GoBack()
    {
        if (Overlays.Current is null)
        {
            Navigator.GoBack();
        }
    }

    [RelayCommand(CanExecute = nameof(CanNavigate))]
    private void GoForward()
    {
        if (Overlays.Current is null)
        {
            Navigator.GoForward();
        }
    }

    private void OnNavigatorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(INavigator.CurrentRoute))
        {
            OnPropertyChanged(nameof(DestinationIndex));
        }
    }
}
