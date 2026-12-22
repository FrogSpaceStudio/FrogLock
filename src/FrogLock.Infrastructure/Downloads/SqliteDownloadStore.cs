using System.Runtime.Versioning;
using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Downloads;
using FrogLock.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace FrogLock.Infrastructure.Downloads;

[SupportedOSPlatform("windows")]
internal sealed class SqliteDownloadStore(SqliteConnectionFactory database) : IDownloadStore
{
    private const string Columns =
        "id, provider, section, item_id, item_name, version, offer_hash, file_id, file_name, size, md5, state, retry_at, failure, restarted, content_sha256, created_at, picked";

    private static readonly Dictionary<DownloadState, string> _stateNames = new()
    {
        [DownloadState.Queued] = "queued",
        [DownloadState.Running] = "running",
        [DownloadState.Waiting] = "waiting",
        [DownloadState.Paused] = "paused",
        [DownloadState.Verifying] = "verifying",
        [DownloadState.Completed] = "completed",
        [DownloadState.Failed] = "failed",
        [DownloadState.Cancelled] = "cancelled",
    };

    public void Save(WriteTransaction batch, DownloadJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        var source = job.Source;
        using var command = SqliteWriteQueue.Command(batch, $"""
            INSERT INTO download_job ({Columns})
            VALUES ($id, $provider, $section, $item, $itemName, $version, $offer, $file, $fileName, $size, $md5, $state, $retryAt, $failure, $restarted, $content, $createdAt, $picked)
            ON CONFLICT (id) DO UPDATE SET
                version = excluded.version, offer_hash = excluded.offer_hash, file_id = excluded.file_id, file_name = excluded.file_name,
                size = excluded.size, md5 = excluded.md5, picked = excluded.picked, state = excluded.state, retry_at = excluded.retry_at,
                failure = excluded.failure, restarted = excluded.restarted, content_sha256 = excluded.content_sha256;
            """);
        command.Parameters.AddWithValue("$id", job.Id.ToString());
        command.Parameters.AddWithValue("$provider", source.Item.Provider.ToString());
        command.Parameters.AddWithValue("$section", source.Item.Section.ToString());
        command.Parameters.AddWithValue("$item", source.Item.Id);
        command.Parameters.AddWithValue("$itemName", source.ItemName);
        command.Parameters.AddWithValue("$version", (object?)source.Version ?? DBNull.Value);
        command.Parameters.AddWithValue("$offer", source.OfferHash);
        command.Parameters.AddWithValue("$file", source.File.Id);
        command.Parameters.AddWithValue("$fileName", source.FileName);
        command.Parameters.AddWithValue("$size", source.Size);
        command.Parameters.AddWithValue("$md5", (object?)source.Md5Hint ?? DBNull.Value);
        command.Parameters.AddWithValue("$state", _stateNames[job.State]);
        command.Parameters.AddWithValue("$retryAt", (object?)job.RetryAt?.ToUnixTimeMilliseconds() ?? DBNull.Value);
        command.Parameters.AddWithValue("$failure", job.Failure is { } failure ? FailureJson.Write(failure) : DBNull.Value);
        command.Parameters.AddWithValue("$restarted", job.Restarted ? 1 : 0);
        command.Parameters.AddWithValue("$content", (object?)job.Content?.Hex ?? DBNull.Value);
        command.Parameters.AddWithValue("$createdAt", job.CreatedAt.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$picked", source.PickedByFrogLock ? 1 : 0);
        command.ExecuteNonQuery();
    }

    public DownloadJob? Find(Guid id) =>
        Read($"SELECT {Columns} FROM download_job WHERE id = $id;", parameters => parameters.AddWithValue("$id", id.ToString())).SingleOrDefault();

    public IReadOnlyList<DownloadJob> ForItem(ProviderItemId item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return Read($"""
            SELECT {Columns} FROM download_job WHERE provider = $provider AND section = $section AND item_id = $item
            ORDER BY created_at DESC, id DESC;
            """, parameters =>
        {
            parameters.AddWithValue("$provider", item.Provider.ToString());
            parameters.AddWithValue("$section", item.Section.ToString());
            parameters.AddWithValue("$item", item.Id);
        });
    }

    public IReadOnlyList<DownloadJob> Active() =>
        Read($"SELECT {Columns} FROM download_job WHERE state NOT IN ('completed', 'cancelled') ORDER BY created_at, id;", _ => { });

    public IReadOnlyList<DownloadJob> Paused() =>
        Read($"""
            WITH paused AS (SELECT job.*, (SELECT max(coalesce(stopped.finished_at, stopped.created_at)) FROM operation AS stopped
                    WHERE stopped.kind = 'download' AND coalesce(stopped.installation_id, stopped.input) = job.id) AS paused_at
                FROM download_job AS job WHERE job.state = 'paused')
            SELECT {Columns} FROM paused
            WHERE NOT EXISTS (SELECT 1 FROM download_job AS other
                    WHERE other.provider = paused.provider AND other.section = paused.section AND other.item_id = paused.item_id
                        AND other.id <> paused.id AND other.state <> 'cancelled' AND other.created_at >= paused.paused_at)
                AND NOT EXISTS (SELECT 1 FROM installed_release AS installed
                    WHERE installed.provider = paused.provider AND installed.section = paused.section AND installed.item_id = paused.item_id
                        AND installed.installed_at >= paused.paused_at
                        AND NOT EXISTS (SELECT 1 FROM download_job AS together
                            WHERE together.provider = paused.provider AND together.section = paused.section AND together.item_id = paused.item_id
                                AND together.id <> paused.id AND together.state = 'completed' AND together.created_at < paused.paused_at))
            ORDER BY created_at DESC, id DESC;
            """, _ => { });

    private List<DownloadJob> Read(string sql, Action<SqliteParameterCollection> bind)
    {
        using var connection = database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        bind(command.Parameters);
        using var reader = command.ExecuteReader();
        var jobs = new List<DownloadJob>();
        while (reader.Read())
        {
            var provider = Enum.Parse<CatalogProvider>(reader.GetString(1));
            var source = new DownloadSource(
                new ProviderItemId(provider, Enum.Parse<CatalogSection>(reader.GetString(2)), reader.GetInt64(3)),
                reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.GetString(6),
                new ProviderFileId(provider, reader.GetInt64(7)),
                reader.GetString(8),
                reader.GetInt64(9),
                reader.IsDBNull(10) ? null : reader.GetString(10))
            {
                PickedByFrogLock = reader.GetInt64(17) == 1,
            };
            jobs.Add(new DownloadJob(
                Guid.Parse(reader.GetString(0)),
                source,
                _stateNames.Single(pair => pair.Value == reader.GetString(11)).Key,
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(16)))
            {
                RetryAt = reader.IsDBNull(12) ? null : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(12)),
                Failure = reader.IsDBNull(13) ? null : FailureJson.Read(reader.GetString(13)),
                Restarted = reader.GetInt64(14) == 1,
                Content = reader.IsDBNull(15) ? null : Sha256.Parse(reader.GetString(15)),
            });
        }

        return jobs;
    }
}
