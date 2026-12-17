using FrogLock.Core.Common;
using FrogLock.Core.Operations;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.PlanReview;

public sealed class ApplyChosen(OperationQueue queue, IOperationLog log, InstallationState installations)
{
    public const string Input = "chosen";

    public async Task<bool> RequestAsync()
    {
        if (installations.InstallationId is not { } installationId || !CanReachTheGame(installations.Capabilities.Apply))
        {
            return false;
        }

        if (log.Unfinished().Any(operation => operation.Kind == OperationKind.Deployment && operation.Input == Input && operation.State == OperationState.Queued))
        {
            return true;
        }

        try
        {
            await queue.EnqueueAsync(OperationKind.Deployment, installationId, Input, CancellationToken.None).ConfigureAwait(false);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public static bool CanReachTheGame(Capability apply)
    {
        ArgumentNullException.ThrowIfNull(apply);
        return apply.IsAvailable || apply.Reason is CapabilityReason.GameRunning or CapabilityReason.SteamUpdating;
    }
}
