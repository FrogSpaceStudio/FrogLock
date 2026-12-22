using FrogLock.Core.Deployment.Drift;
using FrogLock.Core.Deployment.GameInfo;

namespace FrogLock.Core.Deployment;

public sealed record DeploymentPlan(
    string PlanHash,
    IReadOnlyList<FileStep> Steps,
    GameInfoStep? GameInfo,
    IReadOnlyList<PlanBlocker> Blockers,
    bool UnverifiedSearchPathsShape,
    IReadOnlyList<SearchPathEntry> EntriesBeforeBlock,
    long RequiredBytes)
{
    public IReadOnlyList<SearchPathEntry> EntriesAfterBlock { get; init; } = [];

    public IReadOnlyList<SearchPathEntry> Unmounted { get; init; } = [];

    public bool CanApply => Blockers.Count == 0;

    public bool IsEmpty => Steps.Count == 0 && GameInfo is null && Blockers.Count == 0;
}

public sealed record FileStep(StepKind Kind, StepPath From, StepPath To, string? Sha256, long Size, FileIdentity? Identity);

public enum StepKind
{
    Prepare,

    SetAside,

    Retire,

    RenumberOut,

    RenumberIn,

    Place,
}

public readonly record struct StepPath(PathArea Area, string Path);

public enum PathArea
{
    Game,
    Store,
    Staging,
    Trash,
    Recovered,
}

public sealed record GameInfoStep(string ExpectedSha256, byte[] Bytes, string Sha256);

public abstract record PlanBlocker;

public sealed record CapacityExceeded(Layer Layer, int Sets) : PlanBlocker
{
    public int Capacity => SlotAllocator.CapacityOf(Layer);
}

public sealed record ForeignFile(string Path) : PlanBlocker;

public sealed record ApprovalRequired(string SetId) : PlanBlocker;

public sealed record MissingFromStore(string SetId, string Sha256) : PlanBlocker;

public sealed record GameInfoRejected(GameInfoRejection Rejection) : PlanBlocker;

public sealed record UnresolvedDrift(string Path, FileDrift Drift) : PlanBlocker;
