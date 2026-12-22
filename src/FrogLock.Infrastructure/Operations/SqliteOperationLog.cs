using System.Globalization;
using System.Runtime.Versioning;
using FrogLock.Core.Common;
using FrogLock.Core.Operations;
using FrogLock.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace FrogLock.Infrastructure.Operations;

[SupportedOSPlatform("windows")]
internal sealed class SqliteOperationLog(SqliteConnectionFactory database) : IOperationLog
{
    private const string Columns = "id, kind, installation_id, input, state, failure, created_at, started_at, finished_at";

    private static readonly Dictionary<OperationState, string> _stateNames = new()
    {
        [OperationState.Queued] = "queued",
        [OperationState.Running] = "running",
        [OperationState.Succeeded] = "succeeded",
        [OperationState.Failed] = "failed",
        [OperationState.Cancelled] = "cancelled",
        [OperationState.Interrupted] = "interrupted",
    };

    public void Save(WriteTransaction batch, Operation operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        using var command = SqliteWriteQueue.Command(batch, $"""
            INSERT INTO operation ({Columns})
            VALUES ($id, $kind, $installationId, $input, $state, $failure, $createdAt, $startedAt, $finishedAt)
            ON CONFLICT (id) DO UPDATE SET
                state = excluded.state, failure = excluded.failure, started_at = excluded.started_at, finished_at = excluded.finished_at;
            """);
        command.Parameters.AddWithValue("$id", operation.Id.ToString());
        command.Parameters.AddWithValue("$kind", operation.Kind.Name);
        command.Parameters.AddWithValue("$installationId", (object?)operation.InstallationId ?? DBNull.Value);
        command.Parameters.AddWithValue("$input", operation.Input);
        command.Parameters.AddWithValue("$state", _stateNames[operation.State]);
        command.Parameters.AddWithValue("$failure", operation.Failure is { } failure ? FailureJson.Write(failure) : DBNull.Value);
        command.Parameters.AddWithValue("$createdAt", operation.CreatedAt.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$startedAt", (object?)operation.StartedAt?.ToUnixTimeMilliseconds() ?? DBNull.Value);
        command.Parameters.AddWithValue("$finishedAt", (object?)operation.FinishedAt?.ToUnixTimeMilliseconds() ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<Operation> Unfinished() =>
        Read($"SELECT {Columns} FROM operation WHERE state IN ('queued', 'running') ORDER BY rowid;", _ => { });

    public IReadOnlyList<Operation> Recent(int count) =>
        Read($"SELECT {Columns} FROM operation ORDER BY rowid DESC LIMIT $count;", parameters => parameters.AddWithValue("$count", count));

    public IReadOnlyList<Operation> Unresolved() =>
        Read($"""
            SELECT {Columns} FROM operation AS failed
            WHERE state IN ('failed', 'interrupted') AND removed_at IS NULL
                AND NOT EXISTS (SELECT 1 FROM operation AS later
                    WHERE later.kind = failed.kind AND coalesce(later.installation_id, later.input) = coalesce(failed.installation_id, failed.input)
                        AND later.rowid > failed.rowid)
                AND NOT EXISTS (SELECT 1 FROM download_job AS job
                    CROSS JOIN download_job AS other ON other.provider = job.provider AND other.section = job.section AND other.item_id = job.item_id
                    WHERE failed.kind = 'download' AND job.id = failed.input AND other.id <> job.id
                        AND other.created_at >= coalesce(failed.finished_at, failed.created_at))
            ORDER BY failed.rowid DESC;
            """, _ => { });

    public void RemoveFromList(WriteTransaction batch, Guid id, DateTimeOffset at)
    {
        using var command = SqliteWriteQueue.Command(batch, "UPDATE operation SET removed_at = $at WHERE id = $id;");
        command.Parameters.AddWithValue("$at", at.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$id", id.ToString());
        command.ExecuteNonQuery();
    }

    public Operation? Find(Guid id) =>
        Read($"SELECT {Columns} FROM operation WHERE id = $id;", parameters => parameters.AddWithValue("$id", id.ToString())).SingleOrDefault();

    private List<Operation> Read(string sql, Action<SqliteParameterCollection> bind)
    {
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        bind(command.Parameters);
        using var reader = command.ExecuteReader();
        var operations = new List<Operation>();
        while (reader.Read())
        {
            operations.Add(new Operation(
                Guid.Parse(reader.GetString(0), CultureInfo.InvariantCulture),
                OperationKind.Parse(reader.GetString(1)),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.GetString(3),
                _stateNames.Single(pair => pair.Value == reader.GetString(4)).Key,
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(6)),
                Time(reader, 7),
                Time(reader, 8),
                reader.IsDBNull(5) ? null : FailureJson.Read(reader.GetString(5))));
        }

        return operations;
    }

    private static DateTimeOffset? Time(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(ordinal));
}
