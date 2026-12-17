using System.Globalization;

namespace FrogLock.Core.Deployment.Recovery;

public sealed class Reconcile(IManagedTree tree, IDeploymentJournal journal, IInstallationLock installationLock)
{
    private const string Folder = "reconciled";

    public RecoveryStatus Execute(Guid operation, IReadOnlyList<StepPath> setAside, RecoveryRequest request)
    {
        ArgumentNullException.ThrowIfNull(setAside);
        ArgumentNullException.ThrowIfNull(request);
        using var lease = installationLock.TryAcquire(tree.ManagedRoot);
        if (lease is null)
        {
            return new RecoveryUnavailable(RecoveryObstacle.InstallationBusy, tree.ManagedRoot);
        }

        var events = journal.Read(operation);
        if (events is not [OperationBegun, ..] || !events.OfType<StepsRegistered>().Any() || events[^1] is OperationClosed)
        {
            return new RecoveryUnavailable(RecoveryObstacle.Unreadable, $"{operation}");
        }

        var plan = RecoveryPlan.Assess(operation, events, tree, request.ReadBuild());
        var moves = setAside.Distinct().Select(location => plan.Unexpected.TryGetValue(location, out var identity)
            ? new FileStep(StepKind.SetAside, location, Destination(location, identity), null, identity.Size, identity)
            : throw new ArgumentException($"{location.Area}:{location.Path} no es un archivo que impida recuperar.", nameof(setAside))).ToList();
        if (moves.Any(move => move.From.Area == PathArea.Game) && !RecoverInterruptedOperation.GameClosed(request))
        {
            return new RecoveryNeeded(plan.View, RecoveryWait.GameNotClosed);
        }

        foreach (var move in moves)
        {
            tree.Move(operation, move);
        }

        var view = RecoveryPlan.Assess(operation, events, tree, request.ReadBuild()).View;
        return new RecoveryNeeded(view, view.IsBlocked ? RecoveryWait.Blocked : RecoveryWait.Choice);
    }

    internal static StepPath Destination(StepPath from, FileIdentity identity) =>
        new(PathArea.Recovered, string.Create(CultureInfo.InvariantCulture, $"{Folder}/{identity.FileId:x16}/{AreaName(from.Area)}/{from.Path}"));

    internal static StepPath? OriginOf(string recoveredPath)
    {
        if (recoveredPath.Split('/', 4) is not [Folder, _, var area, var path])
        {
            return null;
        }

        foreach (var value in (ReadOnlySpan<PathArea>)[PathArea.Game, PathArea.Staging, PathArea.Trash, PathArea.Recovered])
        {
            if (AreaName(value) == area)
            {
                return new StepPath(value, path);
            }
        }

        return null;
    }

    private static string AreaName(PathArea area) => area switch
    {
        PathArea.Game => "game",
        PathArea.Staging => "staging",
        PathArea.Trash => "trash",
        PathArea.Recovered => "recovered",
        _ => throw new ArgumentOutOfRangeException(nameof(area), area, "El almacén no es una zona de la operación."),
    };
}
