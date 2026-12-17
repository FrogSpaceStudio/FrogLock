using FrogLock.Core.Common;
using FrogLock.Core.Deployment.Recovery;
using FrogLock.Core.Installations;

namespace FrogLock.Core.Deployment;

public abstract record DeploymentOutcome;

public sealed record DeploymentConfirmed(DeploymentReceipt Receipt) : DeploymentOutcome;

public sealed record DeploymentAborted(AbortReason Reason) : DeploymentOutcome;

public sealed record DeploymentInterrupted(StopReason Reason, string Detail) : DeploymentOutcome;

public sealed record DeploymentRolledBack(Guid OperationId, IReadOnlyList<string> Missing) : DeploymentOutcome;

public sealed record DeploymentCompleted(DeploymentReceipt Receipt) : DeploymentOutcome;

public sealed record DeploymentBlocked(InterruptedOperation Operation) : DeploymentOutcome;

public abstract record AbortReason;

public sealed record PlanHasBlockers(IReadOnlyList<PlanBlocker> Blockers) : AbortReason;

public sealed record InstallationBusy : AbortReason;

public sealed record UnfinishedOperation(IReadOnlyList<JournalEntry> Journals) : AbortReason;

public sealed record GameNotClosed(GameRunState State) : AbortReason;

public sealed record ApplyCapabilityUnavailable(Capability Apply) : AbortReason;

public sealed record RetiresFilesNotInLibrary(IReadOnlyList<string> Paths) : AbortReason;

public sealed record NotEnoughSpace(long MissingBytes) : AbortReason;

public sealed record PlanOutdated(BaseState Current, IReadOnlyList<string> ChangedOutside) : AbortReason;

public sealed record PreparationFailed(Failure Cause) : AbortReason;

public sealed record InterruptedBeforeRegistration(Guid OperationId) : AbortReason;
