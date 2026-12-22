using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using FrogLock.Core.Catalog;
using FrogLock.Infrastructure.Http;
using Microsoft.Extensions.Logging;

namespace FrogLock.Infrastructure.Catalog.GameBanana;

internal sealed partial class GameBananaClient(BoundedHttpClient http, TimeProvider time, ILogger<GameBananaClient> logger)
    : ICatalogProvider, IDisposable
{
    public const long DeadlockGameId = 20948;

    public static IReadOnlyList<string> Hosts { get; } = ["gamebanana.com", "images.gamebanana.com"];

    public static IReadOnlyList<string> DownloadHosts { get; } = ["gamebanana.com"];

    public static IReadOnlyList<string> FileHosts { get; } = ["gamebanana.com", "files.gamebanana.com", "filecache{n}.gamebanana.com"];

    public static Uri Api { get; } = new("https://gamebanana.com/apiv11/");

    private const int MinAuthorText = 3;

    private readonly SemaphoreSlim _queue = new(2, 2);

    private readonly SemaphoreSlim _background = new(1, 1);

    private readonly SharedRequests<byte[]> _shared = new();

    public async Task<CatalogPage> SearchAsync(CatalogQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Collection is not null)
        {
            return await CollectionAsync(query, RequestPriority.Interactive, cancellationToken);
        }

        var endpoint = query.Section + "/Index";
        var body = await GetAsync(IndexUri(query.Section, query.Sort, query.Page, query.PerPage, query.Text, query.RemoteCategory, query.Submitter), endpoint, cancellationToken);
        var discarded = new List<string>();
        var page = GameBananaMapping.Page(Parse(body, GameBananaJsonContext.Default.GbIndex, endpoint), query, time.GetUtcNow(), discarded);
        LogDiscarded(discarded);
        return page;
    }

    public async Task<IReadOnlyList<AuthorMatch>> FindAuthorsAsync(string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        var words = ProviderText.Line(name, CatalogQuery.MaxTextLength);
        if (words.Length < MinAuthorText)
        {
            return [];
        }

        const string Endpoint = "Util/Search/Results";
        var body = await GetAsync(new Uri(Api, $"{Endpoint}?_sSearchString={Uri.EscapeDataString(words)}&_sModelName=Member&_nPage=1"), Endpoint, cancellationToken);
        return GameBananaMapping.Authors(Parse(body, GameBananaJsonContext.Default.GbIndex, Endpoint));
    }

    public Task<CatalogPage> PreviewCollectionAsync(ProviderItemId collection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ThrowIfNotGameBanana(collection);
        return CollectionAsync(new CatalogQuery(collection.Section, "", CatalogSort.Newest, 1, collection: collection.Id), RequestPriority.Media, cancellationToken);
    }

    private async Task<CatalogPage> CollectionAsync(CatalogQuery query, RequestPriority priority, CancellationToken cancellationToken)
    {
        var endpoint = string.Create(CultureInfo.InvariantCulture, $"Collection/{query.Collection}/Items");
        var body = await GetAsync(new Uri(Api, string.Create(CultureInfo.InvariantCulture, $"{endpoint}?_nPage={query.Page}")), endpoint, cancellationToken, priority);
        var discarded = new List<string>();
        var page = GameBananaMapping.CollectionPage(Parse(body, GameBananaJsonContext.Default.GbIndex, endpoint), query, time.GetUtcNow(), discarded);
        LogDiscarded(discarded);
        return page;
    }

    public const int ReleasesPerRequest = 25;

    public async Task<IReadOnlyDictionary<long, ModRelease>> GetReleasesAsync(CatalogSection section, IReadOnlyList<long> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var found = new Dictionary<long, ModRelease>();
        foreach (var batch in ids.Distinct().Chunk(ReleasesPerRequest))
        {
            var endpoint = section + "/Multi";
            var query = "?_csvRowIds=" + string.Join(',', batch.Select(id => id.ToString(CultureInfo.InvariantCulture)))
                + "&_csvProperties=_idRow,_sVersion,_aFiles";
            Dictionary<long, ModRelease> releases;
            try
            {
                var body = await GetAsync(new Uri(Api, endpoint + query), endpoint, cancellationToken);
                releases = GameBananaMapping.Releases(ParseList(body, GameBananaJsonContext.Default.ListGbRelease, endpoint), section, endpoint);
            }
            catch (CatalogUnavailableException exception) when (exception.Failure.Kind == CatalogFailureKind.InvalidResponse)
            {
                releases = new Dictionary<long, ModRelease>();
            }

            foreach (var id in batch)
            {
                if (releases.TryGetValue(id, out var release))
                {
                    found[id] = release;
                    continue;
                }

                try
                {
                    found[id] = (await GetProfileAsync(new ProviderItemId(CatalogProvider.GameBanana, section, id), cancellationToken)).Release;
                }
                catch (CatalogUnavailableException)
                {
                }
            }
        }

        return found;
    }

    public Task<ModProfile> GetProfileAsync(ProviderItemId item, CancellationToken cancellationToken) =>
        ProfileAsync(item, RequestPriority.Interactive, cancellationToken);

    public Task<ModProfile> PreviewProfileAsync(ProviderItemId item, CancellationToken cancellationToken) =>
        ProfileAsync(item, RequestPriority.Background, cancellationToken);

    private async Task<ModProfile> ProfileAsync(ProviderItemId item, RequestPriority priority, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        ThrowIfNotGameBanana(item);
        var endpoint = string.Create(CultureInfo.InvariantCulture, $"{item.Section}/{item.Id}/ProfilePage");
        var body = await GetAsync(new Uri(Api, endpoint), endpoint, cancellationToken, priority);
        return GameBananaMapping.Profile(Parse(body, GameBananaJsonContext.Default.GbProfile, endpoint), item, time.GetUtcNow());
    }

    public async Task<IReadOnlyList<ModUpdate>> GetUpdatesAsync(ProviderItemId item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        ThrowIfNotGameBanana(item);
        var endpoint = string.Create(CultureInfo.InvariantCulture, $"{item.Section}/{item.Id}/Updates");
        var body = await GetAsync(new Uri(Api, endpoint + "?_nPage=1&_nPerpage=10"), endpoint, cancellationToken, RequestPriority.Media);
        return GameBananaMapping.Updates(Parse(body, GameBananaJsonContext.Default.GbUpdates, endpoint), endpoint, 10);
    }

    public async Task<ResolvedDownload> ResolveDownloadAsync(ProviderItemId item, ProviderFileId file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(file);
        ThrowIfNotGameBanana(item);
        if (file.Provider != CatalogProvider.GameBanana)
        {
            throw new NotSupportedException($"GameBanana no tiene el archivo {file} de {item}.");
        }

        var endpoint = string.Create(CultureInfo.InvariantCulture, $"{item.Section}/{item.Id}/DownloadPage");
        var body = await GetAsync(new Uri(Api, endpoint), endpoint, cancellationToken);
        return GameBananaMapping.Download(Parse(body, GameBananaJsonContext.Default.GbDownloadPage, endpoint), item, file, DownloadHosts);
    }

    public async Task<ProviderListing> ListAsync(CatalogSection section, CatalogSort sort, int page, int perPage, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(perPage, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(perPage, ProviderListing.MaxPerPage);
        var endpoint = section + "/Index";
        var requestedAt = time.GetUtcNow();
        var body = await GetAsync(IndexUri(section, sort, page, perPage, "", null), endpoint, cancellationToken, RequestPriority.Background);
        var discarded = new List<string>();
        var listing = GameBananaMapping.Listing(Parse(body, GameBananaJsonContext.Default.GbIndex, endpoint), section, page, perPage, requestedAt, discarded);
        LogDiscarded(discarded);
        return listing;
    }

    public async Task<IReadOnlyList<ProviderCategory>> GetCategoriesAsync(CatalogSection section, long? parent, CancellationToken cancellationToken)
    {
        if (section == CatalogSection.Collection)
        {
            return [];
        }

        var endpoint = section + "/Categories";
        var query = parent is { } id
            ? string.Create(CultureInfo.InvariantCulture, $"?_idCategoryRow={id}&_sSort=a_to_z")
            : string.Create(CultureInfo.InvariantCulture, $"?_idGameRow={DeadlockGameId}&_sSort=a_to_z");
        var body = await GetAsync(new Uri(Api, endpoint + query), endpoint, cancellationToken, RequestPriority.Background);
        return GameBananaMapping.Categories(ParseList(body, GameBananaJsonContext.Default.ListGbCategoryRow, endpoint), parent);
    }

    public async Task<IReadOnlyList<ProviderItemStatus>> ProbeAsync(CatalogSection section, IReadOnlyList<long> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return [];
        }

        var endpoint = section + "/Multi";
        var query = "?_csvRowIds=" + string.Join(',', ids.Select(id => id.ToString(CultureInfo.InvariantCulture)))
            + "&_csvProperties=_idRow,_bIsTrashed,_bIsWithheld,_bIsPrivate";
        var body = await GetAsync(new Uri(Api, endpoint + query), endpoint, cancellationToken, RequestPriority.Background);
        var asked = ids.ToHashSet();
        return [.. GameBananaMapping.Statuses(ParseList(body, GameBananaJsonContext.Default.ListGbStatus, endpoint)).Where(status => asked.Contains(status.Id))];
    }

    public async Task<IReadOnlyDictionary<long, CardFacts>> GetCardFactsAsync(CatalogSection section, IReadOnlyList<long> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0 || section == CatalogSection.Collection)
        {
            return new Dictionary<long, CardFacts>();
        }

        var endpoint = section + "/Multi";
        var query = "?_csvRowIds=" + string.Join(',', ids.Select(id => id.ToString(CultureInfo.InvariantCulture)))
            + "&_csvProperties=_idRow,_nDownloadCount,_nLikeCount,_nViewCount,_aCategory,_aSuperCategory,_aRootCategory";
        var body = await GetAsync(new Uri(Api, endpoint + query), endpoint, cancellationToken, RequestPriority.Media).ConfigureAwait(false);
        var asked = ids.ToHashSet();
        return GameBananaMapping.CardFacts(ParseList(body, GameBananaJsonContext.Default.ListGbCardFacts, endpoint))
            .Where(pair => asked.Contains(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value);
    }

    public void Dispose()
    {
        _queue.Dispose();
        _background.Dispose();
    }

    internal static Uri IndexUri(CatalogSection section, CatalogSort sort, int page, int perPage, string text, long? category, long? submitter = null)
    {
        var url = new StringBuilder(section + "/Index?");
        url.Append(CultureInfo.InvariantCulture, $"_nPage={page}&_nPerpage={perPage}");
        url.Append(CultureInfo.InvariantCulture, $"&{Filter("Generic_Game")}={DeadlockGameId}");
        url.Append("&_sSort=").Append(sort switch
        {
            CatalogSort.Newest or CatalogSort.Relevance or CatalogSort.Trending => "Generic_Newest",
            CatalogSort.Updated => "Generic_LatestModified",
            CatalogSort.MostDownloaded => "Generic_MostDownloaded",
            CatalogSort.MostLiked => "Generic_MostLiked",
            _ => throw new ArgumentOutOfRangeException(nameof(sort), sort, "Orden sin correspondencia en GameBanana."),
        });
        var words = ProviderText.Line(text.Replace(',', ' '), CatalogQuery.MaxTextLength);
        if (words.Length > 0)
        {
            url.Append('&').Append(Filter("Generic_Name")).Append("=contains,").Append(Uri.EscapeDataString(words));
        }

        if (category is { } id)
        {
            url.Append(CultureInfo.InvariantCulture, $"&{Filter("Generic_Category")}={id}");
        }

        if (submitter is { } author)
        {
            url.Append(CultureInfo.InvariantCulture, $"&{Filter("Generic_Submitter")}={author}");
        }

        return new Uri(Api, url.ToString());

        static string Filter(string name) => "_aFilters%5B" + name + "%5D";
    }

    private static void ThrowIfNotGameBanana(ProviderItemId item)
    {
        if (item.Provider != CatalogProvider.GameBanana)
        {
            throw new NotSupportedException($"GameBanana no tiene {item}.");
        }
    }

    private void LogDiscarded(List<string> discarded)
    {
        foreach (var diagnostic in discarded)
        {
            DiscardedLog(logger, diagnostic);
        }
    }

    private async Task<byte[]> GetAsync(Uri uri, string endpoint, CancellationToken cancellationToken, RequestPriority priority = RequestPriority.Interactive)
    {
        try
        {
            return priority == RequestPriority.Background
                ? await _shared.GetAsync("Background " + uri.AbsoluteUri, async shared =>
                {
                    await _background.WaitAsync(shared);
                    try
                    {
                        return await QueuedAsync(uri, priority, shared);
                    }
                    finally
                    {
                        _background.Release();
                    }
                }, cancellationToken)
                : await _shared.GetAsync(uri.AbsoluteUri, shared => QueuedAsync(uri, priority, shared), cancellationToken);
        }
        catch (HttpFailureException exception)
        {
            var failure = IsBlock(exception)
                ? new CatalogFailure(CatalogFailureKind.Limited,
                    $"{endpoint}: {exception.Host} rechazó la petición sin una respuesta de su API ({(int?)exception.StatusCode}, {exception.MediaType ?? "sin tipo"}).",
                    http.Pause(exception.Host))
                : Failure(exception, endpoint);
            ProviderFailedLog(logger, exception, endpoint, failure.Kind);
            throw new CatalogUnavailableException(failure, exception);
        }
    }

    private async Task<byte[]> QueuedAsync(Uri uri, RequestPriority priority, CancellationToken cancellationToken)
    {
        await _queue.WaitAsync(cancellationToken);
        try
        {
            return await http.GetBytesAsync(uri, cancellationToken, priority);
        }
        finally
        {
            _queue.Release();
        }
    }

    private static bool IsBlock(HttpFailureException exception) =>
        exception is { Failure: HttpFailure.Status, StatusCode: System.Net.HttpStatusCode.Forbidden }
        && exception.MediaType is not ("application/json" or "text/json") && exception.MediaType?.EndsWith("+json", StringComparison.Ordinal) is not true;

    private static T Parse<T>(byte[] body, JsonTypeInfo<T> type, string endpoint)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize(body, type) ?? throw GameBananaMapping.Invalid(endpoint, "el cuerpo es null");
        }
        catch (JsonException exception)
        {
            throw GameBananaMapping.Invalid(endpoint, "JSON no válido: " + exception.Message, exception);
        }
    }

    private static List<T> ParseList<T>(byte[] body, JsonTypeInfo<List<T>> type, string endpoint)
    {
        var first = body.AsSpan().TrimStart(" \t\r\n"u8);
        if (first.Length > 0 && first[0] == (byte)'{')
        {
            GameBananaMapping.ThrowIfError(Parse(body, GameBananaJsonContext.Default.GbError, endpoint).ErrorCode ?? "sin código", endpoint);
        }

        return Parse(body, type, endpoint);
    }

    private static CatalogFailure Failure(HttpFailureException exception, string endpoint)
    {
        var detail = $"{endpoint}: {exception.Failure}. {exception.Message}";
        return exception.Failure switch
        {
            HttpFailure.Timeout or HttpFailure.Network or HttpFailure.Tls => new CatalogFailure(CatalogFailureKind.Offline, detail),
            HttpFailure.Deferred => new CatalogFailure(CatalogFailureKind.Limited, detail, exception.RetryAt),
            HttpFailure.Status when (int?)exception.StatusCode >= 500 => new CatalogFailure(CatalogFailureKind.Offline, detail),
            HttpFailure.Status when exception.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.NotFound
                or System.Net.HttpStatusCode.Gone => new CatalogFailure(CatalogFailureKind.NotFound, detail),
            _ => new CatalogFailure(CatalogFailureKind.InvalidResponse, detail),
        };
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "GameBanana: registro descartado, {Diagnostic}")]
    private static partial void DiscardedLog(ILogger logger, string diagnostic);

    [LoggerMessage(Level = LogLevel.Warning, Message = "GameBanana {Endpoint} falló: {Kind}")]
    private static partial void ProviderFailedLog(ILogger logger, Exception exception, string endpoint, CatalogFailureKind kind);
}
