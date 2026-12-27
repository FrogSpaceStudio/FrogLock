using System.Runtime.Versioning;
using FrogLock.Core.Common;
using FrogLock.Core.Personalization.Performance;
using FrogLock.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace FrogLock.Infrastructure.Personalization;

[SupportedOSPlatform("windows")]
internal sealed class SqlitePerformanceStore(SqliteConnectionFactory database) : IPerformanceStore
{
    private const string Select = """
        SELECT choice.config_id, choice.commit_sha, chosen.name, chosen.value, chosen.is_on
        FROM performance_choice AS choice LEFT JOIN performance_value AS chosen ON chosen.installation_id = choice.installation_id
        WHERE choice.installation_id = $installation ORDER BY chosen.position;
        """;

    public PerformanceChoice Find(Guid installationId)
    {
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = Select;
        return Read(command, installationId);
    }

    public PerformanceChoice Find(WriteTransaction batch, Guid installationId)
    {
        using var command = SqliteWriteQueue.Command(batch, Select);
        return Read(command, installationId);
    }

    public void Save(WriteTransaction batch, Guid installationId, ChosenConfig? config)
    {
        using (var choice = SqliteWriteQueue.Command(batch, """
            DELETE FROM performance_value WHERE installation_id = $installation;
            INSERT INTO performance_choice (installation_id, config_id, commit_sha) VALUES ($installation, $id, $commit)
            ON CONFLICT (installation_id) DO UPDATE SET config_id = excluded.config_id, commit_sha = excluded.commit_sha;
            """))
        {
            choice.Parameters.AddWithValue("$installation", installationId.ToString());
            choice.Parameters.AddWithValue("$id", (object?)config?.Id ?? DBNull.Value);
            choice.Parameters.AddWithValue("$commit", (object?)config?.Commit ?? DBNull.Value);
            choice.ExecuteNonQuery();
        }

        if (config is null)
        {
            return;
        }

        using var insert = SqliteWriteQueue.Command(batch,
            "INSERT INTO performance_value (installation_id, position, name, value, is_on) VALUES ($installation, $position, $name, $value, $on);");
        insert.Parameters.AddWithValue("$installation", installationId.ToString());
        var position = insert.Parameters.Add("$position", SqliteType.Integer);
        var name = insert.Parameters.Add("$name", SqliteType.Text);
        var value = insert.Parameters.Add("$value", SqliteType.Text);
        var on = insert.Parameters.Add("$on", SqliteType.Integer);
        for (var i = 0; i < config.Values.Count; i++)
        {
            (position.Value, name.Value, value.Value, on.Value) = (i, config.Values[i].Name, config.Values[i].Value, config.Values[i].IsOn ? 1 : 0);
            insert.ExecuteNonQuery();
        }
    }

    private static PerformanceChoice Read(SqliteCommand command, Guid installationId)
    {
        command.Parameters.AddWithValue("$installation", installationId.ToString());
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return new PerformanceChoice(null, HasAppliedBefore: false);
        }

        if (reader.IsDBNull(0))
        {
            return new PerformanceChoice(null, HasAppliedBefore: true);
        }

        var (id, commit) = (reader.GetString(0), reader.GetString(1));
        var values = new List<ConVarChoice>();
        do
        {
            if (!reader.IsDBNull(2))
            {
                values.Add(new ConVarChoice(reader.GetString(2), reader.GetString(3), reader.GetInt64(4) == 1));
            }
        }
        while (reader.Read());
        return new PerformanceChoice(new ChosenConfig(id, commit, values), HasAppliedBefore: true);
    }
}
