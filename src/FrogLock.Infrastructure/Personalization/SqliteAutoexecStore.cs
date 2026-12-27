using System.Runtime.Versioning;
using FrogLock.Core.Common;
using FrogLock.Core.Personalization.Autoexec;
using FrogLock.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace FrogLock.Infrastructure.Personalization;

[SupportedOSPlatform("windows")]
internal sealed class SqliteAutoexecStore(SqliteConnectionFactory database) : IAutoexecStore
{
    private const string SelectChoices = "SELECT name, value, is_on FROM autoexec_command WHERE installation_id = $installation ORDER BY position;";

    public IReadOnlyList<AutoexecChoice> Choices(Guid installationId)
    {
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = SelectChoices;
        return ReadChoices(command, installationId);
    }

    public IReadOnlyList<AutoexecChoice> Choices(WriteTransaction batch, Guid installationId)
    {
        using var command = SqliteWriteQueue.Command(batch, SelectChoices);
        return ReadChoices(command, installationId);
    }

    public void Save(WriteTransaction batch, Guid installationId, IReadOnlyList<AutoexecChoice> choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        using (var delete = SqliteWriteQueue.Command(batch, "DELETE FROM autoexec_command WHERE installation_id = $installation;"))
        {
            delete.Parameters.AddWithValue("$installation", installationId.ToString());
            delete.ExecuteNonQuery();
        }

        for (var position = 0; position < choices.Count; position++)
        {
            using var insert = SqliteWriteQueue.Command(batch,
                "INSERT INTO autoexec_command (installation_id, name, value, is_on, position) VALUES ($installation, $name, $value, $on, $position);");
            insert.Parameters.AddWithValue("$installation", installationId.ToString());
            insert.Parameters.AddWithValue("$name", choices[position].Name);
            insert.Parameters.AddWithValue("$value", choices[position].Value);
            insert.Parameters.AddWithValue("$on", choices[position].IsOn ? 1 : 0);
            insert.Parameters.AddWithValue("$position", position);
            insert.ExecuteNonQuery();
        }
    }

    public bool HasBlock(Guid installationId)
    {
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT has_block FROM autoexec_file WHERE installation_id = $installation;";
        command.Parameters.AddWithValue("$installation", installationId.ToString());
        return command.ExecuteScalar() is 1L;
    }

    public void SaveHasBlock(WriteTransaction batch, Guid installationId, bool hasBlock)
    {
        using var command = SqliteWriteQueue.Command(batch,
            "INSERT INTO autoexec_file (installation_id, has_block) VALUES ($installation, $block) ON CONFLICT (installation_id) DO UPDATE SET has_block = excluded.has_block;");
        command.Parameters.AddWithValue("$installation", installationId.ToString());
        command.Parameters.AddWithValue("$block", hasBlock ? 1 : 0);
        command.ExecuteNonQuery();
    }

    private static List<AutoexecChoice> ReadChoices(SqliteCommand command, Guid installationId)
    {
        command.Parameters.AddWithValue("$installation", installationId.ToString());
        using var reader = command.ExecuteReader();
        var choices = new List<AutoexecChoice>();
        while (reader.Read())
        {
            choices.Add(new AutoexecChoice(reader.GetString(0), reader.GetString(1), reader.GetInt64(2) == 1));
        }

        return choices;
    }
}
