using System.Runtime.Versioning;

namespace FrogLock.Infrastructure.Persistence;

[SupportedOSPlatform("windows")]
internal static class CacheDatabase
{
    public static long FileBytes(SqliteConnectionFactory database) =>
        new[] { database.DatabasePath, database.DatabasePath + "-wal" }.Sum(file => new FileInfo(file) is { Exists: true } info ? info.Length : 0);

    public static async Task<long> ClearAsync(SqliteConnectionFactory database, SqliteWriteQueue writes, string deleteAll, CancellationToken cancellationToken)
    {
        var before = FileBytes(database);
        await writes.ExecuteAsync(batch =>
        {
            using var command = SqliteWriteQueue.Command(batch, deleteAll);
            command.ExecuteNonQuery();
        }, cancellationToken).ConfigureAwait(false);
        await Task.Run(() =>
        {
            using var connection = database.OpenWrite();
            using var command = connection.CreateCommand();
            command.CommandText = "VACUUM; PRAGMA wal_checkpoint(TRUNCATE);";
            command.ExecuteNonQuery();
        }, cancellationToken).ConfigureAwait(false);
        return Math.Max(0, before - FileBytes(database));
    }

    public static long BytesIfNotEmpty(SqliteConnectionFactory database, string anyRow)
    {
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = anyRow;
        return (long)command.ExecuteScalar()! == 0 ? 0 : FileBytes(database);
    }
}
