using FrogLock.Core.Common;
using FrogLock.Core.Installations;
using FrogLock.Core.Store;

namespace FrogLock.Core.Deployment.Recovery;

public sealed class RecoverInterruptedOperation(
    IManagedTree tree,
    IDeploymentJournal journal,
    IInstallationLock installationLock,
    IBlobStore store,
    IReceiptStore receipts,
    IWriteBatch writes,
    TimeProvider time)
{
    private readonly OperationClose _close = new(tree, store, writes, time);

    public async Task<RecoveryStatus> ExecuteAsync(RecoveryRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (TryLock(out var acquired) is { } unavailable)
        {
            return unavailable;
        }

        using var lease = acquired;
        DeploymentOutcome? resolved = null;
        var closed = new HashSet<Guid?>();
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var journals = journal.Scan();
                if (journals.FirstOrDefault(entry => entry.Status == JournalStatus.NewerVersion) is { } newer)
                {
                    return new RecoveryUnavailable(RecoveryObstacle.NewerVersion, $"{newer.OperationId}");
                }

                var open = journals.Where(entry => entry.Status == JournalStatus.Open).OrderBy(entry => entry.OperationId).FirstOrDefault();
                if (open is null)
                {
                    await ReleaseReferencesAsync().ConfigureAwait(false);
                    await RebuildReceiptAsync().ConfigureAwait(false);
                    await HoldInstallationAsync().ConfigureAwait(false);
                    return new NothingPending(resolved);
                }

                if (!closed.Add(open.OperationId))
                {
                    return new RecoveryUnavailable(RecoveryObstacle.Failed, $"{open.OperationId}")
                    {
                        Cause = new Failure(FailureCode.RecoveryJournalStillOpen) { Detail = $"{open.OperationId}" },
                    };
                }

                var step = await RecoverAsync(open, request).ConfigureAwait(false);
                if (step is not NothingPending { Resolved: { } outcome })
                {
                    return step;
                }

                resolved = outcome;
            }
        }
#pragma warning disable CA1031
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return new RecoveryUnavailable(RecoveryObstacle.Failed, "") { Cause = Failure.Of(exception) };
        }
    }

    private RecoveryUnavailable? TryLock(out IDisposable? lease)
    {
        try
        {
            lease = installationLock.TryAcquire(tree.ManagedRoot);
            return lease is null ? new RecoveryUnavailable(RecoveryObstacle.InstallationBusy, tree.ManagedRoot) : null;
        }
#pragma warning disable CA1031
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
            lease = null;
            return new RecoveryUnavailable(RecoveryObstacle.Failed, tree.ManagedRoot) { Cause = Failure.Of(exception) };
        }
    }

    internal static bool GameClosed(RecoveryRequest request)
    {
        var state = request.ProbeGame();
        return state == GameRunState.Closed || (state == GameRunState.Unknown && request.GameClosedDeclared);
    }

    private async Task<RecoveryStatus> RecoverAsync(JournalEntry entry, RecoveryRequest request)
    {
        if (entry.OperationId is not { } operation || journal.Read(operation) is not [OperationBegun begun, ..] events || begun.OperationId != operation)
        {
            return new RecoveryUnavailable(RecoveryObstacle.Unreadable, $"{entry.OperationId}");
        }

        if (events.OfType<ConfigFileRegistered>().Any())
        {
            return new RecoveryUnavailable(RecoveryObstacle.WritesBlocked, tree.ManagedRoot);
        }

        if (events.OfType<StepsRegistered>().SingleOrDefault() is not { } registered)
        {
            using var writer = journal.Reopen(operation);
            await _close.ExecuteAsync(operation, writer, CloseOutcome.Aborted, null).ConfigureAwait(false);
            return new NothingPending(new DeploymentAborted(new InterruptedBeforeRegistration(operation)));
        }

        if (tree.ReadManifest()?.OperationId == registered.Manifest.OperationId)
        {
            using var writer = journal.Reopen(operation);
            return new NothingPending(new DeploymentCompleted(await FinishAsync(begun, registered, writer).ConfigureAwait(false)));
        }

        var plan = RecoveryPlan.Assess(operation, events, tree, request.ReadBuild());
        var chosen = plan.View.Chosen;
        if ((request.Choice ?? chosen) is not { } direction)
        {
            return new RecoveryNeeded(plan.View, plan.View.IsBlocked ? RecoveryWait.Blocked : RecoveryWait.Choice);
        }

        if (!(direction == RecoveryDirection.RollBack ? plan.View.Undo : plan.View.Complete).Possible)
        {
            return new RecoveryNeeded(plan.View, RecoveryWait.Blocked);
        }

        if (!GameClosed(request))
        {
            return new RecoveryNeeded(plan.View, RecoveryWait.GameNotClosed);
        }

        using (var writer = journal.Reopen(operation))
        {
            if (direction != chosen)
            {
                writer.Append(new RecoveryStarted(direction));
            }

            try
            {
                var outcome = direction == RecoveryDirection.RollBack
                    ? await new RollBack(tree, _close).ExecuteAsync(plan, writer).ConfigureAwait(false)
                    : await CompleteAsync(plan, writer).ConfigureAwait(false);
                return outcome is DeploymentBlocked blocked ? new RecoveryNeeded(blocked.Operation, RecoveryWait.Blocked) : new NothingPending(outcome);
            }
#pragma warning disable CA1031
            catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
            {
                var again = RecoveryPlan.Assess(operation, journal.Read(operation), tree, request.ReadBuild());
                if ((direction == RecoveryDirection.RollBack ? again.View.Undo : again.View.Complete).Possible)
                {
                    return new RecoveryUnavailable(RecoveryObstacle.Failed, "") { Cause = Failure.Of(exception) };
                }

                return new RecoveryNeeded(again.View, RecoveryWait.Blocked);
            }
        }
    }

    private async Task<DeploymentOutcome> CompleteAsync(RecoveryPlan plan, IJournalWriter writer)
    {
        var operation = plan.Operation;
        foreach (var move in plan.CompleteMoves)
        {
            tree.MoveChecked(operation, move);
        }

        if (plan.CompleteGameInfo is { } gameInfo
            && tree.Swap(operation, gameInfo, GameInfoFiles.Displaced, GameInfoFiles.SetAside) is { AsExpected: false })
        {
            throw new FailureException(new Failure(FailureCode.RecoveryGameInfoChangedOutside));
        }

        var expected = plan.CompleteManifest.Files.Select(entry => (entry.Path, entry.Identity)).ToHashSet();
        var found = tree.List(operation, PathArea.Game).Select(file => (file.Path, file.Identity)).ToHashSet();
        var gameInfoSha = plan.Registered.GameInfo?.Sha256;
        if (!found.SetEquals(expected) || (gameInfoSha is not null && tree.Sha256Of(operation, GameInfoFiles.Current) != gameInfoSha))
        {
            throw new FailureException(new Failure(FailureCode.RecoveryTreeMismatch));
        }

        tree.ReplaceManifest(plan.CompleteManifest);
        return new DeploymentCompleted(await FinishAsync(plan.Begun, plan.Registered, writer).ConfigureAwait(false));
    }

    private async Task<DeploymentReceipt> FinishAsync(OperationBegun begun, StepsRegistered registered, IJournalWriter writer)
    {
        var operation = begun.OperationId;
        var receipt = receipts.Find(operation) ?? Receipt(begun, time.GetUtcNow());
        await writes.ExecuteAsync(batch => receipts.Save(batch, receipt), CancellationToken.None).ConfigureAwait(false);
        foreach (var retired in registered.Steps.Where(step => step.Kind == StepKind.Retire))
        {
            if (!tree.DeleteIfUnchanged(operation, retired.To, retired.Identity!.Value) && tree.IdentityOf(operation, retired.To) is { } changed)
            {
                var aside = tree.FreeName(operation, new StepPath(PathArea.Recovered, retired.From.Path));
                tree.Move(operation, new FileStep(StepKind.SetAside, retired.To, aside, null, changed.Size, changed));
            }
        }

        await _close.ExecuteAsync(operation, writer, CloseOutcome.Completed, registered.GameInfo?.ExpectedSha256).ConfigureAwait(false);
        return receipt;
    }

    private async Task ReleaseReferencesAsync()
    {
        var orphans = store.ReferencesHeldBy(HolderKind.Operation);
        if (orphans.Count > 0)
        {
            await writes.ExecuteAsync(batch =>
            {
                foreach (var reference in orphans)
                {
                    store.RemoveReference(batch, reference);
                }
            }, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async Task RebuildReceiptAsync()
    {
        if (!Guid.TryParse(tree.ReadManifest()?.OperationId, out var operation) || receipts.Find(operation) is not null
            || journal.Read(operation) is not [OperationBegun begun, ..] events)
        {
            return;
        }

        var receipt = Receipt(begun, events.OfType<OperationClosed>().FirstOrDefault()?.At ?? time.GetUtcNow());
        await writes.ExecuteAsync(batch => receipts.Save(batch, receipt), CancellationToken.None).ConfigureAwait(false);
    }

    private async Task HoldInstallationAsync()
    {
        if (tree.ReadManifest() is { } manifest && Guid.TryParse(manifest.OperationId, out var operation) && receipts.Find(operation) is { } receipt)
        {
            await writes.ExecuteAsync(batch => store.HoldExactly(batch, receipt.Holder, manifest.Artifacts), CancellationToken.None).ConfigureAwait(false);
        }
    }

    private static DeploymentReceipt Receipt(OperationBegun begun, DateTimeOffset at) =>
        new(begun.OperationId, begun.InstallationId, begun.PlanHash, begun.Build, DateTimeOffset.FromUnixTimeMilliseconds(at.ToUnixTimeMilliseconds()));
}
