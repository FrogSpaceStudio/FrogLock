using System.Collections.Concurrent;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment;
using FrogLock.Core.Deployment.ForeignContent;
using FrogLock.Core.Installations;
using FrogLock.Core.Operations;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Tools;

public sealed record PendingMoveOut(string InstallationId, DeploymentPlan Plan, BaseState Base, string Destination, bool GameClosedDeclared);

public sealed class PendingMoveOuts
{
    private readonly ConcurrentDictionary<Guid, PendingMoveOut> _pending = new();
    private readonly ConcurrentDictionary<Guid, MoveOutResult> _results = new();

    public Guid Keep(PendingMoveOut moveOut)
    {
        var key = Guid.CreateVersion7();
        _pending[key] = moveOut;
        return key;
    }

    public PendingMoveOut? Take(Guid key) => _pending.TryRemove(key, out var moveOut) ? moveOut : null;

    public void Record(Guid operation, MoveOutResult result) => _results[operation] = result;

    public MoveOutResult? ResultOf(Guid operation) => _results.GetValueOrDefault(operation);
}

public sealed class MoveOutWork(PendingMoveOuts pending, InstallationState installations, ProbeGameState probe)
{
    public async Task ExecuteAsync(Operation operation, IProgress<OperationProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        var moveOut = Guid.TryParse(operation.Input, out var key) ? pending.Take(key) : null;
        if (moveOut is null)
        {
            throw new FailureException(new Failure(FailureCode.MoveOutLost));
        }

        if (installations.Selected is not { } selected || installations.Ports is not { } ports || selected.Id.ToString() != moveOut.InstallationId)
        {
            throw new FailureException(new Failure(FailureCode.MoveOutNoInstallation));
        }

        var request = new DeploymentRequest(operation.Id, moveOut.InstallationId, moveOut.Plan, moveOut.Base,
            () => probe.Execute(selected.Installation), installations.ReadBuild, moveOut.GameClosedDeclared);
        var result = await ports.MoveOut.ExecuteAsync(new MoveOutRequest(request, moveOut.Destination, installations.EvaluateNow().Apply), progress, cancellationToken)
            .ConfigureAwait(false);
        pending.Record(operation.Id, result);
        if (FailureOf(result, moveOut.Destination) is { } failure)
        {
            throw new FailureException(failure);
        }
    }

    internal static Failure? FailureOf(MoveOutResult result, string destination)
    {
        ArgumentNullException.ThrowIfNull(result);
        var copies = result.Copies.Count > 0 ? destination : null;
        return result.Outcome switch
        {
            DeploymentConfirmed => null,
            DeploymentInterrupted interrupted =>
                new Failure(FailureCode.MoveOutStopped) { Number = (long)interrupted.Reason, Detail = interrupted.Detail, Subject = destination },
            DeploymentAborted { Reason: var reason } => reason switch
            {
                ApplyCapabilityUnavailable { Apply: var apply } =>
                    new Failure(FailureCode.MoveOutUnavailable) { Number = (long)apply.Reason, Detail = apply.Detail, Cause = apply.Cause },
                DestinationOccupied occupied => new Failure(FailureCode.MoveOutDestinationOccupied) { Subject = occupied.Destination, Source = copies },
                PreparationFailed failed => new Failure(FailureCode.MoveOutPreparationFailed) { Cause = failed.Cause, Source = copies },
                InstallationBusy => new Failure(FailureCode.MoveOutInstallationBusy) { Source = copies },
                UnfinishedOperation => new Failure(FailureCode.MoveOutUnfinishedOperation) { Source = copies },
                GameNotClosed notClosed => new Failure(FailureCode.MoveOutGameNotClosed) { Number = (long)notClosed.State, Source = copies },
                PlanOutdated => new Failure(FailureCode.MoveOutOutdated) { Source = copies },
                PlanHasBlockers => new Failure(FailureCode.MoveOutPlanBlocked),
                _ => new Failure(FailureCode.MoveOutAbortedUnknown) { Source = copies },
            },
            _ => new Failure(FailureCode.MoveOutUnknown),
        };
    }
}
