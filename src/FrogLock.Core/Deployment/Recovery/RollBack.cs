namespace FrogLock.Core.Deployment.Recovery;

internal sealed class RollBack(IManagedTree tree, OperationClose close)
{
    public async Task<DeploymentOutcome> ExecuteAsync(RecoveryPlan plan, IJournalWriter journal)
    {
        if (!plan.View.Undo.Possible)
        {
            return new DeploymentBlocked(plan.View);
        }

        var operation = plan.Operation;
        if (plan.UndoGameInfo is { } gameInfo)
        {
            tree.Swap(operation, gameInfo, tree.FreeName(operation, GameInfoFiles.Undone), tree.FreeName(operation, GameInfoFiles.SetAsideOnRecovery));
        }

        foreach (var move in plan.UndoMoves)
        {
            tree.MoveChecked(operation, move);
        }

        await close.ExecuteAsync(operation, journal, CloseOutcome.RolledBack, plan.Registered.GameInfo?.ExpectedSha256).ConfigureAwait(false);
        return new DeploymentRolledBack(operation, plan.Missing);
    }
}
