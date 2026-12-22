using FrogLock.Core.Common;
using FrogLock.Core.Operations;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.PlanReview;

public sealed class ApplyChosen(OperationQueue queue, IOperationLog log, InstallationState installations)
{
    public const string Input = "chosen";

    public const string AutomaticInput = "chosen-automatic";

    public static bool IsImporting(IEnumerable<Operation> unfinished) => unfinished.Any(operation => operation.Kind == OperationKind.Migration);

    public async Task<bool> RequestAsync(bool automatic = false)
    {
        if (installations.InstallationId is not { } installationId || !CanReachTheGame(installations.Capabilities.Apply))
        {
            return false;
        }

        var unfinished = log.Unfinished();
        if (automatic && IsImporting(unfinished))
        {
            return false;
        }

        if (unfinished.Any(operation => operation.Kind == OperationKind.Deployment && operation.State == OperationState.Queued
            && (operation.Input == Input || (automatic && operation.Input == AutomaticInput))))
        {
            return true;
        }

        try
        {
            await queue.EnqueueAsync(OperationKind.Deployment, installationId, automatic ? AutomaticInput : Input, CancellationToken.None).ConfigureAwait(false);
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
