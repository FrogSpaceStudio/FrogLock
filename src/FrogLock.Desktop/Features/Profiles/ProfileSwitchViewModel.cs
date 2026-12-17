using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Profiles;

public sealed partial class ProfileSwitchViewModel(AppState state, ChooseProfile choose, PlanProfile planner,
    INavigator navigator, Overlays overlays, ApplyChosen apply) : ScreenViewModel
{
    private CancellationToken _loads;

    public IReadOnlyList<ProfileRow> Rows { get; private set; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ChooseCommand))]
    [NotifyPropertyChangedFor(nameof(ChooseText), nameof(PreviewTitle), nameof(PreviewChosen), nameof(PreviewInGame))]
    public partial ProfileRow? SelectedRow { get; set; }

    private bool SelectsAnother => SelectedRow is { } row && row.Profile.Id != state.Snapshot.Chosen?.Id;

    public string ChooseText => SelectedRow is { } row && SelectsAnother ? Localized.Format(Strings.Profiles_SwitchTo, row.Name) : Strings.Profiles_KeepThisProfile;
    public string? PreviewTitle => SelectedRow is not { } row ? null
        : SelectsAnother ? Localized.Format(Strings.Profiles_PreviewIfYouChoose, row.Name)
        : Localized.Format(Strings.Profiles_PreviewChosenNow, row.Name);

    public string? PreviewChosen => SelectedRow is not { } row ? null
        : SelectsAnother && state.Snapshot.Chosen is { } current ? Localized.Format(Strings.Profiles_PreviewChosenBecomes, row.Name, current.Name)
        : Localized.Format(Strings.Profiles_PreviewChosenStays, row.Name);

    [ObservableProperty]
    public partial string? PreviewChanges { get; private set; }

    public string? PreviewInGame => SelectedRow is null ? null
        : Localized.Format(Strings.Profiles_PreviewInGameStays, ProfileTexts.InGame(state.Snapshot.InGame, null));

    [ObservableProperty]
    public partial string? Failure { get; private set; }

    internal Task Loading { get; private set; } = Task.CompletedTask;

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        var snapshot = state.Snapshot;
        Rows = [.. snapshot.Profiles.Select(profile => ProfileRow.Of(profile, snapshot))];
        OnPropertyChanged(nameof(Rows));
        SelectedRow = Rows.FirstOrDefault(row => row.Profile.Id == snapshot.Chosen?.Id) ?? (Rows.Count > 0 ? Rows[0] : null);
    }

    partial void OnSelectedRowChanged(ProfileRow? value) => Loading = PreviewAsync(value);

    private async Task PreviewAsync(ProfileRow? row)
    {
        PreviewChanges = null;
        if (row is null)
        {
            return;
        }

        var snapshot = state.Snapshot;
        if (snapshot.InGame is InGameProfile.NotChecked || snapshot.Plan is not { } current)
        {
            PreviewChanges = Strings.Profiles_PreviewNotChecked;
            return;
        }

        ProfilePlan plan;
        try
        {
            plan = await Task.Run(() => planner.Execute(current.InstallationId, current.Base, row.Profile), _loads);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (SelectedRow != row)
        {
            return;
        }

        PreviewChanges = plan.Plan.IsEmpty
            ? Strings.Profiles_PreviewNothingToApply
            : Localized.Format(Strings.Profiles_PreviewWouldChange, Describe(plan.LoadOrder, snapshot.InGame.Items));
    }

    private static string Describe(IReadOnlyList<RevisionItem> wanted, IReadOnlyList<RevisionItem> applied)
    {
        var order = wanted.Select(item => item.EntryId).Distinct().ToList();
        var inGame = applied.Select(item => item.EntryId).Distinct().ToList();
        var (kept, keptInGame) = (order.Where(inGame.Contains).ToList(), inGame.Where(order.Contains).ToList());
        var parts = new List<string>();
        if (order.Count(entry => !inGame.Contains(entry)) is > 0 and var added)
        {
            parts.Add(Localized.Format(Strings.Shell_PendingToAdd, added));
        }

        if (inGame.Count(entry => !order.Contains(entry)) is > 0 and var removed)
        {
            parts.Add(Localized.Format(Strings.Shell_PendingToRemove, removed));
        }

        if (kept.Where((entry, index) => keptInGame[index] != entry).Count() is > 0 and var moved)
        {
            parts.Add(Localized.Format(Strings.Shell_PendingToMove, moved));
        }

        return parts.Count == 0 ? Strings.Shell_ChangesNotApplied : string.Join(" · ", parts);
    }

    [RelayCommand(CanExecute = nameof(HasSelection), AllowConcurrentExecutions = false)]
    private async Task ChooseAsync()
    {
        if (SelectedRow is not { } row)
        {
            return;
        }

        if (row.Profile.Id != state.Snapshot.Chosen?.Id)
        {
            try
            {
                await choose.ExecuteAsync(row.Profile.Id, _loads);
                await apply.RequestAsync();
            }
            catch (ProfileNotFoundException exception)
            {
                Failure = FailureTexts.Of(exception);
                return;
            }

            state.Refresh();
        }

        overlays.Close();
    }

    private bool HasSelection() => SelectedRow is not null;

    [RelayCommand]
    private void Manage()
    {
        var selected = SelectedRow?.Profile.Id;
        overlays.Close();
        navigator.NavigateTo(new ProfilesRoute());
        if (navigator.Current is ProfilesViewModel screen && selected is { } id)
        {
            screen.Reveal(id);
        }
    }

    [RelayCommand]
    private void NewProfile()
    {
        overlays.Close();
        navigator.NavigateTo(new ProfilesRoute());
        if (navigator.Current is ProfilesViewModel screen)
        {
            Dispatcher.UIThread.Post(() => screen.NewCommand.Execute(null), DispatcherPriority.Loaded);
        }
    }

    [RelayCommand]
    private void Cancel() => overlays.Close();
}
