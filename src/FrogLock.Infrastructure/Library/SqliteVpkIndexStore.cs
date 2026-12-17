using System.Globalization;
using System.Runtime.Versioning;
using FrogLock.Core.Common;
using FrogLock.Core.Inspection;
using FrogLock.Core.Library.Overlaps;
using FrogLock.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace FrogLock.Infrastructure.Library;

[SupportedOSPlatform("windows")]
internal sealed partial class SqliteVpkIndexStore : IVpkIndexStore, IDisposable
{
    public const int SchemaVersion = 1;

    public const string FileName = "index.db";

    private const string Schema = """
        CREATE TABLE vpk_index (
            directory TEXT NOT NULL,
            policy INTEGER NOT NULL,
            inspector TEXT NOT NULL,
            problem TEXT,
            PRIMARY KEY (directory, policy, inspector)
        ) STRICT, WITHOUT ROWID;
        CREATE TABLE vpk_entry (
            directory TEXT NOT NULL,
            policy INTEGER NOT NULL,
            inspector TEXT NOT NULL,
            path TEXT NOT NULL,
            crc32 INTEGER NOT NULL,
            size INTEGER NOT NULL,
            PRIMARY KEY (directory, policy, inspector, path),
            FOREIGN KEY (directory, policy, inspector) REFERENCES vpk_index (directory, policy, inspector) ON DELETE CASCADE
        ) STRICT, WITHOUT ROWID;
        """;

    private readonly SqliteConnectionFactory _database;
    private readonly SqliteWriteQueue _writes;
    private readonly ILogger _logger;

    public SqliteVpkIndexStore(string databasePath, ILogger<SqliteVpkIndexStore> logger)
    {
        _logger = logger;
        _database = Open(databasePath, logger);
        _writes = new SqliteWriteQueue(_database);
    }

    public string DatabasePath => _database.DatabasePath;

    public IReadOnlySet<Sha256> Indexed(InspectorVersion inspector)
    {
        ArgumentNullException.ThrowIfNull(inspector);
        var indexed = new HashSet<Sha256>();
        try
        {
            using var connection = _database.OpenRead();
            using var command = Keyed(connection, "SELECT directory FROM vpk_index WHERE policy = $policy AND inspector = $inspector;", inspector);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (Sha256.TryParse(reader.GetString(0), out var directory))
                {
                    indexed.Add(directory);
                }
            }
        }
        catch (SqliteException exception)
        {
            UnreadableLog(_logger, exception, DatabasePath);
        }

        return indexed;
    }

    public IReadOnlyDictionary<Sha256, VpkEntryIndex> Find(IReadOnlyCollection<Sha256> directories, InspectorVersion inspector)
    {
        ArgumentNullException.ThrowIfNull(directories);
        ArgumentNullException.ThrowIfNull(inspector);
        var found = new Dictionary<Sha256, VpkEntryIndex>();
        if (directories.Count == 0)
        {
            return found;
        }

        try
        {
            using var connection = _database.OpenRead();
            using var header = Keyed(connection, "SELECT problem FROM vpk_index WHERE directory = $directory AND policy = $policy AND inspector = $inspector;", inspector);
            using var entries = Keyed(connection, """
                SELECT path, crc32, size FROM vpk_entry WHERE directory = $directory AND policy = $policy AND inspector = $inspector ORDER BY path;
                """, inspector);
            var headerDirectory = header.Parameters.AddWithValue("$directory", "");
            var entriesDirectory = entries.Parameters.AddWithValue("$directory", "");
            foreach (var directory in directories.Distinct())
            {
                headerDirectory.Value = directory.Hex;
                using (var row = header.ExecuteReader())
                {
                    if (!row.Read())
                    {
                        continue;
                    }

                    if (!row.IsDBNull(0))
                    {
                        if (Enum.TryParse<ProblemKind>(row.GetString(0), out var problem) && Enum.IsDefined(problem))
                        {
                            found[directory] = VpkEntryIndex.NotIndexed(directory, inspector, problem);
                        }

                        continue;
                    }
                }

                entriesDirectory.Value = directory.Hex;
                var list = new List<VpkEntry>();
                using (var reader = entries.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        list.Add(new VpkEntry(reader.GetString(0), checked((uint)reader.GetInt64(1)), reader.GetInt64(2)));
                    }
                }

                found[directory] = VpkEntryIndex.Indexed(directory, inspector, list);
            }
        }
        catch (Exception exception) when (exception is SqliteException or OverflowException)
        {
            UnreadableLog(_logger, exception, DatabasePath);
            found.Clear();
        }

        return found;
    }

    public Task SaveAsync(VpkEntryIndex index, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(index);
        return _writes.ExecuteAsync(batch =>
        {
            using (var delete = SqliteWriteQueue.Command(batch, "DELETE FROM vpk_index WHERE directory = $directory AND policy = $policy AND inspector = $inspector;"))
            {
                Key(delete, index);
                delete.ExecuteNonQuery();
            }

            using (var insert = SqliteWriteQueue.Command(batch, "INSERT INTO vpk_index (directory, policy, inspector, problem) VALUES ($directory, $policy, $inspector, $problem);"))
            {
                Key(insert, index);
                insert.Parameters.AddWithValue("$problem", index.Problem is { } problem ? problem.ToString() : DBNull.Value);
                insert.ExecuteNonQuery();
            }

            using var entry = SqliteWriteQueue.Command(batch, """
                INSERT INTO vpk_entry (directory, policy, inspector, path, crc32, size) VALUES ($directory, $policy, $inspector, $path, $crc32, $size);
                """);
            Key(entry, index);
            var path = entry.Parameters.AddWithValue("$path", "");
            var crc = entry.Parameters.AddWithValue("$crc32", 0L);
            var size = entry.Parameters.AddWithValue("$size", 0L);
            foreach (var file in index.Entries)
            {
                path.Value = file.Path;
                crc.Value = (long)file.Crc32;
                size.Value = file.Size;
                entry.ExecuteNonQuery();
            }
        }, cancellationToken);
    }

    public void Dispose() => _writes.Dispose();

    public long SizeBytes => CacheDatabase.BytesIfNotEmpty(_database, "SELECT EXISTS (SELECT 1 FROM vpk_index);");

    public Task<long> ClearAsync(CancellationToken cancellationToken) =>
        CacheDatabase.ClearAsync(_database, _writes, "DELETE FROM vpk_entry; DELETE FROM vpk_index;", cancellationToken);

    private static SqliteCommand Keyed(SqliteConnection connection, string sql, InspectorVersion inspector)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$policy", inspector.Policy);
        command.Parameters.AddWithValue("$inspector", inspector.Inspector);
        return command;
    }

    private static void Key(SqliteCommand command, VpkEntryIndex index)
    {
        command.Parameters.AddWithValue("$directory", index.Directory.Hex);
        command.Parameters.AddWithValue("$policy", index.Inspector.Policy);
        command.Parameters.AddWithValue("$inspector", index.Inspector.Inspector);
    }

    private static SqliteConnectionFactory Open(string path, ILogger logger)
    {
        var database = new SqliteConnectionFactory(path);
        try
        {
            if (Prepare(database))
            {
                return database;
            }
        }
        catch (SqliteException exception)
        {
            UnreadableLog(logger, exception, path);
        }

        RecreatedLog(logger, path);
        SqliteConnection.ClearAllPools();
        foreach (var file in new[] { path, path + "-wal", path + "-shm" })
        {
            File.Delete(file);
        }

        return Prepare(database) ? database : throw new InvalidOperationException($"No se pudo crear el índice de VPK en «{path}».");
    }

    private static bool Prepare(SqliteConnectionFactory database)
    {
        using var connection = database.OpenWrite();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        var version = Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        if (version == SchemaVersion)
        {
            return true;
        }

        if (version != 0)
        {
            return false;
        }

        command.CommandText = "SELECT count(*) FROM sqlite_schema;";
        if ((long)command.ExecuteScalar()! != 0)
        {
            return false;
        }

        using var transaction = connection.BeginTransaction();
        command.Transaction = transaction;
        command.CommandText = Schema + string.Create(CultureInfo.InvariantCulture, $"PRAGMA user_version = {SchemaVersion};");
        command.ExecuteNonQuery();
        transaction.Commit();
        return true;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo leer el índice de VPK en {Path}")]
    private static partial void UnreadableLog(ILogger logger, Exception exception, string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "El índice de VPK en {Path} se crea de nuevo")]
    private static partial void RecreatedLog(ILogger logger, string path);
}
