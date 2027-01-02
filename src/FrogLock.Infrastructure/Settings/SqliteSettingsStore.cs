using System.Runtime.Versioning;
using FrogLock.Core.Common;
using FrogLock.Core.Settings;
using FrogLock.Infrastructure.Deployment;
using FrogLock.Infrastructure.Persistence;

namespace FrogLock.Infrastructure.Settings;

[SupportedOSPlatform("windows")]
internal sealed class SqliteSettingsStore(SqliteConnectionFactory database, string bootstrapPath, bool sample = false) : ISettingsStore
{
    private const string SamplePrefix = "sample.";

    private static readonly Dictionary<DataFlow, string> _flows = new()
    {
        [DataFlow.GameBananaCatalog] = "gamebanana.catalog",
        [DataFlow.GameBananaDownloads] = "gamebanana.downloads",
        [DataFlow.GameBananaImages] = "gamebanana.images",
        [DataFlow.AppUpdates] = "froglock.updates",
        [DataFlow.DeadlockApiStats] = "deadlockapi.stats",
        [DataFlow.GameBananaSounds] = "gamebanana.sounds",
        [DataFlow.YouTubeVideos] = "youtube.videos",
    };

    private static readonly Dictionary<string, DataFlow> _flowsByText = _flows.ToDictionary(flow => flow.Value, flow => flow.Key, StringComparer.Ordinal);

    private readonly Lock _bootstrap = new();

    internal Action<string>? OnStep { get; init; }

    public SavedSettings Load()
    {
        var library = new Dictionary<string, string>(StringComparer.Ordinal);
        var consents = new List<ConsentDecision>();
        using var connection = database.OpenRead();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT key, value FROM setting;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                library.Add(reader.GetString(0), reader.GetString(1));
            }
        }

        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT flow, granted, decided_at FROM consent;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (Unprefixed(reader.GetString(0)) is { } text && _flowsByText.TryGetValue(text, out var flow))
                {
                    consents.Add(new ConsentDecision(flow, reader.GetInt64(1) == 1, DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(2))));
                }
            }
        }

        return new SavedSettings(BootstrapFile.Read(bootstrapPath).Settings, library, consents);
    }

    private string? Unprefixed(string stored) => stored.StartsWith(SamplePrefix, StringComparison.Ordinal) == sample
        ? (sample ? stored[SamplePrefix.Length..] : stored)
        : null;

    public void Save(WriteTransaction batch, string key, string value, DateTimeOffset savedAt)
    {
        using var command = SqliteWriteQueue.Command(batch, """
            INSERT INTO setting (key, value, saved_at) VALUES ($key, $value, $at)
            ON CONFLICT (key) DO UPDATE SET value = excluded.value, saved_at = excluded.saved_at;
            """);
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", value);
        command.Parameters.AddWithValue("$at", savedAt.ToUnixTimeMilliseconds());
        command.ExecuteNonQuery();
    }

    public void SaveForRestart(string key, string value)
    {
        lock (_bootstrap)
        {
            var read = BootstrapFile.Read(bootstrapPath);
            if (read.State == BootstrapState.Newer)
            {
                throw new InvalidOperationException(
                    $"No se pudo guardar el ajuste «{key}». «{bootstrapPath}»: {FormatSchema.NewerVersion} No se ha cambiado nada. Actualiza FrogLock para cambiar este ajuste.");
            }

            BootstrapFile.Write(bootstrapPath, new Dictionary<string, string>(read.Settings, StringComparer.Ordinal) { [key] = value }, OnStep);
        }
    }

    public void Save(WriteTransaction batch, ConsentDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        using var command = SqliteWriteQueue.Command(batch, """
            INSERT INTO consent (flow, granted, decided_at) VALUES ($flow, $granted, $at)
            ON CONFLICT (flow) DO UPDATE SET granted = excluded.granted, decided_at = excluded.decided_at;
            """);
        command.Parameters.AddWithValue("$flow", sample ? SamplePrefix + _flows[decision.Flow] : _flows[decision.Flow]);
        command.Parameters.AddWithValue("$granted", decision.Granted ? 1 : 0);
        command.Parameters.AddWithValue("$at", decision.DecidedAt.ToUnixTimeMilliseconds());
        command.ExecuteNonQuery();
    }
}
