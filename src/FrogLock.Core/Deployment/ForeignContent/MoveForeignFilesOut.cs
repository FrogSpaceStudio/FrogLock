using FrogLock.Core.Common;
using FrogLock.Core.Store;

namespace FrogLock.Core.Deployment.ForeignContent;

public sealed class MoveForeignFilesOut(IManagedTree tree, ApplyDeployment apply)
{
    public async Task<MoveOutResult> ExecuteAsync(MoveOutRequest request, IProgress<OperationProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var deployment = request.Deployment;
        var plan = deployment.Plan;
        if (!request.Apply.IsAvailable)
        {
            return MoveOutResult.NotMoved(new ApplyCapabilityUnavailable(request.Apply));
        }

        if (!plan.CanApply)
        {
            return MoveOutResult.NotMoved(new PlanHasBlockers(plan.Blockers));
        }

        if (plan.GameInfo is not null || plan.Steps.Any(step => step is not { Kind: StepKind.SetAside, From.Area: PathArea.Game, Identity: not null }))
        {
            throw new ArgumentException("Solo se mueve fuera un plan de DeploymentPlanner.PlanMoveOut: apartar archivos del juego, sin tocar gameinfo.gi.", nameof(request));
        }

        var copies = new List<CopiedFile>();
        foreach (var step in plan.Steps)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var copy = tree.CopyOut(step.From, request.Destination, step.Identity!.Value);
                copies.Add(new CopiedFile(step.From.Path, copy.Destination, copy.Sha256, copy.Reused));
            }
            catch (DestinationOccupiedException occupied)
            {
                return MoveOutResult.NotMoved(new DestinationOccupied(occupied.Destination), copies);
            }
#pragma warning disable CA1031
            catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
            {
                return MoveOutResult.NotMoved(new PreparationFailed(exception is NotEnoughSpaceException space ? space.Failure : Failure.Of(exception)), copies);
            }
        }

        var outcome = await apply.ExecuteAsync(deployment, progress, cancellationToken).ConfigureAwait(false);
        if (outcome is not DeploymentConfirmed)
        {
            return new MoveOutResult(outcome, copies, []);
        }

        var left = new List<string>();
        foreach (var (step, copy) in plan.Steps.Zip(copies))
        {
            if (!RemoveSetAside(deployment.OperationId, step, copy))
            {
                left.Add(step.From.Path);
            }
        }

        try
        {
            tree.RemoveEmptyFolders(deployment.OperationId);
        }
#pragma warning disable CA1031
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
        }

        return new MoveOutResult(outcome, copies, left);
    }

    private bool RemoveSetAside(Guid operation, FileStep step, CopiedFile copy)
    {
        try
        {
            return tree.IdentityOf(operation, step.To) == step.Identity
                && tree.Sha256Of(operation, step.To) == copy.Sha256
                && tree.DeleteIfUnchanged(operation, step.To, step.Identity!.Value);
        }
#pragma warning disable CA1031
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return false;
        }
    }
}

public sealed record MoveOutRequest(DeploymentRequest Deployment, string Destination, Capability Apply);

public sealed record MoveOutResult(DeploymentOutcome Outcome, IReadOnlyList<CopiedFile> Copies, IReadOnlyList<string> LeftSetAside)
{
    public bool Moved => Outcome is DeploymentConfirmed;

    internal static MoveOutResult NotMoved(AbortReason reason, IReadOnlyList<CopiedFile>? copies = null) =>
        new(new DeploymentAborted(reason), copies ?? [], []);
}

public sealed record CopiedFile(string Path, string Destination, string Sha256, bool Reused);

public sealed record CopiedOut(string Destination, string Sha256, bool Reused);

public sealed class DestinationOccupiedException : Exception
{
    public DestinationOccupiedException(string destination)
        : base($"«{destination}» ya existe con otro contenido. No se pisa.") => Destination = destination;

    public DestinationOccupiedException()
        : this("")
    {
    }

    public DestinationOccupiedException(string message, Exception innerException)
        : base(message, innerException) => Destination = "";

    public string Destination { get; }
}

public sealed record DestinationOccupied(string Destination) : AbortReason;
