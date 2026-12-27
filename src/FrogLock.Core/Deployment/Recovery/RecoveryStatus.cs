using FrogLock.Core.Common;
using FrogLock.Core.Installations;

namespace FrogLock.Core.Deployment.Recovery;

public abstract record RecoveryStatus
{
    public abstract bool PausesApplyAndPlay { get; }
}

public sealed record NothingPending(DeploymentOutcome? Resolved) : RecoveryStatus
{
    public override bool PausesApplyAndPlay => false;
}

public sealed record RecoveryNeeded(InterruptedOperation Operation, RecoveryWait Wait) : RecoveryStatus
{
    public override bool PausesApplyAndPlay => true;
}

public sealed record RecoveryUnavailable(RecoveryObstacle Obstacle, string Detail) : RecoveryStatus
{
    public Failure? Cause { get; init; }

    public override bool PausesApplyAndPlay => true;
}

public enum RecoveryWait
{
    Choice,

    Blocked,

    GameNotClosed,
}

public enum RecoveryObstacle
{
    InstallationBusy,

    NewerVersion,

    Unreadable,

    Failed,

    WritesBlocked,

    GameNotClosed,
}

public sealed record RecoveryRequest(Func<GameRunState> ProbeGame, Func<string> ReadBuild, RecoveryDirection? Choice = null, bool GameClosedDeclared = false);
