using System.Globalization;
using System.Runtime.Versioning;
using FrogLock.Core.Common;
using FrogLock.Infrastructure.FileSystem;
using Microsoft.Data.Sqlite;

namespace FrogLock.Infrastructure.Persistence;

[SupportedOSPlatform("windows")]
internal sealed class SqliteConnectionFactory
{
    public static readonly Version MinimumSqliteVersion = new(3, 51, 3);

    private const int BusyTimeoutSeconds = 5;

    public SqliteConnectionFactory(string databasePath)
    {
        DatabasePath = Path.GetFullPath(databasePath);
        if (IsUncPath(DatabasePath))
        {
            throw NetworkPath(DatabasePath);
        }

        var directory = Path.GetDirectoryName(DatabasePath)!;
        Directory.CreateDirectory(directory);
        if (new FileSystemProbe().Probe(directory).IsNetworkDrive)
        {
            throw NetworkPath(DatabasePath);
        }
    }

    public string DatabasePath { get; }

    public SqliteConnection OpenWrite() =>
        Open(SqliteOpenMode.ReadWriteCreate, "PRAGMA journal_mode = WAL; PRAGMA synchronous = FULL;");

    public SqliteConnection OpenRead() => Open(SqliteOpenMode.ReadOnly, "");

    internal static bool IsSupported(string sqliteVersion) =>
        Version.TryParse(sqliteVersion, out var version) && version >= MinimumSqliteVersion;

    internal static SqliteConnection Open(string path, SqliteOpenMode mode, string pragmas)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            Pooling = false,
            DefaultTimeout = BusyTimeoutSeconds,
        }.ToString());
        try
        {
            connection.Open();
            using var version = connection.CreateCommand();
            version.CommandText = "SELECT sqlite_version();";
            var sqliteVersion = (string)version.ExecuteScalar()!;
            if (!IsSupported(sqliteVersion))
            {
                throw new FailureException(new Failure(FailureCode.LibrarySqliteTooOld) { Subject = sqliteVersion, Detail = MinimumSqliteVersion.ToString() });
            }

            using var configure = connection.CreateCommand();
            configure.CommandText = string.Create(CultureInfo.InvariantCulture,
                $"PRAGMA foreign_keys = ON; PRAGMA trusted_schema = OFF; PRAGMA busy_timeout = {BusyTimeoutSeconds * 1000}; {pragmas}");
            configure.ExecuteNonQuery();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private SqliteConnection Open(SqliteOpenMode mode, string pragmas) => Open(DatabasePath, mode, pragmas);

    private static bool IsUncPath(string path) =>
        path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)
        || (path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith(@"\\?\", StringComparison.Ordinal) && !path.StartsWith(@"\\.\", StringComparison.Ordinal));

    private static FailureException NetworkPath(string path) => new(new Failure(FailureCode.LibraryOnNetwork) { Subject = path });
}
