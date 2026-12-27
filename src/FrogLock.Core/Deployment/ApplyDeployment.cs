using FrogLock.Core.Common;
using FrogLock.Core.Deployment.GameInfo;
using FrogLock.Core.Deployment.Recovery;
using FrogLock.Core.Installations;
using FrogLock.Core.Store;

namespace FrogLock.Core.Deployment;

public sealed class ApplyDeployment(
    IManagedTree tree,
    IDeploymentJournal journal,
    IInstallationLock installationLock,
    IBlobStore store,
    IReceiptStore receipts,
    IWriteBatch writes,
    TimeProvider time)
{
    private readonly IManagedTree _tree = tree;
    private readonly IDeploymentJournal _journal = journal;
    private readonly IInstallationLock _lock = installationLock;
    private readonly IBlobStore _store = store;
    private readonly IReceiptStore _receipts = receipts;
    private readonly IWriteBatch _writes = writes;
    private readonly TimeProvider _time = time;

    public async Task<DeploymentOutcome> ExecuteAsync(DeploymentRequest request, IProgress<OperationProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var plan = request.Plan;
        if (!plan.CanApply)
        {
            return new DeploymentAborted(new PlanHasBlockers(plan.Blockers));
        }

        var unheld = plan.Steps.Where(step => step.Kind == StepKind.Retire && (!Sha256.TryParse(step.Sha256, out var sha) || _store.HoldersOf(sha).Count == 0))
            .Select(step => step.From.Path).ToList();
        if (unheld.Count > 0)
        {
            return new DeploymentAborted(new RetiresFilesNotInLibrary(unheld));
        }

        using var lease = _lock.TryAcquire(_tree.ManagedRoot);
        if (lease is null)
        {
            return new DeploymentAborted(new InstallationBusy());
        }

        var state = request.ProbeGame();
        if (!Allows(state, request.GameClosedDeclared))
        {
            return new DeploymentAborted(new GameNotClosed(state));
        }

        var unfinished = _journal.Scan().Where(entry => entry.Status != JournalStatus.Closed).ToList();
        if (unfinished.Count > 0)
        {
            return new DeploymentAborted(new UnfinishedOperation(unfinished));
        }

        var transaction = new Transaction(this, request, progress);
        var missing = transaction.RequiredBytes - _tree.AvailableBytes();
        if (missing > 0)
        {
            return new DeploymentAborted(new NotEnoughSpace(missing));
        }

        using var writer = _journal.Begin(new OperationBegun(request.OperationId, request.InstallationId, plan.PlanHash, request.Base.Build, _time.GetUtcNow()));
        return await transaction.RunAsync(writer, cancellationToken).ConfigureAwait(false);
    }

    private static bool Allows(GameRunState state, bool declaredClosed) =>
        state == GameRunState.Closed || (state == GameRunState.Unknown && declaredClosed);

    private sealed class Transaction(ApplyDeployment owner, DeploymentRequest request, IProgress<OperationProgress>? progress)
    {
        private readonly Guid _operation = request.OperationId;
        private readonly DeploymentPlan _plan = request.Plan;

        private readonly List<FileStep> _steps = [.. request.Plan.Steps];

        private readonly List<(StepPath Path, FileIdentity Identity)> _staged = [];

        private IJournalWriter _journal = null!;
        private ManagedManifest _target = null!;
        private DisplacedGameInfo? _displaced;
        private int _done;

        private IManagedTree Tree => owner._tree;

        public long RequiredBytes => _plan.RequiredBytes + (_plan.GameInfo is null ? 0 : request.Base.GameInfo.Length);

        private int Total => _plan.Steps.Count + (_plan.GameInfo is null ? 0 : 1);

        private IEnumerable<ArtifactRef> References =>
            _plan.Steps.Where(step => step.Kind == StepKind.Prepare).Select(step => step.From.Path).Distinct(StringComparer.Ordinal)
                .Select(sha => new ArtifactRef(Sha256.Parse(sha), new ArtifactHolder(HolderKind.Operation, _operation.ToString())));

        public async Task<DeploymentOutcome> RunAsync(IJournalWriter journal, CancellationToken cancellationToken)
        {
            _journal = journal;
            AbortReason? abort;
            try
            {
                await owner._writes.ExecuteAsync(batch =>
                {
                    foreach (var reference in References)
                    {
                        owner._store.AddReference(batch, reference);
                    }
                }, cancellationToken).ConfigureAwait(false);
                Prepare(cancellationToken);
                abort = Preconditions(cancellationToken);
                if (abort is null)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Register();
                }
            }
            catch (OperationCanceledException)
            {
                await AbortAsync().ConfigureAwait(false);
                throw;
            }
            catch (NotEnoughSpaceException)
            {
                await AbortAsync().ConfigureAwait(false);
                return new DeploymentAborted(new NotEnoughSpace(Math.Max(1, RequiredBytes - Tree.AvailableBytes())));
            }
#pragma warning disable CA1031
            catch (Exception exception)
#pragma warning restore CA1031
            {
                await AbortAsync().ConfigureAwait(false);
                return new DeploymentAborted(new PreparationFailed(Failure.Of(exception)));
            }

            if (abort is not null)
            {
                await AbortAsync().ConfigureAwait(false);
                return new DeploymentAborted(abort);
            }

            return await ApplyAsync(cancellationToken).ConfigureAwait(false);
        }

        private void Prepare(CancellationToken cancellationToken)
        {
            for (var index = 0; index < _steps.Count; index++)
            {
                if (_steps[index].Kind == StepKind.Prepare)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var identity = Tree.Prepare(_operation, _steps[index]);
                    _staged.Add((_steps[index].To, identity));
                    _steps[index] = _steps[index] with { Identity = identity };
                    Report();
                }
            }

            if (_plan.GameInfo is { } gameInfo)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Tree.KeepGameInfoCopy(request.Base.GameInfo);
                _staged.Add((GameInfoFiles.Staged, Tree.StageGameInfo(_operation, GameInfoFiles.Staged, gameInfo.Bytes)));
            }

            var prepared = _staged.ToDictionary(file => file.Path, file => file.Identity);
            for (var index = 0; index < _steps.Count; index++)
            {
                if (_steps[index].Kind == StepKind.Place)
                {
                    _steps[index] = _steps[index] with { Identity = prepared[_steps[index].From] };
                }
            }
        }

        private AbortReason? Preconditions(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = Tree.Observe(request.ReadBuild());
            if (!current.Reproduces(request.Base))
            {
                return new PlanOutdated(Marked(current, []), []);
            }

            var changed = new List<string>();
            foreach (var step in _plan.Steps.Where(step => step.Kind == StepKind.Retire))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Tree.Sha256Of(_operation, step.From) != step.Sha256)
                {
                    changed.Add(step.From.Path);
                }
            }

            if (changed.Count > 0)
            {
                return new PlanOutdated(Marked(current, changed), changed);
            }

            var state = request.ProbeGame();
            return Allows(state, request.GameClosedDeclared) ? null : new GameNotClosed(state);
        }

        private BaseState Marked(BaseState current, List<string> changed)
        {
            var before = request.Base.Files.Where(file => file.ContentChanged).Select(file => (file.Path, file.Identity)).ToHashSet();
            return current with
            {
                Files = [.. current.Files.Select(file => file with
                {
                    ContentChanged = before.Contains((file.Path, file.Identity)) || changed.Contains(file.Path, StringComparer.Ordinal),
                })],
            };
        }

        private void Register()
        {
            var leaving = _steps.Where(step => step.Kind is StepKind.Retire or StepKind.SetAside or StepKind.RenumberOut)
                .Select(step => step.From.Path).ToHashSet(StringComparer.Ordinal);
            var observed = request.Base.Files.ToDictionary(file => file.Path, StringComparer.Ordinal);
            var kept = (request.Base.Manifest?.Files ?? []).Where(entry => !leaving.Contains(entry.Path)
                && observed.TryGetValue(entry.Path, out var file) && file is { ContentChanged: false } && file.Identity == entry.Identity);
            var arriving = _steps.Where(step => step.Kind is StepKind.RenumberIn or StepKind.Place)
                .Select(step => new ManifestEntry(step.To.Path, step.Sha256!, step.Identity!.Value));
            _target = new ManagedManifest(_operation.ToString(), [.. kept.Concat(arriving).OrderBy(entry => entry.Path, StringComparer.Ordinal)]);
            var gameInfo = _plan.GameInfo is { } change ? new GameInfoChange(change.ExpectedSha256, change.Sha256) : null;
            _journal.Append(new StepsRegistered(_steps, gameInfo, _target, request.GameClosedDeclared));
        }

        private async Task<DeploymentOutcome> ApplyAsync(CancellationToken cancellationToken)
        {
            for (var index = 0; index < _steps.Count; index++)
            {
                if (_steps[index].Kind == StepKind.Prepare)
                {
                    continue;
                }

                if (Boundary(cancellationToken) is { } stop)
                {
                    return await StopAtBoundaryAsync(stop.Reason, stop.Detail).ConfigureAwait(false);
                }

                if (Attempt(() => Tree.Move(_operation, _steps[index])) is { } failure)
                {
                    return Stop(StopReason.StepFailed, $"#{index} {_steps[index].Kind} {_steps[index].From.Path}: {failure}");
                }

                _journal.Append(new StepDone(index));
                Report();
            }

            if (_plan.GameInfo is { } gameInfo)
            {
                if (Boundary(cancellationToken) is { } stop)
                {
                    return await StopAtBoundaryAsync(stop.Reason, stop.Detail).ConfigureAwait(false);
                }

                if (Attempt(() => _displaced = Tree.ReplaceGameInfo(_operation, GameInfoFiles.Staged, GameInfoFiles.Displaced, GameInfoFiles.SetAside, gameInfo.ExpectedSha256)) is { } failure)
                {
                    return Stop(StopReason.StepFailed, $"gameinfo.gi: {failure}");
                }

                _journal.Append(new StepDone(_steps.Count));
                Report();
                if (_displaced is { AsExpected: false } displaced)
                {
                    return Stop(StopReason.GameInfoChangedOutside, $"recovered/{_operation}/gameinfo.gi ({displaced.Sha256})");
                }
            }

            if (Boundary(cancellationToken) is { } beforeVerify)
            {
                return await StopAtBoundaryAsync(beforeVerify.Reason, beforeVerify.Detail).ConfigureAwait(false);
            }

            var differences = new List<string>();
            if (Attempt(() => differences = Verify()) is { } unreadable)
            {
                return Stop(StopReason.VerificationFailed, unreadable);
            }

            if (differences.Count > 0)
            {
                return Stop(StopReason.VerificationFailed, string.Join(", ", differences));
            }

            if (Attempt(() => Tree.ReplaceManifest(_target)) is { } notReplaced)
            {
                return Stop(StopReason.StepFailed, $"manifest.json: {notReplaced}");
            }

            return await ConfirmAsync().ConfigureAwait(false);
        }

        private List<string> Verify()
        {
            var current = Tree.Observe(request.Base.Build);
            var expected = _target.Files.Select(entry => (entry.Path, entry.Identity)).ToHashSet();
            var found = current.Files.Select(file => (file.Path, file.Identity)).ToHashSet();
            var differences = found.Except(expected).Concat(expected.Except(found)).Select(file => file.Path).Distinct().Order(StringComparer.Ordinal).ToList();
            var gameInfo = _plan.GameInfo?.Sha256 ?? CanonicalHash.Of(request.Base.GameInfo.Span);
            if (CanonicalHash.Of(current.GameInfo.Span) != gameInfo || !GameInfoDocument.TryParse(current.GameInfo, out _, out _))
            {
                differences.Add(GameInfoFiles.Current.Path);
            }

            return differences;
        }

        private async Task<DeploymentOutcome> ConfirmAsync()
        {
            var confirmedAt = DateTimeOffset.FromUnixTimeMilliseconds(owner._time.GetUtcNow().ToUnixTimeMilliseconds());
            var receipt = new DeploymentReceipt(_operation, request.InstallationId, _plan.PlanHash, request.Base.Build, confirmedAt);
            try
            {
                await owner._writes.ExecuteAsync(batch =>
                {
                    owner._receipts.Save(batch, receipt);
                    owner._store.HoldExactly(batch, receipt.Holder, _target.Artifacts);
                }, CancellationToken.None).ConfigureAwait(false);
                foreach (var retired in _steps.Where(step => step.Kind == StepKind.Retire))
                {
                    if (!Tree.DeleteIfUnchanged(_operation, retired.To, retired.Identity!.Value))
                    {
                        Tree.Move(_operation, new FileStep(StepKind.SetAside, retired.To, new StepPath(PathArea.Recovered, retired.From.Path), null, retired.Size, null));
                    }
                }

                if (_displaced is { } displaced)
                {
                    Tree.DeleteIfUnchanged(_operation, GameInfoFiles.Displaced, displaced.Identity);
                }

                await CloseAsync(CloseOutcome.Committed).ConfigureAwait(false);
            }
#pragma warning disable CA1031
            catch (Exception exception)
#pragma warning restore CA1031
            {
                return Stop(StopReason.FinishAfterCommitFailed, exception.Message);
            }

            return new DeploymentConfirmed(receipt);
        }

        private async Task AbortAsync()
        {
            foreach (var (path, identity) in _staged)
            {
                Tree.DeleteIfUnchanged(_operation, path, identity);
            }

            await CloseAsync(CloseOutcome.Aborted).ConfigureAwait(false);
        }

        private async Task CloseAsync(CloseOutcome outcome)
        {
            Tree.RemoveEmptyFolders(_operation);
            await owner._writes.ExecuteAsync(batch =>
            {
                foreach (var reference in References)
                {
                    owner._store.RemoveReference(batch, reference);
                }
            }, CancellationToken.None).ConfigureAwait(false);
            _journal.Append(new OperationClosed(outcome, owner._time.GetUtcNow()));
        }

        private (StopReason Reason, string Detail)? Boundary(CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return (StopReason.CancelRequested, "");
            }

            var state = request.ProbeGame();
            return Allows(state, request.GameClosedDeclared) ? null : (StopReason.GameStarted, state.ToString());
        }

        private DeploymentInterrupted Stop(StopReason reason, string detail)
        {
            _journal.Append(new OperationStopped(reason, detail));
            return new DeploymentInterrupted(reason, detail);
        }

        private async Task<DeploymentOutcome> StopAtBoundaryAsync(StopReason reason, string detail)
        {
            var interrupted = Stop(reason, detail);
            if (reason != StopReason.CancelRequested || !Allows(request.ProbeGame(), request.GameClosedDeclared))
            {
                return interrupted;
            }

            try
            {
                var plan = RecoveryPlan.Assess(_operation, owner._journal.Read(_operation), Tree, request.ReadBuild());
                var close = new OperationClose(Tree, owner._store, owner._writes, owner._time);
                return await new RollBack(Tree, close).ExecuteAsync(plan, _journal).ConfigureAwait(false) is DeploymentRolledBack rolledBack
                    ? rolledBack
                    : interrupted;
            }
#pragma warning disable CA1031
            catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
            {
                return interrupted;
            }
        }

        private static string? Attempt(Action action)
        {
            try
            {
                action();
                return null;
            }
#pragma warning disable CA1031
            catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
            {
                return exception.Message;
            }
        }

        private void Report() => progress?.Report(new OperationProgress(++_done, Total));
    }
}

public sealed record DeploymentRequest(
    Guid OperationId,
    string InstallationId,
    DeploymentPlan Plan,
    BaseState Base,
    Func<GameRunState> ProbeGame,
    Func<string> ReadBuild,
    bool GameClosedDeclared = false);
