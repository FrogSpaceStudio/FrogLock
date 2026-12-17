using System.Runtime.Versioning;
using FrogLock.Core.Common;
using FrogLock.Core.Deployment;
using FrogLock.Infrastructure.Persistence;

namespace FrogLock.Infrastructure.Deployment;

[SupportedOSPlatform("windows")]
internal sealed class SqliteReceiptStore(SqliteConnectionFactory database) : IReceiptStore
{
    public void Save(WriteTransaction batch, DeploymentReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        using var command = SqliteWriteQueue.Command(batch, """
            INSERT INTO deployment_receipt (operation_id, installation_id, plan_hash, build, confirmed_at)
            VALUES ($operationId, $installationId, $planHash, $build, $confirmedAt)
            ON CONFLICT (operation_id) DO NOTHING;
            """);
        command.Parameters.AddWithValue("$operationId", receipt.OperationId.ToString());
        command.Parameters.AddWithValue("$installationId", receipt.InstallationId);
        command.Parameters.AddWithValue("$planHash", receipt.PlanHash);
        command.Parameters.AddWithValue("$build", receipt.Build);
        command.Parameters.AddWithValue("$confirmedAt", receipt.ConfirmedAt.ToUnixTimeMilliseconds());
        command.ExecuteNonQuery();
    }

    public DeploymentReceipt? Find(Guid operationId)
    {
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT installation_id, plan_hash, build, confirmed_at FROM deployment_receipt WHERE operation_id = $operationId;
            """;
        command.Parameters.AddWithValue("$operationId", operationId.ToString());
        using var reader = command.ExecuteReader();
        return reader.Read()
            ? new DeploymentReceipt(operationId, reader.GetString(0), reader.GetString(1), reader.GetString(2),
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(3)))
            : null;
    }
}
