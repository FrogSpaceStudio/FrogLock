using FrogLock.Core.Common;
using FrogLock.Core.Store;

namespace FrogLock.Core.Deployment;

public sealed record DeploymentReceipt(Guid OperationId, string InstallationId, string PlanHash, string Build, DateTimeOffset ConfirmedAt)
{
    public ArtifactHolder Holder => new(HolderKind.Installation, InstallationId);
}

public interface IReceiptStore
{
    void Save(WriteTransaction batch, DeploymentReceipt receipt);

    DeploymentReceipt? Find(Guid operationId);
}
