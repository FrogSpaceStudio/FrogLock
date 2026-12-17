namespace FrogLock.Core.Deployment.Recovery;

public sealed record InterruptedOperation(
    Guid OperationId,
    StopReason? StoppedBecause,
    RecoveryDirection? Chosen,
    RecoveryChoice Undo,
    RecoveryChoice Complete,
    IReadOnlyList<RecoveryFile> Files,
    string RecoveredFolder)
{
    public bool IsBlocked => !Undo.Possible && !Complete.Possible;

    public IReadOnlyList<StepPath> SetAsideCandidates =>
        [.. Undo.Problems.Concat(Complete.Problems).OfType<UnexpectedFile>().Select(problem => problem.Location).Distinct()];
}

public sealed record RecoveryChoice(IReadOnlyList<RecoveryProblem> Problems)
{
    public bool Possible => Problems.Count == 0;
}

public sealed record RecoveryFile(StepKind Kind, string? Before, string? After, FilePosition Position, StepPath? Location);

public enum FilePosition
{
    NotMoved,

    Halfway,

    Moved,

    Missing,

    ChangedOutside,

    SetAside,
}

public abstract record RecoveryProblem;

public sealed record UnexpectedFile(StepPath Location, bool ChangedOutside) : RecoveryProblem;

public sealed record FileMissing(string Path) : RecoveryProblem;

public sealed record GameInfoProblem(GameInfoIssue Issue) : RecoveryProblem;

public sealed record BuildChanged(string Planned, string Current) : RecoveryProblem;

public enum GameInfoIssue
{
    ChangedOutside,

    ReplacedAnotherVersion,

    Unreadable,

    CopyMissing,

    StagedMissing,
}
