using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Common;
using FrogLock.Core.Installations;
using FrogLock.Core.Operations;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Launch;
using FrogLock.Desktop.Features.Profiles;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;

namespace FrogLock.Desktop.Shell;

public enum PlaqueState
{
    None,

    Open,

    Unknown,

    SteamUpdating,

    Recovery,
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

    public GameContextViewModel(InstallationState? installations, AppState? state, RecoveryState? recovery, Overlays overlays,
        ChooseProfile? choose = null, OperationQueue? queue = null, LaunchRequests? requests = null, ApplyChosen? apply = null)
    {
        _apply = apply;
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

    private SelectedInstallation? Selected => Installations?.Selected;

    private GameRunState? Game => Selected is null ? null : Installations!.Capabilities.Game;

    private AppSnapshot? Snapshot => State?.Snapshot;

    public string ProfileText => Snapshot?.Chosen?.Name
        ?? (Installations is { IsLoaded: false } ? Strings.Shell_LookingForInstallation
            : Selected is null ? Strings.Shell_NoProfile
            : Strings.Shell_ReadingProfiles);

    private int ProfileCount => Snapshot?.Profiles.Count ?? 0;

    public bool ShowsProfileButton => ProfileCount <= 1;

    public bool ShowsProfileList => ProfileCount > 1;

    public bool ShowsAllProfiles => ProfileCount > ListedProfiles;

    private bool ChosenIsInGame => Snapshot is { Chosen: { } chosen, InGame: InGameProfile.Saved saved } && saved.Revision.Profile.Id == chosen.Id;

    private int ChosenMods => Snapshot is { Chosen: { } chosen } snapshot ? snapshot.ModCounts.GetValueOrDefault(chosen.Id) : 0;

    public string? ProfileMeta => Snapshot?.Chosen is null ? null
        : ChosenMods == 0 ? Strings.Shell_NoModsYet
        : ModsChosen(ChosenMods);

    public string? InGameLine => ShowsInGame ? Localized.Format(Strings.Shell_InGameStatus, InGameName) : null;

    public StatusKind InGameKind => Snapshot?.InGame is InGameProfile.NotChecked ? StatusKind.Unchecked : StatusKind.Pending;

    public bool ShowsInGame => ShowsProfileButton && Selected is not null && Snapshot is { Chosen: not null } snapshot && !ChosenIsInGame
        && !(snapshot.InGame is InGameProfile.Empty && ChosenMods == 0);

    private string InGameName => Snapshot?.InGame switch
    {
        InGameProfile.Saved saved => Localized.Format(Strings.Common_Quoted, saved.Revision.Profile.Name),
        { } inGame => ProfileTexts.InGame(inGame, null),
        null => Strings.Common_NotChecked,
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

    public string ProfileName => Localized.Format(Strings.Shell_SelectedProfileChangeProfile, ProfileText,
        string.Concat(ProfileMeta is { } meta ? " " + Sentence(meta) : "", InGameLine is { } line ? " " + Sentence(line) : ""));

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
            List<string> parts = [Localized.Format(Strings.Common_Quoted, profile.Name), ModsChosen(mods)];
            if (row.IsChosen)
            {
                parts.Add(Strings.Common_Chosen);
            }

            if (row.IsInGame)
            {
                parts.Add(Strings.Common_InGame);
            }

            row.AccessibleName = string.Join(". ", parts);
        }
    }

    public string ChangesText
    {
        get
        {
            var snapshot = Snapshot;
            return Installations is { IsLoaded: false } ? Strings.Common_NotChecked2
                : Selected is null || snapshot is null ? Strings.Common_NoInstallation
                : Recovery is { IsPending: true } ? Strings.Shell_RecoveryPending
                : snapshot.IsDeploying ? Strings.Shell_ApplyingChanges
                : snapshot.Plan is not { } plan ? Strings.Common_NotChecked2
                : plan.Plan.IsEmpty ? Strings.Shell_AllApplied
                : snapshot.PendingEntries > 0 ? Localized.Format(Strings.Shell_NotApplied, snapshot.PendingEntries)
                : Strings.Shell_ChangesNotApplied;
        }
    }

    public bool ShowsChanges => Selected is not null && Snapshot?.Plan is { Plan.IsEmpty: false };

    public string? ChangesLine
    {
        get
        {
            if (!ShowsChanges)
            {
                return null;
            }

            var parts = new List<string>();
            if (Snapshot!.PendingEntries > 0)
            {
                parts.Add(Localized.Format(Strings.Shell_NotApplied, Snapshot.PendingEntries));
            }

            if (Breakdown() is { Count: > 0 } breakdown)
            {
                parts.AddRange(breakdown);
            }

            return parts.Count == 0 ? Strings.Shell_ChangesNotApplied : string.Join(" · ", parts);
        }
    }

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

    public bool HasPending => CanApply && ShowsChanges;

    public bool IsAllApplied => CanApply && Selected is not null && Snapshot?.Plan is { Plan.IsEmpty: true };

    public string? PendingDetail => HasPending && Breakdown() is { Count: > 0 } parts ? string.Join(" · ", parts) : null;

    private List<string>? Breakdown()
    {
        if (Snapshot is not { } snapshot)
        {
            return null;
        }

        var facts = snapshot.Facts.Values;
        (PendingChange Change, string Format)[] kinds =
        [
            (PendingChange.Add, Strings.Shell_PendingToAdd), (PendingChange.Remove, Strings.Shell_PendingToRemove),
            (PendingChange.Move, Strings.Shell_PendingToMove),
        ];
        return [.. kinds.Select(kind => (Count: facts.Count(fact => fact.Pending == kind.Change), kind.Format))
            .Where(part => part.Count > 0)
            .Select(part => Localized.Format(part.Format, part.Count))];
    }

    public string ApplyName => ApplyReason is not null ? Localized.Format(Strings.Shell_ApplyNotAvailable, ChangesText, ApplyReason)
        : ApplyStatusAction == Strings.Common_Review ? $"{Strings.Common_Review}. {Sentence(ChangesText)} {ApplyBlock}".TrimEnd()
        : Localized.Format(Strings.Shell_Apply, ChangesText);

    public string? ApplyBlock => Selected is not null
        && Installations!.Capabilities.Apply is { IsAvailable: false, Reason: not (CapabilityReason.GameRunning or CapabilityReason.SteamUpdating) } apply
            ? FirstSentence(CapabilityTexts.Reason(apply))
            : null;

    public bool ShowsApplyStatus => Selected is not null && (IsApplying ? IsGameOpen : ShowsChanges);

    public bool IsApplying => Snapshot is { IsDeploying: true };

    public string? ApplyStatusText => !ShowsApplyStatus ? null
        : IsApplying ? Strings.Shell_AppliesWhenDeadlockCloses
        : Strings.Shell_ChangesNotApplied;

    public string? ApplyStatusAction => !ShowsApplyStatus || IsApplying || ApplyReason is not null ? null
        : ApplyBlock is null && _apply is not null ? Strings.Shell_ApplyNow
        : Strings.Common_Review;

    [RelayCommand]
    private async Task ApplyNowAsync()
    {
        if (ApplyBlock is null && _apply is not null && await _apply.RequestAsync())
        {
            State?.Refresh();
            return;
        }

        _overlays.Open(new PlanReviewRoute());
    }

    public bool ShowsReview => ShowsChanges;

    public string ReviewText => IsGameOpen && ApplyBlock is null ? Strings.Shell_ApplyWhenGameCloses : Strings.Shell_ReviewAndApply;

    public string StatusText => IsAllApplied ? Strings.Shell_AppliedInGame : ChangesText;

    public StatusKind StatusKind =>
        Installations is not { IsLoaded: true } || Selected is null || Snapshot is not { } snapshot ? StatusKind.Unchecked
        : Recovery is { IsPending: true } ? StatusKind.ReviewRequired
        : snapshot.IsDeploying ? StatusKind.InProgress
        : snapshot.Plan is not { } plan ? StatusKind.Unchecked
        : plan.Plan.IsEmpty ? StatusKind.Applied
        : StatusKind.Pending;

    public bool ShowsApply => HasPending || (Selected is not null && !CanApply);

    public bool NeedsInstallation => Installations is { IsLoaded: true } && Selected is null;

    public string GameText => Game switch
    {
        GameRunState.Closed => Strings.Shell_Closed,
        GameRunState.Running => Strings.Shell_Open,
        GameRunState.Starting => Strings.Shell_Opening,
        GameRunState.SteamUpdating => Strings.Shell_SteamIsUpdating,
        GameRunState.Unknown => Strings.Shell_CannotTell,
        _ => Strings.Common_NotChecked2,
    };

    public bool IsGameClosed => Game == GameRunState.Closed;

    public bool IsGameOpen => Game is GameRunState.Running or GameRunState.Starting;

    public bool IsSteamUpdating => Game == GameRunState.SteamUpdating;

    public PlaqueState Plaque => Selected is null ? PlaqueState.None
        : Recovery is { IsPending: true } or { PausesApplyAndPlay: true } ? PlaqueState.Recovery
        : Game switch
        {
            GameRunState.Running or GameRunState.Starting => PlaqueState.Open,
            GameRunState.Unknown => PlaqueState.Unknown,
            GameRunState.SteamUpdating => PlaqueState.SteamUpdating,
            _ => PlaqueState.None,
        };

    public bool ShowsPlayZone => Selected is not null;

    public bool ShowsPlay => Selected is not null && Plaque == PlaqueState.None;

    public bool ShowsPlaque => Plaque != PlaqueState.None;

    public string PlaySubtitle => ChosenIsInGame
        ? Localized.Format(Strings.Shell_PlayWithModsOf, InGameName)
        : Localized.Format(Strings.Shell_PlayWithWhatIsInGame, InGameName);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayName))]
    public partial int PlayModeIndex { get; set; }

    public bool PlaysWithoutMods => PlayModeIndex == 1;

    public string PlayName => PlaysWithoutMods ? Strings.Shell_PlayWithoutAddons : Localized.Format(Strings.Shell_PlayNamed, PlaySubtitle);

    public string? PlaqueTitle => Plaque switch
    {
        PlaqueState.Open => Snapshot?.InGame is InGameProfile.Saved ? Localized.Format(Strings.Shell_OpenWith, InGameName) : InGameText,
        PlaqueState.Unknown => Strings.PlanReview_WeCannotTellWhetherDeadlock,
        PlaqueState.SteamUpdating => FirstSentence(Strings.Capability_LaunchSteamUpdating),
        PlaqueState.Recovery => Recovery is { IsPending: true } ? Strings.Shell_PausedUntilYouRecoverThe : Strings.Shell_CheckingWhetherAnOperationWas,
        _ => null,
    };

    public string? PlaqueDetail => Plaque switch
    {
        PlaqueState.Open => !ShowsChanges || ApplyBlock is not null ? Strings.Shell_CloseItToPlay
            : Snapshot!.PendingEntries switch
            {
                0 => Strings.Shell_ChangesWaitForClose,
                1 => Strings.Shell_OneChangeWaitsForClose,
                var count => Localized.Format(Strings.Shell_CountChangesWaitForClose, count),
            },
        PlaqueState.SteamUpdating => RestAfterFirstSentence(Strings.Capability_LaunchSteamUpdating),
        _ => null,
    };

    public string? PlaqueName => PlaqueTitle is not { } title ? null : PlaqueDetail is { } detail ? $"{Sentence(title)} {Sentence(detail)}" : Sentence(title);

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
    private Task PlayAsync()
    {
        var mode = PlaysWithoutMods ? LaunchWork.WithoutAddons : LaunchWork.Play;
        PlayModeIndex = 0;
        return EnqueueLaunchAsync(mode);
    }

    private bool CanPlay() => ShowsPlay && _queue is not null && _requests is not null
        && Snapshot?.Unfinished.Any(operation => operation.Kind == OperationKind.Launch) != true;

    private Task EnqueueLaunchAsync(string mode) => EnqueueAsync(OperationKind.Launch, mode);

    [RelayCommand(CanExecute = nameof(CanRestoreAddons))]
    private Task RestoreAddonsAsync() => EnqueueAsync(OperationKind.Remount, RemountWork.GameClosed);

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

    private static string Sentence(string text) => text.EndsWith('.') ? text : text + ".";

    internal static string FirstSentence(string text)
    {
        var end = text.IndexOf(". ", StringComparison.Ordinal);
        return end < 0 ? text : text[..(end + 1)];
    }

    internal static string? RestAfterFirstSentence(string text)
    {
        var end = text.IndexOf(". ", StringComparison.Ordinal);
        return end < 0 ? null : text[(end + 2)..];
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        ShowProfileChoices();
        OnPropertyChanged(string.Empty);
        ChangeInstallationCommand.NotifyCanExecuteChanged();
        OpenPlanCommand.NotifyCanExecuteChanged();
        ChangeProfileCommand.NotifyCanExecuteChanged();
        PlayCommand.NotifyCanExecuteChanged();
        RestoreAddonsCommand.NotifyCanExecuteChanged();
    }
}
