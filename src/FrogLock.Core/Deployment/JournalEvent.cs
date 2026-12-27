using FrogLock.Core.Deployment.ConfigFiles;

namespace FrogLock.Core.Deployment;

public abstract record JournalEvent;

public sealed record OperationBegun(Guid OperationId, string InstallationId, string PlanHash, string Build, DateTimeOffset At) : JournalEvent;

public sealed record StepsRegistered(IReadOnlyList<FileStep> Steps, GameInfoChange? GameInfo, ManagedManifest Manifest, bool GameClosedDeclared) : JournalEvent;

public sealed record GameInfoChange(string ExpectedSha256, string Sha256);

public sealed record ConfigFileRegistered(ConfigFile File, string? ExpectedSha256, string Sha256) : JournalEvent;

public sealed record StepDone(int Index) : JournalEvent;

public sealed record OperationStopped(StopReason Reason, string Detail) : JournalEvent;

public sealed record RecoveryStarted(RecoveryDirection Direction) : JournalEvent;

public sealed record OperationClosed(CloseOutcome Outcome, DateTimeOffset At) : JournalEvent;

public enum RecoveryDirection
{
    RollBack,

    Complete,
}

public enum StopReason
{
    GameStarted,

    CancelRequested,

    StepFailed,

    GameInfoChangedOutside,

    VerificationFailed,

    FinishAfterCommitFailed,
}

public enum CloseOutcome
{
    Aborted,

    Committed,

    RolledBack,

    Completed,
}
