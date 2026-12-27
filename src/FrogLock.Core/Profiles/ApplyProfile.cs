using FrogLock.Core.Common;
using FrogLock.Core.Deployment;

namespace FrogLock.Core.Profiles;

public sealed class ApplyProfile(PlanProfile planner, SaveRevision revisions, ApplyDeployment deployment)
{
    public async Task<ProfileApplyOutcome> ExecuteAsync(ProfileApplication application, IProgress<OperationProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(application);
        var (reviewed, request, apply) = application;
        if (request.Plan.PlanHash != reviewed.Plan.PlanHash)
        {
            throw new ArgumentException("La petición a Deployment no lleva el plan revisado.", nameof(application));
        }

        if (request.InstallationId != reviewed.InstallationId)
        {
            return new ProfileNotApplied(new InstallationChanged(reviewed.InstallationId, request.InstallationId));
        }

        if (!apply.IsAvailable)
        {
            return new ProfileNotApplied(new ApplyUnavailable(apply));
        }

        if (!reviewed.Plan.CanApply)
        {
            return new ProfileNotApplied(new PlanBlocked(reviewed.Plan.Blockers));
        }

        var current = planner.Execute(reviewed.InstallationId, reviewed.Base);
        if (current.ProfileId != reviewed.ProfileId || current.Plan.PlanHash != reviewed.Plan.PlanHash)
        {
            return new ProfileNotApplied(new ReviewOutdated(current));
        }

        var revision = await revisions.ExecuteAsync(reviewed.ProfileId, current.ContentHash, request.OperationId, cancellationToken).ConfigureAwait(false);
        if (revision is null)
        {
            return new ProfileNotApplied(new ReviewOutdated(planner.Execute(reviewed.InstallationId, reviewed.Base)));
        }

        return new ProfileDeployed(revision, await deployment.ExecuteAsync(request, progress, cancellationToken).ConfigureAwait(false));
    }
}

public sealed record ProfileApplication(ProfilePlan Reviewed, DeploymentRequest Deployment, Capability Apply);

public abstract record ProfileApplyOutcome;

public sealed record ProfileDeployed(ProfileRevision Revision, DeploymentOutcome Outcome) : ProfileApplyOutcome;

public sealed record ProfileNotApplied(NotAppliedReason Reason) : ProfileApplyOutcome;

public abstract record NotAppliedReason;

public sealed record InstallationChanged(string Reviewed, string Selected) : NotAppliedReason;

public sealed record ApplyUnavailable(Capability Apply) : NotAppliedReason;

public sealed record PlanBlocked(IReadOnlyList<PlanBlocker> Blockers) : NotAppliedReason;

public sealed record ReviewOutdated(ProfilePlan Current) : NotAppliedReason;
