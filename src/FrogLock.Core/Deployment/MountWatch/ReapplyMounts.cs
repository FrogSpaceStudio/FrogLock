using FrogLock.Core.Common;

namespace FrogLock.Core.Deployment.MountWatch;

public sealed class ReapplyMounts(ApplyDeployment deployment)
{
    public async Task<DeploymentOutcome> ExecuteAsync(MountApplication application, IProgress<OperationProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(application);
        if (application.Deployment.Plan.Steps.Count > 0)
        {
            throw new ArgumentException("Un plan de montajes no mueve archivos: este es de un perfil.", nameof(application));
        }

        return application.Apply.IsAvailable
            ? await deployment.ExecuteAsync(application.Deployment, progress, cancellationToken).ConfigureAwait(false)
            : new DeploymentAborted(new ApplyCapabilityUnavailable(application.Apply));
    }
}

public sealed record MountApplication(DeploymentRequest Deployment, Capability Apply);
