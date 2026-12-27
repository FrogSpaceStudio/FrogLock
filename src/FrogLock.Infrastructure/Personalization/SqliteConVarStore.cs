using System.Runtime.Versioning;
using FrogLock.Core.Common;
using FrogLock.Core.Personalization.Performance;
using FrogLock.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace FrogLock.Infrastructure.Personalization;

[SupportedOSPlatform("windows")]
internal sealed class SqliteConVarStore(SqliteConnectionFactory database) : IConVarStore
{
    private const string SelectAll = "SELECT name, value, is_on, replaces FROM convar_choice WHERE installation_id = $installation";
    private const string Select = SelectAll + " AND name = $name;";

    public IReadOnlyList<ConVarChoice> All(Guid installationId)
    {
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = SelectAll;
        return ReadAll(command, installationId);
    }

    public IReadOnlyList<ConVarChoice> All(WriteTransaction batch, Guid installationId)
    {
        using var command = SqliteWriteQueue.Command(batch, SelectAll);
        return ReadAll(command, installationId);
    }

    public ConVarChoice? Find(Guid installationId, string name)
    {
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = Select;
        return Read(command, installationId, name);
    }

    public ConVarChoice? Find(WriteTransaction batch, Guid installationId, string name)
    {
        using var command = SqliteWriteQueue.Command(batch, Select);
        return Read(command, installationId, name);
    }

    public void Save(WriteTransaction batch, Guid installationId, ConVarChoice choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        using var command = SqliteWriteQueue.Command(batch, """
            INSERT INTO convar_choice (installation_id, name, value, is_on, replaces) VALUES ($installation, $name, $value, $on, $replaces)
            ON CONFLICT (installation_id, name) DO UPDATE SET name = excluded.name, value = excluded.value, is_on = excluded.is_on, replaces = excluded.replaces;
            """);
        command.Parameters.AddWithValue("$installation", installationId.ToString());
        command.Parameters.AddWithValue("$name", choice.Name);
        command.Parameters.AddWithValue("$value", choice.Value);
        command.Parameters.AddWithValue("$on", choice.IsOn ? 1 : 0);
        command.Parameters.AddWithValue("$replaces", (object?)choice.Replaces ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    private static ConVarChoice? Read(SqliteCommand command, Guid installationId, string name)
    {
        command.Parameters.AddWithValue("$name", name);
        return ReadAll(command, installationId).FirstOrDefault();
    }

    private static List<ConVarChoice> ReadAll(SqliteCommand command, Guid installationId)
    {
        command.Parameters.AddWithValue("$installation", installationId.ToString());
        using var reader = command.ExecuteReader();
        List<ConVarChoice> choices = [];
        while (reader.Read())
        {
            choices.Add(new ConVarChoice(reader.GetString(0), reader.GetString(1), reader.GetInt64(2) == 1) { Replaces = reader.IsDBNull(3) ? null : reader.GetString(3) });
        }

        return choices;
    }
}
