using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Serialization;
using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace FrogLock.Infrastructure.Catalog;

[SupportedOSPlatform("windows")]
internal sealed partial class CatalogCache : ICatalogProvider, ILocalCatalog, IDisposable
{
    public const int SchemaVersion = 4;

    public static readonly TimeSpan PageFresh = TimeSpan.FromMinutes(10);

    public static readonly TimeSpan ProfileFresh = TimeSpan.FromHours(1);

    public static readonly TimeSpan CoverFresh = TimeSpan.FromDays(7);

    public static readonly TimeSpan Kept = TimeSpan.FromDays(30);

    private const string Schema = """
        CREATE TABLE provider_item (
            provider TEXT NOT NULL,
            section TEXT NOT NULL,
            item_id INTEGER NOT NULL,
            summary TEXT NOT NULL,
            name TEXT NOT NULL,
            author TEXT,
            category_id INTEGER,
            root_id INTEGER,
            added_at INTEGER,
            modified_at INTEGER,
            likes INTEGER,
            rating TEXT NOT NULL,
            seen_at INTEGER NOT NULL,
            requested_at INTEGER NOT NULL,
            sync_run INTEGER,
            availability TEXT NOT NULL DEFAULT 'Available',
            availability_since INTEGER,
            PRIMARY KEY (provider, section, item_id)
        ) STRICT, WITHOUT ROWID;
        CREATE TABLE provider_release (
            provider TEXT NOT NULL,
            section TEXT NOT NULL,
            item_id INTEGER NOT NULL,
            offer_hash TEXT NOT NULL,
            profile TEXT NOT NULL,
            saved_at INTEGER NOT NULL,
            PRIMARY KEY (provider, section, item_id)
        ) STRICT, WITHOUT ROWID;
        CREATE TABLE page_cache (
            query_key TEXT NOT NULL PRIMARY KEY,
            section TEXT NOT NULL,
            item_ids TEXT NOT NULL,
            total_count INTEGER NOT NULL,
            is_last INTEGER NOT NULL,
            saved_at INTEGER NOT NULL
        ) STRICT, WITHOUT ROWID;
        CREATE TABLE provider_category (
            provider TEXT NOT NULL,
            section TEXT NOT NULL,
            category_id INTEGER NOT NULL,
            name TEXT NOT NULL,
            parent_id INTEGER,
            icon TEXT,
            PRIMARY KEY (provider, section, category_id)
        ) STRICT, WITHOUT ROWID;
        CREATE TABLE sync_state (
            provider TEXT NOT NULL,
            section TEXT NOT NULL,
            state TEXT NOT NULL,
            PRIMARY KEY (provider, section)
        ) STRICT, WITHOUT ROWID;
        """;

    private const string CollectionSchema = """
        CREATE TABLE IF NOT EXISTS collection_page (
            provider TEXT NOT NULL,
            collection_id INTEGER NOT NULL,
            page INTEGER NOT NULL,
            items TEXT NOT NULL,
            omitted INTEGER NOT NULL,
            total_count INTEGER NOT NULL,
            page_size INTEGER NOT NULL,
            is_last INTEGER NOT NULL,
            saved_at INTEGER NOT NULL,
            PRIMARY KEY (provider, collection_id, page)
        ) STRICT, WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS collection_hero (
            provider TEXT NOT NULL,
            collection_id INTEGER NOT NULL,
            hero_ids TEXT NOT NULL,
            saved_at INTEGER NOT NULL,
            PRIMARY KEY (provider, collection_id)
        ) STRICT, WITHOUT ROWID;

        """;

    private readonly ICatalogProvider _inner;
    private readonly CatalogProvider _provider;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly SqliteConnectionFactory _database;
    private readonly SqliteWriteQueue _writes;
    private readonly ConcurrentDictionary<string, Task<CatalogPage>> _revalidating = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<ProviderItemId, (CardFacts Facts, DateTimeOffset At)> _cardFacts = new();

    private readonly ConcurrentDictionary<ProviderItemId, (IReadOnlyList<ModUpdate> Updates, DateTimeOffset At)> _updates = new();

    private readonly ConcurrentDictionary<string, (IReadOnlyList<AuthorMatch> Authors, DateTimeOffset At)> _authors = new(StringComparer.OrdinalIgnoreCase);
    private long _version;

    public CatalogCache(string databasePath, CatalogProvider provider, ICatalogProvider inner, TimeProvider time, ILogger<CatalogCache> logger)
    {
        _inner = inner;
        _provider = provider;
        _time = time;
        _logger = logger;
        _database = Open(databasePath, time, logger);
        _writes = new SqliteWriteQueue(_database);
    }

    public string DatabasePath => _database.DatabasePath;

    public long Version => Interlocked.Read(ref _version);

    internal Action<CatalogSyncState>? OnPageWritten { get; set; }

    public async Task<CatalogPage> SearchAsync(CatalogQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var key = Key(query);
        var cached = await Read(() => ReadPage(key, query), cancellationToken);
        if (cached is not null && _time.GetUtcNow() - cached.Freshness.SavedAt < PageFresh)
        {
            _revalidating.TryRemove(key, out _);
            return cached;
        }

        if (_revalidating.TryRemove(key, out var refresh))
        {
            try
            {
                return await refresh.WaitAsync(cancellationToken);
            }
            catch (CatalogUnavailableException exception) when (cached is not null)
            {
                return cached with { Freshness = new CatalogFreshness(cached.Freshness.SavedAt, exception.Failure) };
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
            }
        }

        if (cached is null)
        {
            return await FetchAsync(key, query, cancellationToken);
        }

        var started = FetchAsync(key, query, cancellationToken);
        if (!started.IsCompleted)
        {
            _revalidating[key] = started;
            return cached with { Freshness = cached.Freshness with { Revalidating = true } };
        }

        try
        {
            return await started;
        }
        catch (CatalogUnavailableException exception)
        {
            return cached with { Freshness = new CatalogFreshness(cached.Freshness.SavedAt, exception.Failure) };
        }
    }

    public async Task<CatalogPage> PreviewCollectionAsync(ProviderItemId collection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(collection);
        var query = new CatalogQuery(collection.Section, "", CatalogSort.Newest, 1, collection: collection.Id);
        var cached = await Read(() => ReadPage(Key(query), query), cancellationToken);
        if (cached is not null && _time.GetUtcNow() - cached.Freshness.SavedAt < CoverFresh)
        {
            return cached;
        }

        try
        {
            var page = await _inner.PreviewCollectionAsync(collection, cancellationToken);
            await TrySaveAsync(batch => StorePage(batch, Key(query), page), cancellationToken);
            return page;
        }
        catch (CatalogUnavailableException) when (cached is not null)
        {
            return cached;
        }
    }

    public Task<IReadOnlyDictionary<long, ModRelease>> GetReleasesAsync(CatalogSection section, IReadOnlyList<long> ids, CancellationToken cancellationToken) =>
        _inner.GetReleasesAsync(section, ids, cancellationToken);

    public Task<ModProfile> GetProfileAsync(ProviderItemId item, CancellationToken cancellationToken) =>
        ProfileAsync(item, _inner.GetProfileAsync, cancellationToken);

    public Task<ModProfile> PreviewProfileAsync(ProviderItemId item, CancellationToken cancellationToken) =>
        ProfileAsync(item, _inner.PreviewProfileAsync, cancellationToken);

    private async Task<ModProfile> ProfileAsync(ProviderItemId item, Func<ProviderItemId, CancellationToken, Task<ModProfile>> ask, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        var cached = await Task.Run(() => ReadProfile(item), cancellationToken);
        if (cached is not null && _time.GetUtcNow() - cached.Freshness.SavedAt < ProfileFresh)
        {
            return cached;
        }

        ModProfile profile;
        try
        {
            profile = await ask(item, cancellationToken);
        }
        catch (CatalogUnavailableException exception) when (exception.Failure.Kind is CatalogFailureKind.NotFound or CatalogFailureKind.Retired)
        {
            var state = exception.Failure.Kind == CatalogFailureKind.Retired ? AvailabilityState.Retired : AvailabilityState.Unavailable;
            await TrySaveAsync(batch => MarkAvailability(batch, item.Section, [new ProviderItemStatus(item.Id, state)], _time.GetUtcNow()), cancellationToken);
            if (cached is null)
            {
                throw;
            }

            return cached with { Freshness = new CatalogFreshness(cached.Freshness.SavedAt, exception.Failure) };
        }
        catch (CatalogUnavailableException exception) when (cached is not null)
        {
            return cached with { Freshness = new CatalogFreshness(cached.Freshness.SavedAt, exception.Failure) };
        }

        var saved = await TrySaveAsync(batch => StoreProfile(batch, profile), cancellationToken);
        return saved ? profile : profile with { Freshness = profile.Freshness with { NotSaved = true } };
    }

    public async Task<ResolvedDownload> ResolveDownloadAsync(ProviderItemId item, ProviderFileId file, CancellationToken cancellationToken)
    {
        try
        {
            var resolved = await _inner.ResolveDownloadAsync(item, file, cancellationToken);
            if (await Task.Run(() => TryReadProfile(item), cancellationToken) is { } saved
                && saved.Release.Files.Any(known => known.Id == file && (known.Size != resolved.Size || known.Md5Hint != resolved.Md5Hint)))
            {
                await TrySaveAsync(batch => AgeProfile(batch, item), CancellationToken.None);
            }

            return resolved;
        }
        catch (CatalogUnavailableException exception) when (exception.Failure.Kind == CatalogFailureKind.FileWithdrawn)
        {
            await TrySaveAsync(batch => AgeProfile(batch, item), CancellationToken.None);
            throw;
        }
    }

    public Task<ProviderListing> ListAsync(CatalogSection section, CatalogSort sort, int page, int perPage, CancellationToken cancellationToken) =>
        _inner.ListAsync(section, sort, page, perPage, cancellationToken);

    public Task<IReadOnlyList<ProviderCategory>> GetCategoriesAsync(CatalogSection section, long? parent, CancellationToken cancellationToken) =>
        _inner.GetCategoriesAsync(section, parent, cancellationToken);

    public Task<IReadOnlyList<ProviderItemStatus>> ProbeAsync(CatalogSection section, IReadOnlyList<long> ids, CancellationToken cancellationToken) =>
        _inner.ProbeAsync(section, ids, cancellationToken);

    public async Task<IReadOnlyList<AuthorMatch>> FindAuthorsAsync(string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        var now = _time.GetUtcNow();
        if (_authors.TryGetValue(name, out var known) && now - known.At < ProfileFresh)
        {
            return known.Authors;
        }

        var authors = await _inner.FindAuthorsAsync(name, cancellationToken);
        _authors[name] = (authors, now);
        return authors;
    }

    public async Task<IReadOnlyList<ModUpdate>> GetUpdatesAsync(ProviderItemId item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        var now = _time.GetUtcNow();
        if (_updates.TryGetValue(item, out var known) && now - known.At < ProfileFresh)
        {
            return known.Updates;
        }

        var updates = await _inner.GetUpdatesAsync(item, cancellationToken);
        _updates[item] = (updates, now);
        return updates;
    }

    public async Task<IReadOnlyDictionary<long, CardFacts>> GetCardFactsAsync(CatalogSection section, IReadOnlyList<long> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var now = _time.GetUtcNow();
        var found = new Dictionary<long, CardFacts>();
        var missing = new List<long>();
        foreach (var id in ids.Distinct())
        {
            if (_cardFacts.TryGetValue(new ProviderItemId(_provider, section, id), out var known) && now - known.At < PageFresh)
            {
                found[id] = known.Facts;
            }
            else
            {
                missing.Add(id);
            }
        }

        if (missing.Count > 0)
        {
            foreach (var (id, facts) in await _inner.GetCardFactsAsync(section, missing, cancellationToken))
            {
                _cardFacts[new ProviderItemId(_provider, section, id)] = (facts, now);
                found[id] = facts;
            }
        }

        return found;
    }

    public Task<LocalCatalogContent> ReadAsync(CatalogSection section, CancellationToken cancellationToken) =>
        Read(() =>
        {
            using var connection = _database.OpenRead();
            using var moment = connection.BeginTransaction(deferred: true);
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT summary FROM provider_item WHERE provider = $provider AND section = $section AND availability = 'Available';
                """;
            command.Parameters.AddWithValue("$provider", _provider.ToString());
            command.Parameters.AddWithValue("$section", section.ToString());

            var rows = new List<byte[]>();
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    rows.Add(reader.GetFieldValue<byte[]>(0));
                }
            }

            var parsed = new CatalogItem?[rows.Count];
            Parallel.For(0, rows.Count, new ParallelOptions { CancellationToken = cancellationToken },
                at => parsed[at] = Deserialize(rows[at], CatalogCacheJson.Default.CatalogItem));
            var items = parsed.OfType<CatalogItem>().Where(item => item.Id.Section == section).ToList();

            command.CommandText = "SELECT category_id, name, parent_id, icon FROM provider_category WHERE provider = $provider AND section = $section;";
            command.Parameters["$section"].Value = (section == CatalogSection.Collection ? CatalogSection.Mod : section).ToString();
            var categories = new List<CatalogCategory>();
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    categories.Add(new CatalogCategory(reader.GetInt64(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetInt64(2),
                        reader.IsDBNull(3) ? null : new Uri(reader.GetString(3))));
                }
            }

            return new LocalCatalogContent(items, categories, ReadState(connection, section))
            {
                CollectionHeroes = section == CatalogSection.Collection ? ReadCollectionHeroes(connection) : new Dictionary<long, IReadOnlyList<long>>(),
            };
        }, cancellationToken);

    private Dictionary<long, IReadOnlyList<long>> ReadCollectionHeroes(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT collection_id, hero_ids FROM collection_hero WHERE provider = $provider;";
        command.Parameters.AddWithValue("$provider", _provider.ToString());
        var found = new Dictionary<long, IReadOnlyList<long>>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (Deserialize(reader.GetString(1), CatalogCacheJson.Default.Int64Array) is { } heroes)
            {
                found[reader.GetInt64(0)] = heroes;
            }
        }

        return found;
    }

    public Task SaveCollectionHeroesAsync(IReadOnlyDictionary<long, IReadOnlyList<long>> heroes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(heroes);
        return WriteAsync(batch =>
        {
            using var command = SqliteWriteQueue.Command(batch,
                "INSERT OR REPLACE INTO collection_hero (provider, collection_id, hero_ids, saved_at) VALUES ($provider, $collection, $heroes, $savedAt);");
            command.Parameters.AddWithValue("$provider", _provider.ToString());
            command.Parameters.AddWithValue("$savedAt", _time.GetUtcNow().ToUnixTimeMilliseconds());
            var collection = command.Parameters.Add("$collection", SqliteType.Integer);
            var ids = command.Parameters.Add("$heroes", SqliteType.Text);
            foreach (var (id, mine) in heroes)
            {
                collection.Value = id;
                ids.Value = JsonSerializer.Serialize(mine.ToArray(), CatalogCacheJson.Default.Int64Array);
                command.ExecuteNonQuery();
            }
        }, changesItems: heroes.Count > 0, cancellationToken);
    }

    public Task<CatalogSyncState> ReadStateAsync(CatalogSection section, CancellationToken cancellationToken) =>
        Read(() =>
        {
            using var connection = _database.OpenRead();
            return ReadState(connection, section);
        }, cancellationToken);

    public Task SaveAsync(CatalogSyncState state, ProviderListing? listing, bool seenInRun, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        return WriteAsync(batch =>
        {
            if (listing is not null)
            {
                var savedAt = _time.GetUtcNow().ToUnixTimeMilliseconds();
                foreach (var item in listing.Items)
                {
                    StoreItem(batch, item, savedAt, listing.RequestedAt.ToUnixTimeMilliseconds(), seenInRun ? state.RunId : null);
                }

                OnPageWritten?.Invoke(state);
            }

            StoreState(batch, state);
        }, changesItems: listing is { Items.Count: > 0 }, cancellationToken);
    }

    public Task SaveCategoriesAsync(CatalogSyncState state, IReadOnlyList<CatalogCategory> categories, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(categories);
        return WriteAsync(batch =>
        {
            using (var clear = SqliteWriteQueue.Command(batch, "DELETE FROM provider_category WHERE provider = $provider AND section = $section;"))
            {
                clear.Parameters.AddWithValue("$provider", _provider.ToString());
                clear.Parameters.AddWithValue("$section", state.Section.ToString());
                clear.ExecuteNonQuery();
            }

            using var command = SqliteWriteQueue.Command(batch, """
                INSERT OR REPLACE INTO provider_category (provider, section, category_id, name, parent_id, icon)
                VALUES ($provider, $section, $id, $name, $parent, $icon);
                """);
            command.Parameters.AddWithValue("$provider", _provider.ToString());
            command.Parameters.AddWithValue("$section", state.Section.ToString());
            var id = command.Parameters.Add("$id", SqliteType.Integer);
            var name = command.Parameters.Add("$name", SqliteType.Text);
            var parent = command.Parameters.Add("$parent", SqliteType.Integer);
            var icon = command.Parameters.Add("$icon", SqliteType.Text);
            foreach (var category in categories)
            {
                id.Value = category.Id;
                name.Value = category.Name;
                parent.Value = (object?)category.ParentId ?? DBNull.Value;
                icon.Value = (object?)category.Icon?.AbsoluteUri ?? DBNull.Value;
                command.ExecuteNonQuery();
            }

            StoreState(batch, state);
        }, changesItems: true, cancellationToken);
    }

    public Task<int> CountSeenAsync(CatalogSection section, long runId, CancellationToken cancellationToken) =>
        Read(() =>
        {
            using var connection = _database.OpenRead();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT count(*) FROM provider_item WHERE provider = $provider AND section = $section AND sync_run = $run;";
            command.Parameters.AddWithValue("$provider", _provider.ToString());
            command.Parameters.AddWithValue("$section", section.ToString());
            command.Parameters.AddWithValue("$run", runId);
            return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        }, cancellationToken);

    public Task<IReadOnlyList<long>> UnseenAsync(CatalogSection section, long runId, DateTimeOffset startedAt, int limit, CancellationToken cancellationToken) =>
        Read<IReadOnlyList<long>>(() =>
        {
            using var connection = _database.OpenRead();
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT item_id FROM provider_item
                WHERE provider = $provider AND section = $section AND availability = 'Available'
                  AND (sync_run IS NULL OR sync_run <> $run) AND requested_at < $started
                ORDER BY item_id LIMIT $limit;
                """;
            command.Parameters.AddWithValue("$provider", _provider.ToString());
            command.Parameters.AddWithValue("$section", section.ToString());
            command.Parameters.AddWithValue("$run", runId);
            command.Parameters.AddWithValue("$started", startedAt.ToUnixTimeMilliseconds());
            command.Parameters.AddWithValue("$limit", limit);
            var ids = new List<long>();
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                ids.Add(reader.GetInt64(0));
            }

            return ids;
        }, cancellationToken);

    public Task SetAvailabilityAsync(CatalogSection section, IReadOnlyList<ProviderItemStatus> statuses, DateTimeOffset at, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(statuses);
        return WriteAsync(batch => MarkAvailability(batch, section, statuses, at), changesItems: statuses.Count > 0, cancellationToken);
    }

    public void Dispose() => _writes.Dispose();

    public long SizeBytes => CacheDatabase.BytesIfNotEmpty(_database,
        "SELECT EXISTS (SELECT 1 FROM provider_item) OR EXISTS (SELECT 1 FROM provider_release) OR EXISTS (SELECT 1 FROM page_cache) OR EXISTS (SELECT 1 FROM collection_page);");

    public async Task<long> ClearAsync(CancellationToken cancellationToken)
    {
        var freed = await CacheDatabase.ClearAsync(_database, _writes,
            "DELETE FROM page_cache; DELETE FROM collection_page; DELETE FROM collection_hero; DELETE FROM provider_release; DELETE FROM provider_item; DELETE FROM provider_category; DELETE FROM sync_state;",
            cancellationToken);
        Interlocked.Increment(ref _version);
        return freed;
    }

    internal string Key(CatalogQuery query) => query.Collection is { } collection
        ? string.Create(CultureInfo.InvariantCulture, $"{_provider}/{query.Section}/{collection}?page={query.Page}")
        : string.Create(CultureInfo.InvariantCulture,
            $"{_provider}/{query.Section}?sort={query.Sort}&category={query.RemoteCategory}&author={query.Submitter}&page={query.Page}x{query.PerPage}&text={query.Text}");

    private static SqliteConnectionFactory Open(string path, TimeProvider time, ILogger logger)
    {
        var database = new SqliteConnectionFactory(path);
        try
        {
            if (Prepare(database, time))
            {
                return database;
            }
        }
        catch (SqliteException exception)
        {
            UnreadableLog(logger, exception, path);
        }

        RecreatedLog(logger, path);
        foreach (var file in new[] { path, path + "-wal", path + "-shm" })
        {
            File.Delete(file);
        }

        return Prepare(database, time)
            ? database
            : throw new InvalidOperationException($"No se pudo crear la caché del catálogo en «{path}».");
    }

    private static bool Prepare(SqliteConnectionFactory database, TimeProvider time)
    {
        using var connection = database.OpenWrite();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        var version = Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        if (version == 0)
        {
            command.CommandText = "SELECT count(*) FROM sqlite_schema;";
            if ((long)command.ExecuteScalar()! != 0)
            {
                return false;
            }

            using var transaction = connection.BeginTransaction();
            command.Transaction = transaction;
            command.CommandText = Schema + "\n" + CollectionSchema + string.Create(CultureInfo.InvariantCulture, $"PRAGMA user_version = {SchemaVersion};");
            command.ExecuteNonQuery();
            transaction.Commit();
            return true;
        }

        if (version != SchemaVersion)
        {
            return false;
        }

        command.CommandText = CollectionSchema + """
            DELETE FROM page_cache WHERE saved_at < $before;
            DELETE FROM collection_page WHERE saved_at < $before;
            DELETE FROM collection_hero WHERE saved_at < $before;
            DELETE FROM provider_release WHERE saved_at < $before;
            DELETE FROM provider_item WHERE seen_at < $before OR (availability <> 'Available' AND availability_since < $before);
            """;
        command.Parameters.AddWithValue("$before", (time.GetUtcNow() - Kept).ToUnixTimeMilliseconds());
        command.ExecuteNonQuery();
        return true;
    }

    private CatalogPage? ReadPage(string key, CatalogQuery query)
    {
        using var connection = _database.OpenRead();
        using var command = connection.CreateCommand();
        if (query.Collection is { } collection)
        {
            return ReadCollection(command, query, collection);
        }

        command.CommandText = "SELECT item_ids, total_count, is_last, saved_at FROM page_cache WHERE query_key = $key;";
        command.Parameters.AddWithValue("$key", key);
        long[] ids;
        int total;
        bool isLast;
        DateTimeOffset savedAt;
        using (var reader = command.ExecuteReader())
        {
            if (!reader.Read())
            {
                return null;
            }

            ids = Deserialize(reader.GetString(0), CatalogCacheJson.Default.Int64Array) ?? [];
            total = reader.GetInt32(1);
            isLast = reader.GetInt64(2) != 0;
            savedAt = DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(3));
        }

        command.CommandText = "SELECT summary FROM provider_item WHERE provider = $provider AND section = $section AND item_id = $id;";
        command.Parameters.Clear();
        command.Parameters.AddWithValue("$provider", _provider.ToString());
        command.Parameters.AddWithValue("$section", query.Section.ToString());
        var id = command.Parameters.Add("$id", SqliteType.Integer);
        var items = new List<CatalogItem>(ids.Length);
        foreach (var itemId in ids)
        {
            id.Value = itemId;
            if (command.ExecuteScalar() is not string summary || Deserialize(summary, CatalogCacheJson.Default.CatalogItem) is not { } item)
            {
                return null;
            }

            items.Add(item);
        }

        return new CatalogPage(query, items, total, isLast, new CatalogFreshness(savedAt));
    }

    private CatalogPage? ReadCollection(SqliteCommand command, CatalogQuery query, long collection)
    {
        command.CommandText = """
            SELECT items, omitted, total_count, page_size, is_last, saved_at FROM collection_page
            WHERE provider = $provider AND collection_id = $collection AND page = $page;
            """;
        command.Parameters.AddWithValue("$provider", _provider.ToString());
        command.Parameters.AddWithValue("$collection", collection);
        command.Parameters.AddWithValue("$page", query.Page);
        using var reader = command.ExecuteReader();
        return reader.Read() && Deserialize(reader.GetString(0), CatalogCacheJson.Default.CatalogItemArray) is { } items
            ? new CatalogPage(query, items, reader.GetInt32(2), reader.GetInt64(4) != 0, new CatalogFreshness(DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(5))))
            {
                Omitted = reader.GetInt32(1),
                PageSize = reader.GetInt32(3),
            }
            : null;
    }

    private ModProfile? TryReadProfile(ProviderItemId item)
    {
        try
        {
            return ReadProfile(item);
        }
        catch (Exception exception) when (exception is SqliteException or CatalogStorageException)
        {
            NotReadLog(_logger, exception);
            return null;
        }
    }

    private ModProfile? ReadProfile(ProviderItemId item)
    {
        using var connection = _database.OpenRead();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT profile, saved_at FROM provider_release WHERE provider = $provider AND section = $section AND item_id = $id;";
        command.Parameters.AddWithValue("$provider", item.Provider.ToString());
        command.Parameters.AddWithValue("$section", item.Section.ToString());
        command.Parameters.AddWithValue("$id", item.Id);
        using var reader = command.ExecuteReader();
        return reader.Read() && Deserialize(reader.GetString(0), CatalogCacheJson.Default.ModProfile) is { } profile && profile.Item.Id == item
            ? profile with { Freshness = new CatalogFreshness(DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(1))) }
            : null;
    }

    private void StorePage(WriteTransaction batch, string key, CatalogPage page)
    {
        var savedAt = page.Freshness.SavedAt.ToUnixTimeMilliseconds();
        if (page.Query.Collection is { } collection)
        {
            StoreCollection(batch, collection, page, savedAt);
            return;
        }

        foreach (var item in page.Items)
        {
            StoreItem(batch, item, savedAt, savedAt, null);
        }

        using var command = SqliteWriteQueue.Command(batch, """
            INSERT INTO page_cache (query_key, section, item_ids, total_count, is_last, saved_at)
            VALUES ($key, $section, $ids, $total, $isLast, $savedAt)
            ON CONFLICT (query_key) DO UPDATE SET item_ids = excluded.item_ids, total_count = excluded.total_count,
                is_last = excluded.is_last, saved_at = excluded.saved_at;
            """);
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$section", page.Query.Section.ToString());
        command.Parameters.AddWithValue("$ids", JsonSerializer.Serialize(page.Items.Select(item => item.Id.Id).ToArray(), CatalogCacheJson.Default.Int64Array));
        command.Parameters.AddWithValue("$total", page.TotalCount);
        command.Parameters.AddWithValue("$isLast", page.IsLastPage ? 1 : 0);
        command.Parameters.AddWithValue("$savedAt", savedAt);
        command.ExecuteNonQuery();
    }

    private void StoreCollection(WriteTransaction batch, long collection, CatalogPage page, long savedAt)
    {
        using var command = SqliteWriteQueue.Command(batch, """
            INSERT INTO collection_page (provider, collection_id, page, items, omitted, total_count, page_size, is_last, saved_at)
            VALUES ($provider, $collection, $page, $items, $omitted, $total, $size, $isLast, $savedAt)
            ON CONFLICT (provider, collection_id, page) DO UPDATE SET items = excluded.items, omitted = excluded.omitted,
                total_count = excluded.total_count, page_size = excluded.page_size, is_last = excluded.is_last, saved_at = excluded.saved_at;
            """);
        command.Parameters.AddWithValue("$provider", _provider.ToString());
        command.Parameters.AddWithValue("$collection", collection);
        command.Parameters.AddWithValue("$page", page.Query.Page);
        command.Parameters.AddWithValue("$items", JsonSerializer.Serialize(page.Items.ToArray(), CatalogCacheJson.Default.CatalogItemArray));
        command.Parameters.AddWithValue("$omitted", page.Omitted);
        command.Parameters.AddWithValue("$total", page.TotalCount);
        command.Parameters.AddWithValue("$size", page.PageSize);
        command.Parameters.AddWithValue("$isLast", page.IsLastPage ? 1 : 0);
        command.Parameters.AddWithValue("$savedAt", savedAt);
        command.ExecuteNonQuery();
    }

    private void AgeProfile(WriteTransaction batch, ProviderItemId item)
    {
        using var command = SqliteWriteQueue.Command(batch, """
            UPDATE provider_release SET saved_at = min(saved_at, $at) WHERE provider = $provider AND section = $section AND item_id = $id;
            """);
        command.Parameters.AddWithValue("$at", (_time.GetUtcNow() - ProfileFresh).ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$provider", item.Provider.ToString());
        command.Parameters.AddWithValue("$section", item.Section.ToString());
        command.Parameters.AddWithValue("$id", item.Id);
        command.ExecuteNonQuery();
    }

    private static void StoreProfile(WriteTransaction batch, ModProfile profile)
    {
        var savedAt = profile.Freshness.SavedAt.ToUnixTimeMilliseconds();
        StoreItem(batch, profile.Item, savedAt, savedAt, null);
        using var command = SqliteWriteQueue.Command(batch, """
            INSERT INTO provider_release (provider, section, item_id, offer_hash, profile, saved_at)
            VALUES ($provider, $section, $id, $offer, $profile, $savedAt)
            ON CONFLICT (provider, section, item_id) DO UPDATE SET offer_hash = excluded.offer_hash, profile = excluded.profile,
                saved_at = excluded.saved_at;
            """);
        command.Parameters.AddWithValue("$provider", profile.Item.Id.Provider.ToString());
        command.Parameters.AddWithValue("$section", profile.Item.Id.Section.ToString());
        command.Parameters.AddWithValue("$id", profile.Item.Id.Id);
        command.Parameters.AddWithValue("$offer", profile.Release.OfferHash);
        command.Parameters.AddWithValue("$profile", JsonSerializer.Serialize(profile, CatalogCacheJson.Default.ModProfile));
        command.Parameters.AddWithValue("$savedAt", savedAt);
        command.ExecuteNonQuery();
    }

    private static void StoreItem(WriteTransaction batch, CatalogItem item, long seenAt, long requestedAt, long? run)
    {
        using (var command = SqliteWriteQueue.Command(batch, """
            INSERT INTO provider_item (provider, section, item_id, summary, name, author, category_id, root_id, added_at, modified_at,
                likes, rating, seen_at, requested_at, sync_run)
            VALUES ($provider, $section, $id, $summary, $name, $author, $category, $root, $added, $modified, $likes, $rating, $seenAt,
                $requestedAt, $run)
            ON CONFLICT (provider, section, item_id) DO UPDATE SET summary = excluded.summary, name = excluded.name,
                author = excluded.author, category_id = excluded.category_id, root_id = excluded.root_id, added_at = excluded.added_at,
                modified_at = excluded.modified_at, likes = excluded.likes, rating = excluded.rating, requested_at = excluded.requested_at,
                availability = CASE WHEN excluded.requested_at >= coalesce(provider_item.availability_since, 0) THEN 'Available'
                    ELSE provider_item.availability END,
                availability_since = CASE WHEN excluded.requested_at >= coalesce(provider_item.availability_since, 0) THEN NULL
                    ELSE provider_item.availability_since END
            WHERE excluded.requested_at >= provider_item.requested_at;
            """))
        {
            command.Parameters.AddWithValue("$provider", item.Id.Provider.ToString());
            command.Parameters.AddWithValue("$section", item.Id.Section.ToString());
            command.Parameters.AddWithValue("$id", item.Id.Id);
            command.Parameters.AddWithValue("$summary", JsonSerializer.Serialize(item, CatalogCacheJson.Default.CatalogItem));
            command.Parameters.AddWithValue("$name", item.Name);
            command.Parameters.AddWithValue("$author", (object?)item.Author ?? DBNull.Value);
            command.Parameters.AddWithValue("$category", (object?)item.Category?.Id ?? DBNull.Value);
            command.Parameters.AddWithValue("$root", (object?)item.Root?.Id ?? DBNull.Value);
            command.Parameters.AddWithValue("$added", (object?)item.Added?.ToUnixTimeSeconds() ?? DBNull.Value);
            command.Parameters.AddWithValue("$modified", (object?)item.Updated?.ToUnixTimeSeconds() ?? DBNull.Value);
            command.Parameters.AddWithValue("$likes", (object?)item.Metrics.Likes ?? DBNull.Value);
            command.Parameters.AddWithValue("$rating", item.Rating.ToString());
            command.Parameters.AddWithValue("$seenAt", seenAt);
            command.Parameters.AddWithValue("$requestedAt", requestedAt);
            command.Parameters.AddWithValue("$run", (object?)run ?? DBNull.Value);
            command.ExecuteNonQuery();
        }

        using var seen = SqliteWriteQueue.Command(batch, """
            UPDATE provider_item SET seen_at = max(seen_at, $seenAt), sync_run = coalesce($run, sync_run)
            WHERE provider = $provider AND section = $section AND item_id = $id;
            """);
        seen.Parameters.AddWithValue("$provider", item.Id.Provider.ToString());
        seen.Parameters.AddWithValue("$section", item.Id.Section.ToString());
        seen.Parameters.AddWithValue("$id", item.Id.Id);
        seen.Parameters.AddWithValue("$seenAt", seenAt);
        seen.Parameters.AddWithValue("$run", (object?)run ?? DBNull.Value);
        seen.ExecuteNonQuery();
    }

    private void MarkAvailability(WriteTransaction batch, CatalogSection section, IReadOnlyList<ProviderItemStatus> statuses, DateTimeOffset at)
    {
        using var command = SqliteWriteQueue.Command(batch, """
            UPDATE provider_item SET availability = $state,
                availability_since = CASE WHEN $state = 'Available' THEN NULL WHEN availability = $state THEN availability_since ELSE $at END
            WHERE provider = $provider AND section = $section AND item_id = $id;
            """);
        command.Parameters.AddWithValue("$provider", _provider.ToString());
        command.Parameters.AddWithValue("$section", section.ToString());
        command.Parameters.AddWithValue("$at", at.ToUnixTimeMilliseconds());
        var state = command.Parameters.Add("$state", SqliteType.Text);
        var id = command.Parameters.Add("$id", SqliteType.Integer);
        foreach (var status in statuses)
        {
            state.Value = status.State.ToString();
            id.Value = status.Id;
            command.ExecuteNonQuery();
        }
    }

    private void StoreState(WriteTransaction batch, CatalogSyncState state)
    {
        using var command = SqliteWriteQueue.Command(batch, """
            INSERT INTO sync_state (provider, section, state) VALUES ($provider, $section, $state)
            ON CONFLICT (provider, section) DO UPDATE SET state = excluded.state;
            """);
        command.Parameters.AddWithValue("$provider", _provider.ToString());
        command.Parameters.AddWithValue("$section", state.Section.ToString());
        command.Parameters.AddWithValue("$state", JsonSerializer.Serialize(state, CatalogCacheJson.Default.CatalogSyncState));
        command.ExecuteNonQuery();
    }

    private CatalogSyncState ReadState(SqliteConnection connection, CatalogSection section)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT state FROM sync_state WHERE provider = $provider AND section = $section;";
        command.Parameters.AddWithValue("$provider", _provider.ToString());
        command.Parameters.AddWithValue("$section", section.ToString());
        return command.ExecuteScalar() is string json && Deserialize(json, CatalogCacheJson.Default.CatalogSyncState) is { } state && state.Section == section
            ? state
            : new CatalogSyncState(section);
    }

    private async Task<CatalogPage> FetchAsync(string key, CatalogQuery query, CancellationToken cancellationToken)
    {
        var page = await _inner.SearchAsync(query, cancellationToken);
        return await TrySaveAsync(batch => StorePage(batch, key, page), cancellationToken)
            ? page
            : page with { Freshness = page.Freshness with { NotSaved = true } };
    }

    private async Task<bool> TrySaveAsync(Action<WriteTransaction> writes, CancellationToken cancellationToken)
    {
        try
        {
            await WriteAsync(writes, changesItems: true, cancellationToken);
            return true;
        }
        catch (CatalogStorageException exception)
        {
            NotSavedLog(_logger, exception.InnerException ?? exception);
            return false;
        }
    }

    private async Task WriteAsync(Action<WriteTransaction> writes, bool changesItems, CancellationToken cancellationToken)
    {
        try
        {
            await _writes.ExecuteAsync(writes, cancellationToken);
        }
        catch (SqliteException exception)
        {
            throw new CatalogStorageException("No se pudo escribir en catalog.db: " + exception.Message, exception);
        }

        if (changesItems)
        {
            Interlocked.Increment(ref _version);
        }
    }

    private static async Task<T> Read<T>(Func<T> read, CancellationToken cancellationToken)
    {
        try
        {
            return await Task.Run(read, cancellationToken);
        }
        catch (SqliteException exception)
        {
            throw new CatalogStorageException("No se pudo leer catalog.db: " + exception.Message, exception);
        }
    }

    private static T? Deserialize<T>(string json, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
    {
        try
        {
            return JsonSerializer.Deserialize(json, type);
        }
        catch (JsonException)
        {
            return default;
        }
        catch (ArgumentException)
        {
            return default;
        }
    }

    private static T? Deserialize<T>(byte[] utf8, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
    {
        try
        {
            return JsonSerializer.Deserialize(utf8, type);
        }
        catch (JsonException)
        {
            return default;
        }
        catch (ArgumentException)
        {
            return default;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo leer la caché del catálogo en {Path}")]
    private static partial void UnreadableLog(ILogger logger, Exception exception, string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "La caché del catálogo en {Path} se crea de nuevo")]
    private static partial void RecreatedLog(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo guardar en la caché del catálogo; lo recibido se muestra igual")]
    private static partial void NotSavedLog(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo leer la ficha guardada; la descarga sigue con lo que dice el proveedor")]
    private static partial void NotReadLog(ILogger logger, Exception exception);
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true, MaxDepth = 16)]
[JsonSerializable(typeof(CatalogItem))]
[JsonSerializable(typeof(CatalogItem[]))]
[JsonSerializable(typeof(ModProfile))]
[JsonSerializable(typeof(long[]))]
[JsonSerializable(typeof(CatalogSyncState))]
internal sealed partial class CatalogCacheJson : JsonSerializerContext;
