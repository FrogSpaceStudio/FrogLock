using System.Globalization;
using FrogLock.Core.Common;
using FrogLock.Core.Store;

namespace FrogLock.Core.Deployment.Recovery;

internal sealed class OperationClose(IManagedTree tree, IBlobStore store, IWriteBatch writes, TimeProvider time)
{
    public async Task<StepPath?> ExecuteAsync(Guid operation, IJournalWriter journal, CloseOutcome outcome, string? expectedDisplaced)
    {
        StepPath? setAside = null;
        foreach (var file in tree.List(operation, PathArea.Staging))
        {
            var path = new StepPath(PathArea.Staging, file.Path);
            if (path == GameInfoFiles.Displaced && tree.Sha256Of(operation, path) != expectedDisplaced)
            {
                var free = tree.FreeName(operation, GameInfoFiles.SetAside);
                tree.Move(operation, new FileStep(StepKind.SetAside, path, free, null, file.Identity.Size, file.Identity));
                setAside = free;
                continue;
            }

            tree.DeleteIfUnchanged(operation, path, file.Identity);
        }

        tree.RemoveEmptyFolders(operation);
        var holder = operation.ToString();
        var references = store.ReferencesHeldBy(HolderKind.Operation).Where(reference => reference.Holder.Id == holder).ToList();
        await writes.ExecuteAsync(batch =>
        {
            foreach (var reference in references)
            {
                store.RemoveReference(batch, reference);
            }
        }, CancellationToken.None).ConfigureAwait(false);
        journal.Append(new OperationClosed(outcome, time.GetUtcNow()));
        return setAside;
    }
}

internal static class RecoveryMoves
{
    public static void MoveChecked(this IManagedTree tree, Guid operation, FileStep move)
    {
        if (move.Sha256 is { } sha256 && tree.Sha256Of(operation, move.From) != sha256)
        {
            throw new FailureException(new Failure(FailureCode.RecoveryFileChanged) { Subject = $"{move.From.Area}:{move.From.Path}" });
        }

        tree.Move(operation, move);
    }

    public static DisplacedGameInfo? Swap(this IManagedTree tree, Guid operation, GameInfoAction action, StepPath backup, StepPath setAside)
    {
        if (action.Stage is { } content)
        {
            tree.StageGameInfo(operation, action.Source, content);
        }

        if (action.CurrentSha256 is not { } current)
        {
            tree.RestoreGameInfo(operation, action.Source);
            return null;
        }

        if (action.KeepCopy is { } keep)
        {
            tree.KeepGameInfoCopy(keep);
        }

        return tree.ReplaceGameInfo(operation, action.Source, backup, setAside, current);
    }

    public static StepPath FreeName(this IManagedTree tree, Guid operation, StepPath path)
    {
        var dot = path.Path.LastIndexOf('.');
        var (stem, extension) = dot > path.Path.LastIndexOf('/') ? (path.Path[..dot], path.Path[dot..]) : (path.Path, "");
        var candidate = path;
        for (var number = 2; tree.IdentityOf(operation, candidate) is not null; number++)
        {
            candidate = path with { Path = string.Create(CultureInfo.InvariantCulture, $"{stem}-{number}{extension}") };
        }

        return candidate;
    }
}
