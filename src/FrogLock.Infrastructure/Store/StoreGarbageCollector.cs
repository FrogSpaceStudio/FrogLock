using System.Runtime.Versioning;
using FrogLock.Core.Common;
using FrogLock.Core.Store;
using FrogLock.Infrastructure.FileSystem;
using FrogLock.Infrastructure.Persistence;

namespace FrogLock.Infrastructure.Store;

[SupportedOSPlatform("windows")]
internal sealed class StoreGarbageCollector(BlobStore store, IWriteBatch writes, SqliteConnectionFactory database)
{
    public async Task<GarbageCollectionReport> RunAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        SweepTemporaries();
        var rows = ReadRows();
        var blobs = ReadBlobs();

        var orphans = blobs.Where(blob => !rows.ContainsKey(blob.Key)).ToList();
        var decisions = rows.Select(row => (Artifact: row.Key, Decision: RetentionPolicy.Decide(row.Value.Referenced, row.Value.UnreferencedSince, now))).ToList();
        await writes.ExecuteAsync(batch =>
        {
            foreach (var (artifact, size) in orphans)
            {
                Adopt(batch, artifact, size, now);
            }

            foreach (var (artifact, decision) in decisions)
            {
                if (decision is RetentionDecision.Mark or RetentionDecision.Unmark)
                {
                    SetMark(batch, artifact, decision == RetentionDecision.Mark ? now : null);
                }
            }
        }, cancellationToken).ConfigureAwait(false);

        var cutoff = now - RetentionPolicy.MinimumUnreferencedAge;
        var deleted = new List<Sha256>();
        foreach (var (artifact, _) in decisions.Where(item => item.Decision == RetentionDecision.Delete))
        {
            var removed = await store.DeleteAsync(artifact, () => writes.ExecuteAsync(batch => DeleteRow(batch, artifact, cutoff), cancellationToken), cancellationToken).ConfigureAwait(false);
            if (removed)
            {
                deleted.Add(artifact);
            }
        }

        var missing = rows.Keys.Where(artifact => !blobs.ContainsKey(artifact) && !deleted.Contains(artifact)).OrderBy(artifact => artifact.Hex, StringComparer.Ordinal).ToList();
        return new GarbageCollectionReport(deleted, missing);
    }

    public async Task<FreedSpace> FreeAsync(IReadOnlyCollection<Sha256> artifacts, CancellationToken cancellationToken)
    {
        var asked = artifacts.ToHashSet();
        var sizes = store.Sizes();
        var (files, bytes) = (0, 0L);
        foreach (var artifact in ReadRows().Where(row => !row.Value.Referenced).Select(row => row.Key).Where(artifact => asked.Contains(artifact)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (await store.DeleteAsync(artifact, () => writes.ExecuteAsync(batch => DeleteRow(batch, artifact, cutoff: null), cancellationToken), cancellationToken).ConfigureAwait(false))
                {
                    files++;
                    bytes += sizes.GetValueOrDefault(artifact);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        return new FreedSpace(files, bytes);
    }

    private void SweepTemporaries()
    {
        foreach (var temporary in Directory.EnumerateFiles(store.Temporary, "*" + DurableFile.TemporarySuffix))
        {
            try
            {
                File.Delete(temporary);
            }
            catch (IOException)
            {
            }
        }
    }

    private Dictionary<Sha256, (bool Referenced, DateTimeOffset? UnreferencedSince)> ReadRows()
    {
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT sha256, unreferenced_since, EXISTS (SELECT 1 FROM artifact_ref WHERE artifact_ref.sha256 = package_artifact.sha256)
            FROM package_artifact;
            """;
        using var reader = command.ExecuteReader();
        var rows = new Dictionary<Sha256, (bool, DateTimeOffset?)>();
        while (reader.Read())
        {
            var since = reader.IsDBNull(1) ? (DateTimeOffset?)null : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(1));
            rows.Add(Sha256.Parse(reader.GetString(0)), (reader.GetBoolean(2), since));
        }

        return rows;
    }

    private Dictionary<Sha256, long> ReadBlobs()
    {
        var blobs = new Dictionary<Sha256, long>();
        foreach (var shard in new DirectoryInfo(store.Blobs).EnumerateDirectories())
        {
            foreach (var file in shard.EnumerateFiles())
            {
                if (Sha256.TryParse(file.Name, out var artifact) && artifact.Hex.StartsWith(shard.Name, StringComparison.Ordinal) && shard.Name.Length == 2)
                {
                    blobs.Add(artifact, file.Length);
                }
            }
        }

        return blobs;
    }

    private static void Adopt(WriteTransaction batch, Sha256 artifact, long size, DateTimeOffset now)
    {
        using var command = SqliteWriteQueue.Command(batch, """
            INSERT INTO package_artifact (sha256, size, stored_at, unreferenced_since) VALUES ($sha256, $size, $now, $now)
            ON CONFLICT (sha256) DO NOTHING;
            """);
        command.Parameters.AddWithValue("$sha256", artifact.Hex);
        command.Parameters.AddWithValue("$size", size);
        command.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
        command.ExecuteNonQuery();
    }

    private static void SetMark(WriteTransaction batch, Sha256 artifact, DateTimeOffset? since)
    {
        using var command = SqliteWriteQueue.Command(batch, since is null
            ? "UPDATE package_artifact SET unreferenced_since = NULL WHERE sha256 = $sha256;"
            : """
              UPDATE package_artifact SET unreferenced_since = $since
              WHERE sha256 = $sha256 AND unreferenced_since IS NULL
                AND NOT EXISTS (SELECT 1 FROM artifact_ref WHERE artifact_ref.sha256 = $sha256);
              """);
        command.Parameters.AddWithValue("$sha256", artifact.Hex);
        if (since is { } at)
        {
            command.Parameters.AddWithValue("$since", at.ToUnixTimeMilliseconds());
        }

        command.ExecuteNonQuery();
    }

    private static bool DeleteRow(WriteTransaction batch, Sha256 artifact, DateTimeOffset? cutoff)
    {
        const string Collectible = """
            ($cutoff IS NULL OR EXISTS (SELECT 1 FROM package_artifact WHERE sha256 = $sha256 AND unreferenced_since <= $cutoff))
            AND NOT EXISTS (SELECT 1 FROM artifact_ref WHERE sha256 = $sha256)
            """;
        using var provenance = SqliteWriteQueue.Command(batch, $"DELETE FROM artifact_provenance WHERE sha256 = $sha256 AND {Collectible};");
        using var row = SqliteWriteQueue.Command(batch, $"DELETE FROM package_artifact WHERE sha256 = $sha256 AND {Collectible};");
        foreach (var command in new[] { provenance, row })
        {
            command.Parameters.AddWithValue("$sha256", artifact.Hex);
            command.Parameters.AddWithValue("$cutoff", (object?)cutoff?.ToUnixTimeMilliseconds() ?? DBNull.Value);
        }

        provenance.ExecuteNonQuery();
        return row.ExecuteNonQuery() == 1;
    }
}
