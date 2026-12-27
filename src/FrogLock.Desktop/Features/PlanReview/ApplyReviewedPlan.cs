using System.Collections.Concurrent;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment;
using FrogLock.Core.Installations;
using FrogLock.Core.Launch;
using FrogLock.Core.Operations;
using FrogLock.Core.Profiles;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.PlanReview;

public sealed record ReviewedPlan(ProfilePlan Plan, bool GameClosedDeclared, bool WhenGameCloses = false)
{
    public bool NotifyOnly { get; init; }
}

public sealed class ReviewedPlans
{
    private readonly ConcurrentDictionary<Guid, ReviewedPlan> _plans = new();

    public Guid Keep(ReviewedPlan plan)
    {
        var key = Guid.CreateVersion7();
        _plans[key] = plan;
        return key;
    }

    public ReviewedPlan? Take(Guid key) => _plans.TryRemove(key, out var plan) ? plan : null;
}

public sealed class ApplyReviewedPlan(ReviewedPlans plans, InstallationState installations, ProbeGameState probe, ApplyWhenGameCloses waitForClose,
    Overlays overlays, PlanProfile planner, IOperationLog log)
{
    public async Task ExecuteAsync(Operation operation, IProgress<OperationProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(progress);
        if (operation.Input is ApplyChosen.Input or ApplyChosen.AutomaticInput)
        {
            await ApplyChosenAsync(operation, progress, cancellationToken).ConfigureAwait(false);
            return;
        }

        var reviewed = Guid.TryParse(operation.Input, out var key) ? plans.Take(key) : null;
        if (reviewed is null)
        {
            throw new FailureException(new Failure(FailureCode.ApplyReviewLost));
        }

        if (installations.Selected is not { } selected || installations.Ports is not { } ports)
        {
            throw new FailureException(new Failure(FailureCode.ApplyNoInstallation));
        }

        if (reviewed.NotifyOnly)
        {
            await waitForClose.ExecuteAsync(Waiting(selected, progress), _ => Task.FromResult(true), cancellationToken).ConfigureAwait(false);
            _ = overlays.OpenWhenFreeAsync(new PlanReviewRoute(), CancellationToken.None);
            return;
        }

        var outcome = reviewed.WhenGameCloses
            ? await WhenGameClosesAsync(selected, () => ApplyAsync(operation, reviewed, selected, ports, progress, cancellationToken), progress, cancellationToken)
                .ConfigureAwait(false)
            : await ApplyAsync(operation, reviewed, selected, ports, progress, cancellationToken).ConfigureAwait(false);
        if (FailureOf(outcome) is { } failure)
        {
            throw new FailureException(failure);
        }

        await ForgetRetiredAsync(operation, selected, ports, cancellationToken).ConfigureAwait(false);
    }

    private async Task ApplyChosenAsync(Operation operation, IProgress<OperationProgress> progress, CancellationToken cancellationToken)
    {
        if (installations.Selected is not { } selected || installations.Ports is not { } ports)
        {
            throw new FailureException(new Failure(FailureCode.ApplyNoInstallation));
        }

        var outcome = await waitForClose.ExecuteAsync<ProfileApplyOutcome?>(Waiting(selected, progress), async token =>
        {
            var plan = planner.Execute(selected.Id.ToString(), ports.Tree.Observe(installations.ReadBuild()));
            if (plan.Plan.IsEmpty)
            {
                return null;
            }

            if (operation.Input == ApplyChosen.AutomaticInput && ApplyChosen.IsImporting(log.Unfinished()))
            {
                throw new OperationDeclinedException();
            }

            return plan.Plan.CanApply
                ? await ApplyAsync(operation, new ReviewedPlan(plan, GameClosedDeclared: false), selected, ports, progress, token).ConfigureAwait(false)
                : throw new FailureException(new Failure(FailureCode.ApplyPlanBlocked));
        }, cancellationToken).ConfigureAwait(false);
        if (outcome is null)
        {
            return;
        }

        if (FailureOf(outcome) is { } failure)
        {
            throw new FailureException(failure);
        }

        await ForgetRetiredAsync(operation, selected, ports, cancellationToken).ConfigureAwait(false);
    }

    internal async Task<Failure?> ApplyBeforeLaunchAsync(Operation operation, ProfilePlan plan, SelectedInstallation selected, InstallationPorts ports,
        IProgress<OperationProgress> progress, CancellationToken cancellationToken)
    {
        var outcome = await ApplyAsync(operation, new ReviewedPlan(plan, GameClosedDeclared: false), selected, ports, progress, cancellationToken).ConfigureAwait(false);
        if (FailureOf(outcome) is { } failure)
        {
            return failure;
        }

        await ForgetRetiredAsync(operation, selected, ports, cancellationToken).ConfigureAwait(false);
        return null;
    }

    private async Task ForgetRetiredAsync(Operation operation, SelectedInstallation selected, InstallationPorts ports, CancellationToken cancellationToken)
    {
        try
        {
            if (ports.Remounts.Read() is not null)
            {
                await ports.Remount.ExecuteAsync(new RemountRequest(new RemountTrigger.AppStarted(), operation.Id, selected.Id.ToString(),
                installations.EvaluateNow().Apply, () => probe.Execute(selected.Installation), installations.ReadBuild), null, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
        }
    }

    private async Task<ProfileApplyOutcome> WhenGameClosesAsync(SelectedInstallation selected, Func<Task<ProfileApplyOutcome>> apply,
        IProgress<OperationProgress> progress, CancellationToken cancellationToken)
    {
        return await waitForClose.ExecuteAsync(Waiting(selected, progress), _ => apply(), cancellationToken)
            .ConfigureAwait(false);
    }

    private Func<GameRunState> Waiting(SelectedInstallation selected, IProgress<OperationProgress> progress) => () =>
    {
        progress.Report(OperationProgress.In(OperationPhase.AwaitingGameClose));
        return probe.Execute(selected.Installation);
    };

    private async Task<ProfileApplyOutcome> ApplyAsync(Operation operation, ReviewedPlan reviewed, SelectedInstallation selected, InstallationPorts ports,
        IProgress<OperationProgress> progress, CancellationToken cancellationToken)
    {
        var apply = installations.EvaluateNow().Apply;
        var request = new DeploymentRequest(operation.Id, selected.Id.ToString(), reviewed.Plan.Plan, reviewed.Plan.Base,
            () => probe.Execute(selected.Installation), installations.ReadBuild, reviewed.GameClosedDeclared);
        return await ports.Apply.ExecuteAsync(new ProfileApplication(reviewed.Plan, request, apply), progress, cancellationToken).ConfigureAwait(false);
    }

    internal static Failure? FailureOf(ProfileApplyOutcome outcome) => outcome switch
    {
        ProfileDeployed deployed => FailureOf(deployed.Outcome),
        ProfileNotApplied { Reason: InstallationChanged } => new Failure(FailureCode.ApplyInstallationChanged),
        ProfileNotApplied { Reason: ApplyUnavailable unavailable } => Unavailable(unavailable.Apply),
        ProfileNotApplied { Reason: PlanBlocked } => new Failure(FailureCode.ApplyPlanBlocked),
        ProfileNotApplied { Reason: ReviewOutdated } => new Failure(FailureCode.ApplyReviewOutdated),
        _ => new Failure(FailureCode.ApplyNotAppliedUnknown),
    };

    internal static Failure? FailureOf(DeploymentOutcome outcome) => outcome switch
    {
        DeploymentConfirmed => null,
        DeploymentAborted aborted => AbortedFailure(aborted.Reason),
        DeploymentInterrupted interrupted => new Failure(FailureCode.ApplyStopped) { Number = (long)interrupted.Reason, Detail = interrupted.Detail },
        _ => new Failure(FailureCode.ApplyNotAppliedUnknown),
    };

    private static Failure Unavailable(Capability apply) =>
        new(FailureCode.ApplyUnavailable) { Number = (long)apply.Reason, Detail = apply.Detail, Cause = apply.Cause };

    private static Failure AbortedFailure(AbortReason reason) => reason switch
    {
        PlanHasBlockers => new Failure(FailureCode.ApplyPlanBlocked),
        InstallationBusy => new Failure(FailureCode.ApplyInstallationBusy),
        UnfinishedOperation => new Failure(FailureCode.ApplyUnfinishedOperation),
        GameNotClosed notClosed => new Failure(FailureCode.ApplyGameNotClosed) { Number = (long)notClosed.State },
        NotEnoughSpace space => new Failure(FailureCode.ApplyNoSpace) { Number = space.MissingBytes },
        PlanOutdated => new Failure(FailureCode.ApplyReviewOutdated),
        ApplyCapabilityUnavailable unavailable => Unavailable(unavailable.Apply),
        RetiresFilesNotInLibrary notHeld => new Failure(FailureCode.ApplyRetiresForeign) { Number = notHeld.Paths.Count },
        PreparationFailed failed => new Failure(FailureCode.ApplyPreparationFailed) { Cause = failed.Cause },
        _ => new Failure(FailureCode.ApplyAbortedUnknown),
    };
}
