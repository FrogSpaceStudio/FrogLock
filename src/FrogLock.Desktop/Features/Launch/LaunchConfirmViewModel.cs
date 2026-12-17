using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Deployment;
using FrogLock.Core.Deployment.Drift;
using FrogLock.Core.Launch;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Launch;

public sealed record LaunchFact(string Label, string Text, IReadOnlyList<string> Paths)
{
    public bool HasPaths => Paths.Count > 0;
}

public sealed partial class LaunchConfirmViewModel(LaunchConfirmRoute route, Overlays overlays) : ScreenViewModel
{
    private LaunchQuestion Question => route.Question;

    private bool IsPlay => Question.Mode == LaunchMode.Play;

    public string Title => IsPlay ? Strings.Launch_BeforePlaying : Strings.Shell_PlayWithoutAddons;

    public IReadOnlyList<LaunchFact> Facts => Question switch
    {
        { Unavailable: { } unavailable } => [new LaunchFact(Strings.Launch_NotNow, CapabilityTexts.Reason(unavailable), [])],
        _ when IsPlay => [.. Question.Warnings.Select(WarningFact)],
        { Retire: { CanApply: false } retire } => [new LaunchFact(Strings.Launch_CannotRemove, Strings.Launch_CannotRemoveBlock, [.. retire.Blockers.Select(PathOf)])],
        _ => ScopeFacts(),
    };

    public bool CanConfirm => Question.CanConfirm;

    public string ConfirmText => IsPlay ? Strings.Shell_Play : Strings.Shell_PlayWithoutAddons;

    public bool OffersPlan => Question.Retire is { CanApply: false };

    public string CancelText => CanConfirm ? Strings.Common_Cancel : Strings.Common_Close;

    internal bool Answers(TaskCompletionSource<bool> answer) => ReferenceEquals(route.Answer, answer);

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private void Confirm()
    {
        route.Answer.TrySetResult(true);
        overlays.Close();
    }

    [RelayCommand]
    private void Cancel() => overlays.Close();

    [RelayCommand]
    private void OpenPlan()
    {
        overlays.Close();
        overlays.Open(new PlanReviewRoute());
    }

    protected override void OnDeactivated() => route.Answer.TrySetResult(false);

    private List<LaunchFact> ScopeFacts()
    {
        var retire = Question.Retire;
        List<string> loading = [];
        if (Question.ForeignMounts > 0)
        {
            loading.Add(Question.ForeignMounts == 1 ? Strings.Launch_OneForeignFolder : Localized.Format(Strings.Launch_ForeignFolders, Question.ForeignMounts));
        }

        loading.Add(Strings.Launch_LooseFilesNotChecked);
        return retire is null || retire.IsEmpty
            ? [new LaunchFact(Strings.Launch_Removed, Strings.Launch_NothingToRemove, []), new LaunchFact(Strings.Launch_MayStillLoad, string.Join(' ', loading), [])]
            :
            [
                new LaunchFact(Strings.Launch_Removed, Strings.Launch_RemovesBlock, []),
                new LaunchFact(Strings.Launch_Restored, Strings.Launch_RestoredWhenClosed, []),
                new LaunchFact(Strings.Launch_MayStillLoad, string.Join(' ', loading), []),
            ];
    }

    private static LaunchFact WarningFact(LaunchWarning warning) => warning switch
    {
        LaunchWarning.UnappliedChanges { Count: 1 } => new LaunchFact(Strings.Shell_ChangesNotApplied, Strings.Launch_OneUnappliedChange, []),
        LaunchWarning.UnappliedChanges unapplied => new LaunchFact(Strings.Shell_ChangesNotApplied, Localized.Format(Strings.Launch_UnappliedChanges, unapplied.Count), []),
        LaunchWarning.MissingFiles missing => new LaunchFact(Strings.Controls_MissingFromGame2, Localized.Format(Strings.Launch_MissingFiles, missing.Paths.Count), missing.Paths),
        _ => new LaunchFact(Strings.Launch_StillRemoved, Strings.Launch_AddonsStillRemoved, []),
    };

    private static string PathOf(PlanBlocker blocker) => blocker switch
    {
        UnresolvedDrift drift => drift.Drift == FileDrift.Missing ? Localized.Format(Strings.Launch_PathMissing, drift.Path) : Localized.Format(Strings.Launch_PathChanged, drift.Path),
        ForeignFile foreign => foreign.Path,
        _ => "gameinfo.gi",
    };
}
