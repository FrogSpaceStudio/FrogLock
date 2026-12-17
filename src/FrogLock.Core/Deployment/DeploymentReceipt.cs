using FrogLock.Core.Common;

namespace FrogLock.Core.Deployment;

public sealed record DeploymentReceipt(Guid OperationId, string InstallationId, string PlanHash, string Build, DateTimeOffset ConfirmedAt);

public interface IReceiptStore
{
    void Save(WriteTransaction batch, DeploymentReceipt receipt);

    DeploymentReceipt? Find(Guid operationId);
}
