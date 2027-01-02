using System.Collections.Concurrent;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using FrogLock.Core.Common;
using FrogLock.Core.Store;
using FrogLock.Infrastructure.FileSystem;
using FrogLock.Infrastructure.Persistence;

namespace FrogLock.Infrastructure.Store;

[SupportedOSPlatform("windows")]
internal sealed class BlobStore : IBlobStore, IDisposable
{
    private const int BufferSize = 1 << 20;

    private static readonly Dictionary<HolderKind, string> _holderNames = new()
    {
        [HolderKind.LibraryEntry] = "library_entry",
        [HolderKind.Installation] = "installation",
        [HolderKind.Operation] = "operation",
        [HolderKind.DownloadJob] = "download_job",
    };

    private readonly SqliteConnectionFactory _database;
    private readonly Func<string, long> _availableBytes;
    private readonly SemaphoreSlim _placement = new(1, 1);

    private readonly ConcurrentDictionary<Sha256, int> _arriving = new();
    private readonly StoreGarbageCollector _collector;

    public BlobStore(string root, IWriteBatch writes, SqliteConnectionFactory database)
        : this(root, writes, database, DiskSpace.AvailableBytes)
    {
    }

    internal BlobStore(string root, IWriteBatch writes, SqliteConnectionFactory database, Func<string, long> availableBytes)
    {
        Root = Path.GetFullPath(root);
        Blobs = Path.Join(Root, "blobs", "sha256");
        Temporary = Path.Join(Root, "tmp");
        _database = database;
        _availableBytes = availableBytes;
        _collector = new StoreGarbageCollector(this, writes, database);
        Directory.CreateDirectory(Blobs);
        Directory.CreateDirectory(Temporary);
    }

    public string Root { get; }

    internal string Blobs { get; }

    internal string Temporary { get; }

    public string PathOf(Sha256 artifact) => Path.Join(Blobs, artifact.Hex[..2], artifact.Hex);

    public async Task<StoredBlob> PutAsync(string sourcePath, CancellationToken cancellationToken)
    {
        var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using (source.ConfigureAwait(false))
        {
            return await PutAsync(source, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<StoredBlob> PutAsync(string sourcePath, ExpectedContent expected, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expected);
        var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using (source.ConfigureAwait(false))
        {
            if (source.Length != expected.Size)
            {
                throw ContentMismatchException.Size(source.Length, expected.Size);
            }

            using var md5 = expected.Md5 is null ? null : IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            using var staged = await StageAsync(source, cancellationToken, md5).ConfigureAwait(false);
            if (md5 is not null && Convert.ToHexStringLower(md5.GetHashAndReset()) is var actual && actual != expected.Md5)
            {
                throw ContentMismatchException.Md5(actual, expected.Md5!);
            }

            await PlaceAsync(staged, cancellationToken).ConfigureAwait(false);
            return staged.Blob;
        }
    }

    internal async Task<StoredBlob> PutAsync(Stream source, CancellationToken cancellationToken)
    {
        using var staged = await StageAsync(source, cancellationToken).ConfigureAwait(false);
        await PlaceAsync(staged, cancellationToken).ConfigureAwait(false);
        return staged.Blob;
    }

    internal async Task<StagedBlob> StageAsync(Stream source, CancellationToken cancellationToken, IncrementalHash? also = null)
    {
        var missing = source.Length - _availableBytes(Temporary);
        if (missing > 0)
        {
            throw new NotEnoughSpaceException(missing, Root);
        }

        var temporary = Path.Join(Temporary, Guid.NewGuid().ToString("N") + DurableFile.TemporarySuffix);
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long size;
            var output = new FileStream(temporary, new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                Options = FileOptions.Asynchronous,
                BufferSize = 0,
                PreallocationSize = source.Length,
            });
            await using (output.ConfigureAwait(false))
            {
                var buffer = new byte[BufferSize];
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    hash.AppendData(buffer, 0, read);
                    also?.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }

                output.Flush(flushToDisk: true);
                size = output.Length;
            }

            return new StagedBlob(temporary, new StoredBlob(Sha256.FromHash(hash.GetHashAndReset()), size));
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    public async Task<BlobCondition> VerifyAsync(Sha256 artifact, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        var path = PathOf(artifact);
        if (!File.Exists(path))
        {
            return BlobCondition.Missing;
        }

        Sha256 actual;
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using (stream.ConfigureAwait(false))
        {
            actual = Sha256.FromHash(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
        }

        if (actual == artifact)
        {
            return BlobCondition.Intact;
        }

        await _placement.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
            File.Move(path, Path.Join(Temporary, $"apartado-{artifact.Hex}-{Guid.NewGuid():N}{DurableFile.TemporarySuffix}"));
        }
        finally
        {
            _placement.Release();
        }

        return BlobCondition.SetAside;
    }

    public void RecordArtifact(WriteTransaction batch, StoredBlob blob, ArtifactProvenance provenance)
    {
        ArgumentNullException.ThrowIfNull(blob);
        ArgumentNullException.ThrowIfNull(provenance);
        using var command = SqliteWriteQueue.Command(batch, """
            INSERT INTO package_artifact (sha256, size, stored_at) VALUES ($sha256, $size, $at)
            ON CONFLICT (sha256) DO UPDATE SET unreferenced_since = NULL;
            INSERT INTO artifact_provenance (sha256, origin, obtained_at) VALUES ($sha256, $origin, $at)
            ON CONFLICT (sha256, origin) DO NOTHING;
            """);
        command.Parameters.AddWithValue("$sha256", blob.Sha256.Hex);
        command.Parameters.AddWithValue("$size", blob.Size);
        command.Parameters.AddWithValue("$origin", provenance.Origin);
        command.Parameters.AddWithValue("$at", provenance.ObtainedAt.ToUnixTimeMilliseconds());
        command.ExecuteNonQuery();
        _arriving.AddOrUpdate(blob.Sha256, 0, (_, count) => Math.Max(0, count - 1));
    }

    public void AddReference(WriteTransaction batch, ArtifactRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        using var command = SqliteWriteQueue.Command(batch, """
            INSERT INTO artifact_ref (sha256, holder_kind, holder_id) VALUES ($sha256, $kind, $id)
            ON CONFLICT DO NOTHING;
            UPDATE package_artifact SET unreferenced_since = NULL WHERE sha256 = $sha256;
            """);
        Bind(command.Parameters, reference);
        command.ExecuteNonQuery();
    }

    public void RemoveReference(WriteTransaction batch, ArtifactRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        using var command = SqliteWriteQueue.Command(batch,
            "DELETE FROM artifact_ref WHERE sha256 = $sha256 AND holder_kind = $kind AND holder_id = $id;");
        Bind(command.Parameters, reference);
        command.ExecuteNonQuery();
    }

    public void HoldExactly(WriteTransaction batch, ArtifactHolder holder, IEnumerable<Sha256> artifacts)
    {
        ArgumentNullException.ThrowIfNull(holder);
        ArgumentNullException.ThrowIfNull(artifacts);
        using (var release = SqliteWriteQueue.Command(batch, "DELETE FROM artifact_ref WHERE holder_kind = $kind AND holder_id = $id;"))
        {
            release.Parameters.AddWithValue("$kind", _holderNames[holder.Kind]);
            release.Parameters.AddWithValue("$id", holder.Id);
            release.ExecuteNonQuery();
        }

        foreach (var artifact in artifacts)
        {
            using var hold = SqliteWriteQueue.Command(batch, """
                INSERT INTO artifact_ref (sha256, holder_kind, holder_id) SELECT sha256, $kind, $id FROM package_artifact WHERE sha256 = $sha256
                ON CONFLICT DO NOTHING;
                UPDATE package_artifact SET unreferenced_since = NULL WHERE sha256 = $sha256;
                """);
            Bind(hold.Parameters, new ArtifactRef(artifact, holder));
            hold.ExecuteNonQuery();
        }
    }

    public IReadOnlyList<ArtifactHolder> HoldersOf(Sha256 artifact)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        using var connection = _database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT holder_kind, holder_id FROM artifact_ref WHERE sha256 = $sha256 ORDER BY holder_kind, holder_id;";
        command.Parameters.AddWithValue("$sha256", artifact.Hex);
        using var reader = command.ExecuteReader();
        var holders = new List<ArtifactHolder>();
        while (reader.Read())
        {
            var kind = reader.GetString(0);
            holders.Add(new ArtifactHolder(_holderNames.Single(pair => pair.Value == kind).Key, reader.GetString(1)));
        }

        return holders;
    }

    public IReadOnlyList<ArtifactRef> ReferencesHeldBy(HolderKind kind)
    {
        using var connection = _database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT sha256, holder_id FROM artifact_ref WHERE holder_kind = $kind ORDER BY holder_id, sha256;";
        command.Parameters.AddWithValue("$kind", _holderNames[kind]);
        using var reader = command.ExecuteReader();
        var references = new List<ArtifactRef>();
        while (reader.Read())
        {
            references.Add(new ArtifactRef(Sha256.Parse(reader.GetString(0)), new ArtifactHolder(kind, reader.GetString(1))));
        }

        return references;
    }

    public IReadOnlyList<ArtifactProvenance> ProvenanceOf(Sha256 artifact)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        using var connection = _database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT origin, obtained_at FROM artifact_provenance WHERE sha256 = $sha256 ORDER BY obtained_at, origin;";
        command.Parameters.AddWithValue("$sha256", artifact.Hex);
        using var reader = command.ExecuteReader();
        var provenance = new List<ArtifactProvenance>();
        while (reader.Read())
        {
            provenance.Add(new ArtifactProvenance(reader.GetString(0), DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(1))));
        }

        return provenance;
    }

    public Task<GarbageCollectionReport> CollectGarbageAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        _collector.RunAsync(now, cancellationToken);

    public Task<FreedSpace> FreeAsync(IReadOnlyCollection<Sha256> artifacts, CancellationToken cancellationToken) => _collector.FreeAsync(artifacts, cancellationToken);

    public IReadOnlyDictionary<Sha256, long> Sizes()
    {
        using var connection = _database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT sha256, size FROM package_artifact;";
        using var reader = command.ExecuteReader();
        var sizes = new Dictionary<Sha256, long>();
        while (reader.Read())
        {
            sizes.Add(Sha256.Parse(reader.GetString(0)), reader.GetInt64(1));
        }

        return sizes;
    }

    public StoreUsage Usage()
    {
        using var connection = _database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT count(*), coalesce(sum(size), 0),
                   count(*) FILTER (WHERE NOT EXISTS (SELECT 1 FROM artifact_ref AS r WHERE r.sha256 = a.sha256)),
                   coalesce(sum(size) FILTER (WHERE NOT EXISTS (SELECT 1 FROM artifact_ref AS r WHERE r.sha256 = a.sha256)), 0)
            FROM package_artifact AS a;
            """;
        using var reader = command.ExecuteReader();
        reader.Read();
        return new StoreUsage(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3));
    }

    internal async Task<bool> DeleteAsync(Sha256 artifact, Func<Task<bool>> deleteRow, CancellationToken cancellationToken)
    {
        await _placement.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_arriving.GetValueOrDefault(artifact) > 0 || !await deleteRow().ConfigureAwait(false))
            {
                return false;
            }

            var path = PathOf(artifact);
            if (File.Exists(path))
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }

            return true;
        }
        finally
        {
            _placement.Release();
        }
    }

    public void Dispose() => _placement.Dispose();

    internal async Task PlaceAsync(StagedBlob staged, CancellationToken cancellationToken)
    {
        await _placement.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _arriving.AddOrUpdate(staged.Blob.Sha256, 1, (_, count) => count + 1);
            var path = PathOf(staged.Blob.Sha256);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (!File.Exists(path))
            {
                DurableFile.Move(staged.Temporary, path);
            }

            File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
        }
        finally
        {
            _placement.Release();
        }
    }

    private static void Bind(Microsoft.Data.Sqlite.SqliteParameterCollection parameters, ArtifactRef reference)
    {
        parameters.AddWithValue("$sha256", reference.Artifact.Hex);
        parameters.AddWithValue("$kind", _holderNames[reference.Holder.Kind]);
        parameters.AddWithValue("$id", reference.Holder.Id);
    }
}

internal sealed class StagedBlob(string temporary, StoredBlob blob) : IDisposable
{
    public StoredBlob Blob { get; } = blob;

    internal string Temporary { get; } = temporary;

    public void Dispose() => File.Delete(Temporary);
}
