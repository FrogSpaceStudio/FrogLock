using FrogLock.Core.Common;
using FrogLock.Core.Deployment;
using FrogLock.Core.Deployment.MountWatch;
using FrogLock.Core.Installations;

namespace FrogLock.Core.Launch;

public sealed class CompleteRemount(IManagedTree tree, IPendingRemountStore pending, DeploymentPlanner planner, ReapplyMounts mounts)
{
    public async Task<RemountOutcome> ExecuteAsync(RemountRequest request, IProgress<OperationProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (pending.Read() is not { } record)
        {
            return new NoPendingRemount();
        }

        var observed = tree.Observe(request.ReadBuild());
        var plan = planner.PlanMounts(observed, mounted: true);
        if (plan.GameInfo is null && !plan.Blockers.OfType<GameInfoRejected>().Any())
        {
            pending.Clear();
            return new NoPendingRemount();
        }

        var asPlanned = plan.PlanHash == record.PlanHash;
        var apply = request.Trigger switch
        {
            RemountTrigger.GameClosed => asPlanned,
            RemountTrigger.Confirmed confirmed => confirmed.Reviewed.PlanHash == plan.PlanHash,
            _ => false,
        };
        if (!apply || !plan.CanApply)
        {
            return new RemountPending(record, plan, asPlanned);
        }

        if (!request.Apply.IsAvailable)
        {
            return new RemountUnavailable(record, request.Apply);
        }

        var outcome = await mounts.ExecuteAsync(
            new MountApplication(
                new DeploymentRequest(request.OperationId, request.InstallationId, plan, observed, request.ProbeGame, request.ReadBuild, request.GameClosedDeclared),
                request.Apply),
            progress,
            cancellationToken).ConfigureAwait(false);
        if (outcome is DeploymentConfirmed)
        {
            pending.Clear();
        }

        return new RemountApplied(outcome);
    }
}

public sealed record RemountRequest(
    RemountTrigger Trigger,
    Guid OperationId,
    string InstallationId,
    Capability Apply,
    Func<GameRunState> ProbeGame,
    Func<string> ReadBuild,
    bool GameClosedDeclared = false);

public abstract record RemountTrigger
{
    public sealed record AppStarted : RemountTrigger;

    public sealed record GameClosed : RemountTrigger;

    public sealed record Confirmed(DeploymentPlan Reviewed) : RemountTrigger;
}

public abstract record RemountOutcome;

public sealed record NoPendingRemount : RemountOutcome;

public sealed record RemountPending(PendingRemount Pending, DeploymentPlan Plan, bool AsPlanned) : RemountOutcome;

public sealed record RemountUnavailable(PendingRemount Pending, Capability Apply) : RemountOutcome;

public sealed record RemountApplied(DeploymentOutcome Outcome) : RemountOutcome;
