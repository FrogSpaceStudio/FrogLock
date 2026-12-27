using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Installations;
using FrogLock.Core.Operations;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Config;
using FrogLock.Desktop.Features.Launch;
using FrogLock.Desktop.Features.Profiles;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;

namespace FrogLock.Desktop.Shell;

public enum ProfileStatus
{
    None,

    InGame,

    Playing,

    AppliesOnClose,

    SteamUpdating,

    Unknown,
}

public sealed partial class ProfileChoice(Guid profileId, IRelayCommand choose) : ObservableObject
{
    public Guid ProfileId { get; } = profileId;

    public IRelayCommand Choose { get; } = choose;

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    public partial string ModsText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus), nameof(StatusText))]
    public partial ProfileStatus Status { get; set; }

    public bool HasStatus => Status != ProfileStatus.None;

    public string? StatusText => GameContextViewModel.TextOf(Status);

    [ObservableProperty]
    public partial bool IsChosen { get; set; }

    [ObservableProperty]
    public partial bool IsInGame { get; set; }

    [ObservableProperty]
    public partial string AccessibleName { get; set; } = "";
}

public sealed partial class GameContextViewModel : ObservableObject
{
    internal const int ListedProfiles = 4;

    private readonly Overlays _overlays;
    private readonly ChooseProfile? _choose;
    private readonly OperationQueue? _queue;
    private readonly LaunchRequests? _requests;
    private readonly ApplyChosen? _apply;
    private readonly AutoexecState? _autoexec;

    public GameContextViewModel(InstallationState? installations, AppState? state, RecoveryState? recovery, Overlays overlays,
        ChooseProfile? choose = null, OperationQueue? queue = null, LaunchRequests? requests = null, ApplyChosen? apply = null,
        AutoexecState? autoexec = null, ConVarsState? conVars = null)
    {
        _apply = apply;
        _autoexec = autoexec;
        ConVars = conVars;
        Installations = installations;
        State = state;
        Recovery = recovery;
        _overlays = overlays;
        _choose = choose;
        _queue = queue;
        _requests = requests;
        if (recovery is not null)
        {
            recovery.PropertyChanged += OnChanged;
        }

        if (installations is not null)
        {
            installations.PropertyChanged += OnChanged;
        }

        if (state is not null)
        {
            state.PropertyChanged += OnChanged;
        }

        ShowProfileChoices();
    }

    public InstallationState? Installations { get; }

    public AppState? State { get; }

    public RecoveryState? Recovery { get; }

    public ConVarsState? ConVars { get; }

    private SelectedInstallation? Selected => Installations?.Selected;

    private GameRunState? Game => Selected is null ? null : Installations!.Capabilities.Game;

    public Core.AppUpdate.AppUpdateGate UpdateGate => new(Game, Snapshot is { IsDeploying: true } || Recovery?.IsPending == true);

    private AppSnapshot? Snapshot => State?.Snapshot;

    public string ProfileText => Snapshot?.Chosen?.Name
        ?? (Installations is { IsLoaded: false } ? Strings.Shell_LookingForInstallation
            : Selected is null ? Strings.Shell_NoProfile
            : Strings.Shell_ReadingProfiles);

    private int ProfileCount => Snapshot?.Profiles.Count ?? 0;

    public bool ShowsSingleProfile => ProfileCount <= 1;

    public bool ShowsProfileList => ProfileCount > 1;

    public bool ShowsAllProfiles => ProfileCount > ListedProfiles;

    private bool ChosenIsInGame => Snapshot is { Chosen: { } chosen, InGame: InGameProfile.Saved saved } && saved.Revision.Profile.Id == chosen.Id;

    private int ChosenMods => Snapshot is { Chosen: { } chosen } snapshot ? snapshot.ModCounts.GetValueOrDefault(chosen.Id) : 0;

    public string? ProfileMeta => Snapshot?.Chosen is null ? null
        : ChosenMods == 0 ? Strings.Shell_NoModsYet
        : ModsChosen(ChosenMods);

    public ProfileStatus ChosenStatus => StatusOf(chosen: true, ChosenIsInGame);

    public string? ProfileLine => TextOf(ChosenStatus) ?? ProfileMeta;

    public bool HasChosenStatus => ChosenStatus != ProfileStatus.None;

    private ProfileStatus StatusOf(bool chosen, bool inGame)
    {
        if (Selected is null || Snapshot is not { } snapshot)
        {
            return ProfileStatus.None;
        }

        var waits = chosen && ShowsChanges && ApplyChosen.CanReachTheGame(Installations!.Capabilities.Apply);
        return Game switch
        {
            GameRunState.Running or GameRunState.Starting => waits ? ProfileStatus.AppliesOnClose
                : inGame || (chosen && !ShowsChanges) ? ProfileStatus.Playing
                : ProfileStatus.None,
            GameRunState.SteamUpdating => chosen ? ProfileStatus.SteamUpdating : ProfileStatus.None,
            GameRunState.Unknown => chosen ? ProfileStatus.Unknown : ProfileStatus.None,
            _ => inGame && !chosen && !snapshot.IsDeploying ? ProfileStatus.InGame : ProfileStatus.None,
        };
    }

    internal static string? TextOf(ProfileStatus status) => status switch
    {
        ProfileStatus.InGame => Strings.Common_InGame,
        ProfileStatus.Playing => Strings.Shell_StatusPlaying,
        ProfileStatus.AppliesOnClose => Strings.Shell_StatusOnClose,
        ProfileStatus.SteamUpdating => Strings.Shell_StatusSteamUpdating,
        ProfileStatus.Unknown => Strings.Shell_CannotTell,
        _ => null,
    };

    private static string? SentenceOf(ProfileStatus status) => status switch
    {
        ProfileStatus.AppliesOnClose => Strings.Shell_AppliesWhenDeadlockCloses,
        ProfileStatus.SteamUpdating => Strings.Capability_LaunchSteamUpdating,
        ProfileStatus.Unknown => Strings.PlanReview_WeCannotTellWhetherDeadlock,
        _ => TextOf(status),
    };

    public string InGameText
    {
        get
        {
            if (Selected is null || Snapshot is not { Chosen: not null } snapshot)
            {
                return Selected is null ? Strings.Common_NoInstallation : Strings.Common_NotChecked2;
            }

            return Capitalized(ProfileTexts.InGame(snapshot.InGame, null));
        }
    }

    public string? InGameProfileText
    {
        get
        {
            if (Snapshot is not { Chosen: { } chosen } snapshot)
            {
                return null;
            }

            var same = snapshot.InGame switch
            {
                InGameProfile.NotChecked => true,
                InGameProfile.Saved saved => saved.Revision.Profile.Id == chosen.Id,
                InGameProfile.Empty => snapshot.Plan is { Items.Count: 0 },
                _ => false,
            };
            return same ? null : Localized.Format(Strings.Shell_InGame, ProfileTexts.InGame(snapshot.InGame, chosen.Id));
        }
    }

    public ObservableCollection<ProfileChoice> ProfileChoices { get; } = [];

    private void ShowProfileChoices()
    {
        if (Snapshot is not { } snapshot || !ShowsProfileList)
        {
            ProfileChoices.Clear();
            return;
        }

        var inGame = snapshot.InGame is InGameProfile.Saved saved ? saved.Revision.Profile.Id : (Guid?)null;
        var listed = (ShowsAllProfiles
            ? snapshot.Profiles.Where(profile => profile.Id == snapshot.Chosen?.Id || profile.Id == inGame)
            : snapshot.Profiles).OrderBy(profile => profile.Name, StringComparer.Create(CultureInfo.CurrentCulture, ignoreCase: true)).ToList();
        if (!ProfileChoices.Select(row => row.ProfileId).SequenceEqual(listed.Select(profile => profile.Id)))
        {
            ProfileChoices.Clear();
            foreach (var profile in listed)
            {
                var id = profile.Id;
                ProfileChoices.Add(new ProfileChoice(id, new AsyncRelayCommand(() => ChooseAsync(id), () => _choose is not null)));
            }
        }

        for (var index = 0; index < listed.Count; index++)
        {
            var profile = listed[index];
            var row = ProfileChoices[index];
            var mods = snapshot.ModCounts.GetValueOrDefault(profile.Id);
            row.Name = profile.Name;
            row.ModsText = mods.ToString(CultureInfo.CurrentCulture);
            row.IsChosen = profile.Id == snapshot.Chosen?.Id;
            row.IsInGame = profile.Id == inGame;
            row.Status = StatusOf(row.IsChosen, row.IsInGame);
            List<string> parts = [Localized.Format(Strings.Common_Quoted, profile.Name), ModsChosen(mods)];
            if (row.IsChosen)
            {
                parts.Add(Strings.Common_Chosen);
            }

            if (row.IsInGame)
            {
                parts.Add(Strings.Common_InGame);
            }

            if (row.Status is not (ProfileStatus.None or ProfileStatus.InGame))
            {
                parts.Add(SentenceOf(row.Status)!);
            }

            row.AccessibleName = string.Join(". ", parts);
        }
    }

    public string? StatusText =>
        Installations is { IsLoaded: false } ? Strings.Common_NotChecked2
        : Selected is null || Snapshot is null ? Strings.Common_NoInstallation
        : Recovery is { IsPending: true } ? Strings.Shell_RecoveryPending
        : TextOf(ChosenStatus) ?? (IsAllApplied ? Strings.Shell_AppliedInGame : null);

    public StatusKind StatusKind =>
        Installations is not { IsLoaded: true } || Selected is null || Snapshot is null ? StatusKind.Unchecked
        : Recovery is { IsPending: true } ? StatusKind.ReviewRequired
        : ChosenStatus switch
        {
            ProfileStatus.Unknown => StatusKind.Unchecked,
            ProfileStatus.AppliesOnClose => StatusKind.Pending,
            ProfileStatus.SteamUpdating => StatusKind.InProgress,
            _ => StatusKind.Applied,
        };

    public bool ShowsChanges => Selected is not null && Snapshot?.Plan is { Plan.IsEmpty: false };

    public string? ApplyReason
    {
        get
        {
            var snapshot = Snapshot;
            return Installations is null || !Installations.IsLoaded ? Strings.Shell_LookingForTheInstallation
                : Selected is null ? Strings.Shell_ChooseTheDeadlockInstallationTo
                : Recovery is { IsPending: true } ? Strings.Shell_PausedUntilYouRecoverThe
                : Recovery is { PausesApplyAndPlay: true } ? Strings.Shell_CheckingWhetherAnOperationWas
                : snapshot is { IsDeploying: true } ? Strings.Shell_ProgressIsInActivity
                : null;
        }
    }

    public bool CanApply => ApplyReason is null;

    public bool IsAllApplied => CanApply && Selected is not null && Snapshot?.Plan is { Plan.IsEmpty: true };

    public bool NeedsInstallation => Installations is { IsLoaded: true } && Selected is null;

    public bool IsGameClosed => Game == GameRunState.Closed;

    public bool IsGameOpen => Game is GameRunState.Running or GameRunState.Starting;

    public string? PlayReason => Selected is null ? Strings.Common_NoInstallation
        : Recovery is { IsPending: true } ? Strings.Shell_PausedUntilYouRecoverThe
        : Recovery is { PausesApplyAndPlay: true } ? Strings.Shell_CheckingWhetherAnOperationWas
        : Game switch
        {
            GameRunState.Running or GameRunState.Starting => Strings.Shell_CloseItToPlay,
            GameRunState.Unknown => Strings.PlanReview_WeCannotTellWhetherDeadlock,
            GameRunState.SteamUpdating => Strings.Capability_LaunchSteamUpdating,
            _ => null,
        };

    [RelayCommand(CanExecute = nameof(CanChangeInstallation))]
    private void ChangeInstallation() => _overlays.Open(new OnboardingRoute());

    private bool CanChangeInstallation() => Installations is { IsLoaded: true };

    [RelayCommand(CanExecute = nameof(CanApply))]
    private void OpenPlan() => _overlays.Open(new PlanReviewRoute());

    [RelayCommand(CanExecute = nameof(CanChangeProfile))]
    private void ChangeProfile() => _overlays.Open(new ProfileSwitchRoute());

    private bool CanChangeProfile() => Snapshot?.Profiles.Count > 0;

    private async Task ChooseAsync(Guid profileId)
    {
        if (_choose is null || profileId == Snapshot?.Chosen?.Id)
        {
            return;
        }

        try
        {
            await _choose.ExecuteAsync(profileId, CancellationToken.None);
            if (_apply is not null)
            {
                await _apply.RequestAsync();
            }
        }
        catch (ProfileNotFoundException)
        {
        }

        State?.Refresh();
    }

    [RelayCommand(CanExecute = nameof(CanPlay))]
    private async Task PlayAsync()
    {
        if (ShowsChanges && Installations!.NeedsWritePermission && !await AskForWritesAsync())
        {
            return;
        }

        if (ShowsChanges && _apply is not null)
        {
            await _apply.RequestAsync();
        }

        await EnqueueLaunchAsync(LaunchWork.Play);
    }

    private async Task<bool> AskForWritesAsync()
    {
        if (_overlays.Current is not null)
        {
            return false;
        }

        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _overlays.Open(new WritePermissionRoute(answer));
        return await answer.Task;
    }

    [RelayCommand(CanExecute = nameof(CanPlay))]
    private Task PlayWithoutAddonsAsync() => EnqueueLaunchAsync(LaunchWork.WithoutAddons);

    private bool CanPlay() => PlayReason is null && _queue is not null && _requests is not null
        && Snapshot?.Unfinished.Any(operation => operation.Kind == OperationKind.Launch) != true;

    private async Task EnqueueLaunchAsync(string mode)
    {
        if (_autoexec is not null)
        {
            await _autoexec.FlushAsync();
        }

        if (ConVars is not null)
        {
            await ConVars.FlushAsync();
        }

        await EnqueueAsync(OperationKind.Launch, mode);
    }

    [RelayCommand(CanExecute = nameof(CanRestoreAddons))]
    private async Task RestoreAddonsAsync()
    {
        await EnqueueAsync(OperationKind.Remount, RemountWork.GameClosed);
        if (_apply is not null)
        {
            await _apply.RequestAsync();
        }
    }

    private bool CanRestoreAddons() => _queue is not null && _requests is not null && IsGameClosed && Snapshot is { Retired: not null, IsDeploying: false }
        && !Snapshot.Unfinished.Any(operation => operation.Kind == OperationKind.Remount);

    private async Task EnqueueAsync(OperationKind kind, string mode)
    {
        if (_queue is null || _requests is null || Installations?.InstallationId is not { } installationId)
        {
            return;
        }

        try
        {
            await _queue.EnqueueAsync(kind, installationId, _requests.Keep(mode), CancellationToken.None);
        }
        catch (InvalidOperationException)
        {
            return;
        }

        if (State is { } state)
        {
            state.Refresh();
            await state.Refreshing;
        }
    }

    private static string ModsChosen(int count) => Localized.Format(count == 1 ? Strings.Shell_OneModChosen : Strings.Shell_ModsChosen, count);

    private static string Capitalized(string text) => text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.CurrentCulture) + text[1..];

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        ShowProfileChoices();
        OnPropertyChanged(string.Empty);
        ChangeInstallationCommand.NotifyCanExecuteChanged();
        OpenPlanCommand.NotifyCanExecuteChanged();
        ChangeProfileCommand.NotifyCanExecuteChanged();
        PlayCommand.NotifyCanExecuteChanged();
        PlayWithoutAddonsCommand.NotifyCanExecuteChanged();
        RestoreAddonsCommand.NotifyCanExecuteChanged();
    }
}
