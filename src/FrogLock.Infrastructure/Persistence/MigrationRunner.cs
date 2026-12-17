using System.Globalization;
using System.Runtime.Versioning;
using FrogLock.Core.Common;
using FrogLock.Infrastructure.FileSystem;
using Microsoft.Data.Sqlite;

namespace FrogLock.Infrastructure.Persistence;

[SupportedOSPlatform("windows")]
internal sealed class MigrationRunner(SqliteConnectionFactory database, IReadOnlyList<Migration> migrations, TimeProvider time)
{
    public const int KeptBackups = 3;

    public const string BackupExtension = ".bak";

    public MigrationRunner(SqliteConnectionFactory database, TimeProvider time)
        : this(database, Migration.Embedded, time)
    {
    }

    internal Action<string>? OnStep { get; init; }

    public void Run()
    {
        var current = CurrentVersion();
        var pending = migrations.Where(migration => migration.Version > current).ToList();
        if (pending.Count == 0)
        {
            return;
        }

        using var connection = database.OpenWrite();
        if (current > 0)
        {
            Backup(connection, current);
        }

        foreach (var migration in pending)
        {
            Apply(connection, migration);
        }
    }

    public static List<string> Backups(string databasePath) => Siblings(databasePath, BackupExtension);

    private int CurrentVersion()
    {
        if (!File.Exists(database.DatabasePath))
        {
            return 0;
        }

        var applied = new List<(int Version, string Checksum)>();
        using (var connection = database.OpenRead())
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT count(*) FROM sqlite_schema WHERE type = 'table' AND name = 'schema_migration';";
            if ((long)command.ExecuteScalar()! == 0)
            {
                return 0;
            }

            command.CommandText = "SELECT version, checksum FROM schema_migration ORDER BY version;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                applied.Add((reader.GetInt32(0), reader.GetString(1)));
            }
        }

        var latest = migrations.Count;
        var current = applied.Count == 0 ? 0 : applied[^1].Version;
        if (current > latest)
        {
            throw new NewerDatabaseException(current, latest);
        }

        for (var index = 0; index < applied.Count; index++)
        {
            var (version, checksum) = applied[index];
            if (version != index + 1 || migrations[index].Checksum != checksum)
            {
                throw new FailureException(new Failure(FailureCode.LibraryMigrationMismatch) { Number = version });
            }
        }

        return current;
    }

    private void Backup(SqliteConnection connection, int version)
    {
        foreach (var leftover in Siblings(database.DatabasePath, BackupExtension + DurableFile.TemporarySuffix))
        {
            File.Delete(leftover);
        }

        var backup = string.Create(CultureInfo.InvariantCulture,
            $"{database.DatabasePath}.{time.GetUtcNow().UtcDateTime:yyyyMMdd'T'HHmmssfffffff'Z'}.v{version:0000}{BackupExtension}");
        var temporary = backup + DurableFile.TemporarySuffix;
        using (var vacuum = connection.CreateCommand())
        {
            vacuum.CommandText = "VACUUM INTO $path;";
            vacuum.Parameters.AddWithValue("$path", temporary);
            vacuum.ExecuteNonQuery();
        }

        DurableFile.Flush(temporary);
        OnStep?.Invoke("backup-written");
        Verify(temporary, version);
        DurableFile.Move(temporary, backup);
        OnStep?.Invoke("backup-kept");

        var backups = Backups(database.DatabasePath);
        foreach (var old in backups.Take(backups.Count - KeptBackups))
        {
            File.Delete(old);
        }
    }

    private static void Verify(string copy, int version)
    {
        using var connection = SqliteConnectionFactory.Open(copy, SqliteOpenMode.ReadOnly, "");
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA quick_check;";
        var integrity = command.ExecuteScalar() as string;
        command.CommandText = "SELECT max(version) FROM schema_migration;";
        var copied = Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        if (integrity != "ok" || copied != version)
        {
            throw new FailureException(new Failure(FailureCode.LibraryBackupUnverified) { Number = copied, Limit = version, Detail = integrity });
        }
    }

    private void Apply(SqliteConnection connection, Migration migration)
    {
        using (var transaction = connection.BeginTransaction(deferred: false))
        {
            using var script = connection.CreateCommand();
            script.Transaction = transaction;
            script.CommandText = migration.Sql;
            script.ExecuteNonQuery();
            OnStep?.Invoke(string.Create(CultureInfo.InvariantCulture, $"script-run:{migration.Version}"));

            using var record = connection.CreateCommand();
            record.Transaction = transaction;
            record.CommandText = "INSERT INTO schema_migration (version, name, checksum, applied_at) VALUES ($version, $name, $checksum, $appliedAt);";
            record.Parameters.AddWithValue("$version", migration.Version);
            record.Parameters.AddWithValue("$name", migration.Name);
            record.Parameters.AddWithValue("$checksum", migration.Checksum);
            record.Parameters.AddWithValue("$appliedAt", time.GetUtcNow().ToUnixTimeMilliseconds());
            record.ExecuteNonQuery();
            transaction.Commit();
        }

        OnStep?.Invoke(string.Create(CultureInfo.InvariantCulture, $"committed:{migration.Version}"));
    }

    private static List<string> Siblings(string databasePath, string suffix) =>
        Directory.EnumerateFiles(Path.GetDirectoryName(databasePath)!, Path.GetFileName(databasePath) + ".*")
            .Where(path => path.EndsWith(suffix, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();
}

internal sealed class NewerDatabaseException(int databaseVersion, int supportedVersion)
    : FailureException(new Failure(FailureCode.LibraryNewer) { Number = databaseVersion, Limit = supportedVersion })
{
    public int DatabaseVersion { get; } = databaseVersion;

    public int SupportedVersion { get; } = supportedVersion;
}
