using FrogLock.Core.Common;
using FrogLock.Core.Installations;
using FrogLock.Core.Launch;
using FrogLock.Core.Library;
using FrogLock.Core.Operations;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Launch;

public sealed class LaunchWork(InstallationState installations, ReadEntryFacts readFacts, PlanProfile planner, ILibraryStore library,
    ProbeGameState probe, LaunchQuestions questions, LaunchRequests requests, ApplyReviewedPlan applying)
{
    public const string Play = "play";

    public const string WithoutAddons = "without-addons";

    public async Task ExecuteAsync(Operation operation, IProgress<OperationProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(progress);
        var mode = requests.Take(operation.Input) ? LaunchRequests.ModeOf(operation.Input) switch
        {
            Play => LaunchMode.Play,
            WithoutAddons => LaunchMode.WithoutManagedAddons,
            _ => (LaunchMode?)null,
        } : null;
        if (mode is not { } launching)
        {
            throw new FailureException(new Failure(FailureCode.LaunchLost));
        }

        if (installations.Selected is not { } selected || installations.Ports is not { } ports)
        {
            throw new FailureException(new Failure(FailureCode.LaunchNoInstallation));
        }

        var observed = await Task.Run(() => ports.Tree.Observe(installations.ReadBuild()), cancellationToken).ConfigureAwait(false);
        var plan = await Task.Run(() => planner.Execute(selected.Id.ToString(), observed), cancellationToken).ConfigureAwait(false);
        Failure? notApplied = null;
        var applied = false;
        if (launching == LaunchMode.Play && plan.Plan is { IsEmpty: false, CanApply: true } && installations.EvaluateNow().Apply.IsAvailable)
        {
            notApplied = await applying.ApplyBeforeLaunchAsync(operation, plan, selected, ports, progress, cancellationToken).ConfigureAwait(false);
            applied = notApplied is null;
        }

        var unapplied = applied || plan.Plan.IsEmpty ? 0 : Math.Max(1, (await Task.Run(() => readFacts.Execute(observed), cancellationToken).ConfigureAwait(false))
            .Count(facts => facts.Pending is PendingChange.Add or PendingChange.Remove or PendingChange.Move));

        GameRunState Probe()
        {
            progress.Report(OperationProgress.In(OperationPhase.Launching));
            return probe.Execute(selected.Installation);
        }

        LaunchRequest Request(bool confirmed) => new(launching, operation.Id, selected.Id.ToString(), installations.EvaluateNow(),
            unapplied, confirmed, confirmed || launching == LaunchMode.Play ? Probe : () => probe.Execute(selected.Installation), installations.ReadBuild);

        if (launching == LaunchMode.Play)
        {
            progress.Report(OperationProgress.In(OperationPhase.Launching));
        }

        var outcome = await ports.Launch.ExecuteAsync(Request(confirmed: false), cancellationToken).ConfigureAwait(false);
        if (outcome is LaunchNeedsConfirmation { Retire: { CanApply: true } })
        {
            progress.Report(OperationProgress.In(OperationPhase.Launching));
            outcome = await ports.Launch.ExecuteAsync(Request(confirmed: true), cancellationToken).ConfigureAwait(false);
        }
        else if (outcome is LaunchNeedsConfirmation needs)
        {
            var question = new LaunchQuestion(launching)
            {
                Warnings = needs.Warnings,
                Retire = needs.Retire,
                Unapplied = unapplied > 0 ? plan : null,
                NotApplied = notApplied,
                Apply = installations.EvaluateNow().Apply,
                Names = library.Entries().ToDictionary(entry => entry.Id, entry => entry.Name),
            };
            if (!await questions.AskAsync(question, cancellationToken).ConfigureAwait(false) || !question.CanConfirm)
            {
                throw new OperationDeclinedException();
            }

            progress.Report(OperationProgress.In(OperationPhase.Launching));
            outcome = await ports.Launch.ExecuteAsync(Request(confirmed: true), cancellationToken).ConfigureAwait(false);
        }
        else if (outcome is LaunchUnavailable unavailable && launching == LaunchMode.WithoutManagedAddons)
        {
            await questions.AskAsync(new LaunchQuestion(launching) { Unavailable = unavailable.Capability }, cancellationToken).ConfigureAwait(false);
        }

        if (FailureOf(outcome) is { } failure)
        {
            throw new FailureException(failure);
        }
    }

    internal static Failure? FailureOf(LaunchOutcome outcome) => outcome switch
    {
        LaunchAttempted { Result: LaunchResult.Started } => null,
        LaunchAttempted { Result: LaunchResult.Unconfirmed } => new Failure(FailureCode.LaunchUnconfirmed),
        LaunchAttempted { Result: LaunchResult.Failed failed } => new Failure(FailureCode.LaunchFailed) { Detail = failed.Detail },
        LaunchUnavailable unavailable => new Failure(FailureCode.LaunchUnavailable)
        {
            Subject = unavailable.Capability.Key,
            Number = (long)unavailable.Capability.Reason,
            Detail = unavailable.Capability.Detail,
            Cause = unavailable.Capability.Cause,
        },
        LaunchAwaitsRecovery => new Failure(FailureCode.LaunchAwaitsRecovery),
        LaunchNotStarted notStarted => new Failure(FailureCode.LaunchNotRetired)
        {
            Cause = ApplyReviewedPlan.FailureOf(notStarted.Retire) ?? new Failure(FailureCode.ApplyNotAppliedUnknown),
        },
        _ => new Failure(FailureCode.LaunchFailed),
    };
}
