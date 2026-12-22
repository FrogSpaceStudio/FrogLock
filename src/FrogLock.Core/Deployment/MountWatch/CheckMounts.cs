using FrogLock.Core.Common;
using FrogLock.Core.Deployment.GameInfo;
using FrogLock.Core.Store;

namespace FrogLock.Core.Deployment.MountWatch;

public sealed class CheckMounts(DeploymentPlanner planner, IBlobStore store)
{
    public MountCheck Execute(BaseState observed)
    {
        ArgumentNullException.ThrowIfNull(observed);
        var applied = planner.PlanMounts(observed, mounted: true);
        if (!GameInfoDocument.TryParse(observed.GameInfo, out var document, out _) || !GameInfoPatcher.TryReadBlock(document, out var mounted))
        {
            return new MountCheck(MountStatus.Unreadable, [], [], applied);
        }

        var notHeld = (observed.Manifest?.Files ?? [])
            .Where(entry => !Sha256.TryParse(entry.Sha256, out var sha) || store.HoldersOf(sha).Count == 0)
            .Select(entry => entry.Path)
            .Order(StringComparer.Ordinal)
            .ToList();
        if (notHeld.Count > 0)
        {
            return new MountCheck(MountStatus.OtherLibrary, mounted, notHeld, mounted.Count > 0 ? planner.PlanMounts(observed, mounted: false) : null);
        }

        return applied.Blockers.OfType<GameInfoRejected>().Any() ? new MountCheck(MountStatus.Unreadable, mounted, [], applied)
            : applied.GameInfo is null ? new MountCheck(MountStatus.InPlace, mounted, [], null)
            : applied.Unmounted.Count > 0 && mounted.SequenceEqual(DeploymentPlanner.FoldersOf(observed.Manifest)) ? new MountCheck(MountStatus.Shared, mounted, [], applied)
            : new MountCheck(MountStatus.Lost, mounted, [], applied);
    }
}

public sealed record MountCheck(MountStatus Status, IReadOnlyList<string> Mounted, IReadOnlyList<string> NotInLibrary, DeploymentPlan? Plan);

public enum MountStatus
{
    InPlace,

    Lost,

    Shared,

    OtherLibrary,

    Unreadable,
}
