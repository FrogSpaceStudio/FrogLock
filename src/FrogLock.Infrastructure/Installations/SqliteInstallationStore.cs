using System.Globalization;
using System.Runtime.Versioning;
using FrogLock.Core.Common;
using FrogLock.Core.Installations;
using FrogLock.Infrastructure.Persistence;

namespace FrogLock.Infrastructure.Installations;

[SupportedOSPlatform("windows")]
internal sealed class SqliteInstallationStore(SqliteConnectionFactory database) : IInstallationStore
{
    private static readonly Dictionary<CapabilityState, string> _states = new()
    {
        [CapabilityState.Available] = "available",
        [CapabilityState.ReadOnly] = "read_only",
        [CapabilityState.Unsupported] = "unsupported",
        [CapabilityState.PendingValidation] = "pending_validation",
        [CapabilityState.TemporarilyBlocked] = "temporarily_blocked",
    };

    public SelectedInstallation Save(WriteTransaction batch, GameInstallation installation, DateTimeOffset selectedAt)
    {
        ArgumentNullException.ThrowIfNull(installation);
        using (var replaced = SqliteWriteQueue.Command(batch, "DELETE FROM game_installation WHERE root = $root AND physical_id <> $physical;"))
        {
            replaced.Parameters.AddWithValue("$root", installation.Root);
            replaced.Parameters.AddWithValue("$physical", installation.PhysicalId);
            replaced.ExecuteNonQuery();
        }

        var at = DateTimeOffset.FromUnixTimeMilliseconds(selectedAt.ToUnixTimeMilliseconds());
        using var command = SqliteWriteQueue.Command(batch, """
            INSERT INTO game_installation (id, root, physical_id, client, library, build_id, selected_at)
            VALUES ($id, $root, $physical, 'native', $library, $build, $at)
            ON CONFLICT (physical_id) DO UPDATE SET
                root = excluded.root, library = excluded.library, build_id = excluded.build_id, selected_at = excluded.selected_at
            RETURNING id;
            """);
        command.Parameters.AddWithValue("$id", Guid.CreateVersion7(at).ToString());
        command.Parameters.AddWithValue("$root", installation.Root);
        command.Parameters.AddWithValue("$physical", installation.PhysicalId);
        command.Parameters.AddWithValue("$library", installation.Library);
        command.Parameters.AddWithValue("$build", installation.BuildId);
        command.Parameters.AddWithValue("$at", at.ToUnixTimeMilliseconds());
        var id = Guid.Parse((string)command.ExecuteScalar()!, CultureInfo.InvariantCulture);
        return new SelectedInstallation(id, installation, at);
    }

    public void SaveCapabilities(WriteTransaction batch, Guid installationId, IReadOnlyList<Capability> capabilities)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        using (var cleared = SqliteWriteQueue.Command(batch, "DELETE FROM installation_capability WHERE installation_id = $id;"))
        {
            cleared.Parameters.AddWithValue("$id", installationId.ToString());
            cleared.ExecuteNonQuery();
        }

        foreach (var capability in capabilities)
        {
            using var command = SqliteWriteQueue.Command(batch, """
                INSERT INTO installation_capability (installation_id, key, state, reason, evidence, checked_at)
                VALUES ($id, $key, $state, $reason, $evidence, $at);
                """);
            command.Parameters.AddWithValue("$id", installationId.ToString());
            command.Parameters.AddWithValue("$key", capability.Key);
            command.Parameters.AddWithValue("$state", _states[capability.State]);
            command.Parameters.AddWithValue("$reason", capability.Reason.ToString());
            command.Parameters.AddWithValue("$evidence", capability.Evidence);
            command.Parameters.AddWithValue("$at", capability.CheckedAt.ToUnixTimeMilliseconds());
            command.ExecuteNonQuery();
        }
    }

    public SelectedInstallation? Selected()
    {
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, root, physical_id, library, build_id, selected_at FROM game_installation
            ORDER BY selected_at DESC, rowid DESC LIMIT 1;
            """;
        using var reader = command.ExecuteReader();
        return reader.Read()
            ? new SelectedInstallation(
                Guid.Parse(reader.GetString(0), CultureInfo.InvariantCulture),
                new GameInstallation(reader.GetString(1), SteamKind.Native, reader.GetString(3), reader.GetInt64(4), reader.GetString(2)),
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(5)))
            : null;
    }

    public IReadOnlyList<Capability> CapabilitiesOf(Guid installationId)
    {
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT key, state, reason, evidence, checked_at FROM installation_capability WHERE installation_id = $id ORDER BY key;
            """;
        command.Parameters.AddWithValue("$id", installationId.ToString());
        using var reader = command.ExecuteReader();
        var capabilities = new List<Capability>();
        while (reader.Read())
        {
            capabilities.Add(new Capability(
                reader.GetString(0),
                _states.Single(state => state.Value == reader.GetString(1)).Key,
                ReasonNamed(reader.GetString(2)),
                reader.GetString(3),
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(4))));
        }

        return capabilities;
    }

    public RealInstallationWrites? RealInstallationWrites() =>
        GrantedAt("real_installation_writes") is { } at ? Core.Installations.RealInstallationWrites.Granted(at) : null;

    public void SaveRealInstallationWrites(WriteTransaction batch, DateTimeOffset? grantedAt) => SaveGrantedAt(batch, "real_installation_writes", grantedAt);

    public RealInstallationWrites? ConfigWrites() =>
        GrantedAt("config_writes") is { } at ? Core.Installations.RealInstallationWrites.GrantedForConfig(at) : null;

    public void SaveConfigWrites(WriteTransaction batch, DateTimeOffset? grantedAt) => SaveGrantedAt(batch, "config_writes", grantedAt);

    private DateTimeOffset? GrantedAt(string table)
    {
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT granted_at FROM {table} WHERE id = 1;";
        return command.ExecuteScalar() is long grantedAt ? DateTimeOffset.FromUnixTimeMilliseconds(grantedAt) : null;
    }

    private static void SaveGrantedAt(WriteTransaction batch, string table, DateTimeOffset? grantedAt)
    {
        using var command = SqliteWriteQueue.Command(batch, grantedAt is null
            ? $"DELETE FROM {table};"
            : $"INSERT INTO {table} (id, granted_at) VALUES (1, $at) ON CONFLICT (id) DO UPDATE SET granted_at = excluded.granted_at;");
        if (grantedAt is { } at)
        {
            command.Parameters.AddWithValue("$at", at.ToUnixTimeMilliseconds());
        }

        command.ExecuteNonQuery();
    }

    private static CapabilityReason ReasonNamed(string name) =>
        Enum.GetValues<CapabilityReason>().FirstOrDefault(reason => string.Equals(reason.ToString(), name, StringComparison.Ordinal));
}
