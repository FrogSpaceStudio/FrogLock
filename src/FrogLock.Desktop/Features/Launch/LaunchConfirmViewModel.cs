using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Deployment;
using FrogLock.Core.Deployment.Drift;
using FrogLock.Core.Launch;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.PlanReview;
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
        _ => [new LaunchFact(Strings.Launch_CannotRemove, Strings.Launch_CannotRemoveBlock, [.. (Question.Retire?.Blockers ?? []).Select(PathOf)])],
    };

    public bool CanConfirm => Question.CanConfirm;

    public string ConfirmText => IsPlay ? Strings.Shell_Play : Strings.Shell_PlayWithoutAddons;

    public bool OffersPlan => Question.Retire is { CanApply: false } || Question.Warnings.Any(warning => warning is LaunchWarning.UnappliedChanges);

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

    private LaunchFact WarningFact(LaunchWarning warning) => warning switch
    {
        LaunchWarning.UnappliedChanges unapplied => UnappliedFact(unapplied.Count),
        LaunchWarning.MissingFiles missing => new LaunchFact(Strings.Controls_MissingFromGame2, Localized.Format(Strings.Launch_MissingFiles, missing.Paths.Count), missing.Paths),
        _ => new LaunchFact(Strings.Launch_StillRemoved, Strings.Launch_AddonsStillRemoved, []),
    };

    private LaunchFact UnappliedFact(int count)
    {
        var blockers = Question.Unapplied is { } unapplied ? PlanReviewViewModel.LinesOf(unapplied.Plan.Blockers, unapplied.LoadOrder, Question.Names) : [];
        List<string> sentences = [count == 1 ? Strings.Launch_OneUnappliedChange : Localized.Format(Strings.Launch_UnappliedChanges, count)];
        if (Question.Apply is { IsAvailable: false } apply)
        {
            sentences.Add(CapabilityTexts.Reason(apply));
        }
        else if (Question.NotApplied is { } failure)
        {
            sentences.Add(FailureTexts.Of(failure));
        }
        else
        {
            sentences.AddRange(blockers.Select(line => line.Text).Distinct());
        }

        return new LaunchFact(Strings.Launch_ChangesDidNotArrive, string.Join(' ', sentences), [.. blockers.Select(line => line.Path).OfType<string>()]);
    }

    private static string PathOf(PlanBlocker blocker) => blocker switch
    {
        UnresolvedDrift drift => drift.Drift == FileDrift.Missing ? Localized.Format(Strings.Launch_PathMissing, drift.Path) : Localized.Format(Strings.Launch_PathChanged, drift.Path),
        ForeignFile foreign => foreign.Path,
        _ => "gameinfo.gi",
    };
}
