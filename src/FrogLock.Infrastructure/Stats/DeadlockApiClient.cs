using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json;
using FrogLock.Core.Stats;
using FrogLock.Infrastructure.Http;
using Microsoft.Extensions.Logging;

namespace FrogLock.Infrastructure.Stats;

internal sealed partial class DeadlockApiClient(BoundedHttpClient http, TimeProvider time, ILogger<DeadlockApiClient> logger) : IStatsProvider
{
    public static IReadOnlyList<string> Hosts { get; } = ["api.deadlock-api.com"];

    public const int SmallBody = 2 << 20;

    public const int HistoryBody = 16 << 20;

    public const int MatchBody = 8 << 20;

    public const int AssetsBody = 4 << 20;

    public static readonly TimeSpan AssetsFor = TimeSpan.FromHours(12);

    public static readonly TimeSpan PopulationFor = TimeSpan.FromHours(1);

    public static readonly TimeSpan RestFor = TimeSpan.FromMinutes(5);

    public const int ProfilesPerRequest = 100;

    private static readonly Uri _base = new("https://api.deadlock-api.com/");

    private readonly SharedRequests<object> _shared = new();
    private readonly ConcurrentDictionary<string, (DateTimeOffset Until, object Value)> _cache = new(StringComparer.Ordinal);

    public static HttpLimits Limits { get; } = HttpLimits.Default with
    {
        Headers = TimeSpan.FromSeconds(50),
        Total = TimeSpan.FromSeconds(120),
    };

    public static RequestBudget Budget(TimeProvider time) => new(8, TimeSpan.FromMilliseconds(250), time);

    public async Task<StatsAssets> AssetsAsync(CancellationToken cancellationToken)
    {
        var heroes = CastAsync(cancellationToken);
        var items = GetAsync("v1/assets/items/by-type/upgrade", AssetsBody, AssetsFor, DeadlockApiJson.Items, cancellationToken);
        var ranks = GetAsync("v1/assets/ranks", SmallBody, AssetsFor, DeadlockApiJson.Ranks, cancellationToken);
        return new StatsAssets(await heroes.ConfigureAwait(false), await items.ConfigureAwait(false), await ranks.ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<HeroInfo>> RosterAsync(CancellationToken cancellationToken) =>
        [.. (await CastAsync(cancellationToken).ConfigureAwait(false)).Values];

    private Task<IReadOnlyDictionary<int, HeroInfo>> CastAsync(CancellationToken cancellationToken) =>
        GetAsync("v1/assets/heroes?only_active=true", AssetsBody, AssetsFor, DeadlockApiJson.Heroes, cancellationToken);

    public async Task<IReadOnlyList<PlayerCard>> ProfilesAsync(IReadOnlyCollection<SteamAccountId> accounts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        var chunks = accounts.Distinct().OrderBy(account => account.Value).Chunk(ProfilesPerRequest)
            .Select(chunk => GetAsync("v1/players/steam?account_ids=" + string.Join(',', chunk.Select(account => account.ToString())), SmallBody, RestFor,
                DeadlockApiJson.Profiles, cancellationToken))
            .ToList();
        var cards = new List<PlayerCard>();
        foreach (var chunk in chunks)
        {
            cards.AddRange(await chunk.ConfigureAwait(false));
        }

        return cards;
    }

    public Task<IReadOnlyList<PlayerCard>> SearchAsync(string name, CancellationToken cancellationToken) =>
        GetAsync("v1/players/steam-search?search_query=" + Uri.EscapeDataString(name ?? "") + "&limit=10&min_matches_played_last_30d=0", SmallBody, RestFor, DeadlockApiJson.Profiles,
            cancellationToken);

    public Task<IReadOnlyList<MatchRecord>> MatchHistoryAsync(SteamAccountId account, CancellationToken cancellationToken) =>
        GetAsync($"v1/players/{account}/match-history", HistoryBody, RestFor, DeadlockApiJson.History, cancellationToken);

    public Task<IReadOnlyDictionary<StatsMetric, MetricSpread>> MetricsAsync(SteamAccountId? account, StatsWindow window, int? heroId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(window);
        var query = Query(window, ("account_ids", account?.ToString()), ("hero_ids", heroId?.ToString(CultureInfo.InvariantCulture)));
        return GetAsync("v1/analytics/player-stats/metrics" + query, SmallBody, account is null ? PopulationFor : RestFor, DeadlockApiJson.Metrics,
            cancellationToken);
    }

    public Task<IReadOnlyList<HeroRecord>> HeroesAsync(SteamAccountId account, StatsWindow window, CancellationToken cancellationToken) =>
        GetAsync("v1/players/hero-stats" + Query(window, ("account_ids", account.ToString())), SmallBody, RestFor, DeadlockApiJson.HeroStats, cancellationToken);

    public Task<IReadOnlyList<PeerRecord>> MatesAsync(SteamAccountId account, StatsWindow window, bool partyOnly, CancellationToken cancellationToken) =>
        GetAsync($"v1/players/{account}/mate-stats" + Query(window, ("same_party", partyOnly ? "true" : null)), SmallBody, RestFor,
            root => DeadlockApiJson.Peers(root, "mate_id"), cancellationToken);

    public Task<IReadOnlyList<PeerRecord>> EnemiesAsync(SteamAccountId account, StatsWindow window, CancellationToken cancellationToken) =>
        GetAsync($"v1/players/{account}/enemy-stats" + Query(window), SmallBody, RestFor, root => DeadlockApiJson.Peers(root, "enemy_id"), cancellationToken);

    public async Task<PlayerRank?> RankAsync(SteamAccountId account, CancellationToken cancellationToken)
    {
        try
        {
            return await GetAsync<PlayerRank?>($"v1/players/{account}/rank", SmallBody, RestFor, DeadlockApiJson.Rank, cancellationToken, emptyIsNull: true)
                .ConfigureAwait(false);
        }
        catch (StatsUnavailableException failure) when (failure.Reason == StatsUnavailableReason.NotFound)
        {
            return null;
        }
    }

    public Task<IReadOnlyList<RankShare>> RankDistributionAsync(StatsWindow window, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(window);
        var query = window.From is { } from ? "?min_unix_timestamp=" + from.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture) : "";
        return GetAsync("v1/players/rank/distribution" + query, SmallBody, PopulationFor, DeadlockApiJson.RankShares, cancellationToken);
    }

    public Task<IReadOnlyList<ItemUsage>> ItemsAsync(SteamAccountId account, int heroId, StatsWindow window, CancellationToken cancellationToken) =>
        GetAsync("v1/analytics/item-stats" + Query(window, ("account_id", account.ToString()), ("hero_ids", heroId.ToString(CultureInfo.InvariantCulture)), ("min_matches", "1")),
            SmallBody, RestFor, DeadlockApiJson.ItemUsages, cancellationToken);

    public Task<IReadOnlyList<HeroMatchup>> MatchupsAsync(SteamAccountId account, int heroId, StatsWindow window, CancellationToken cancellationToken) =>
        GetAsync("v1/analytics/hero-counter-stats" + Query(window, ("account_id", account.ToString()), ("min_matches", "1"), ("same_lane_filter", "false")), SmallBody, RestFor,
            root => DeadlockApiJson.Matchups(root, heroId), cancellationToken, cacheKeySuffix: "#hero=" + heroId.ToString(CultureInfo.InvariantCulture));

    public Task<MatchDetail> MatchAsync(long matchId, CancellationToken cancellationToken) =>
        GetAsync($"v1/matches/{matchId.ToString(CultureInfo.InvariantCulture)}/metadata?disable_steam=true", MatchBody, RestFor, DeadlockApiJson.Match,
            cancellationToken);

    public Task<TeamNames?> TeamNamesAsync(CancellationToken cancellationToken) =>
        GetAsync("v1/assets/generic-data", SmallBody, AssetsFor, DeadlockApiJson.TeamNames, cancellationToken);

    public Task<IReadOnlyList<AbilityInfo>> AbilitiesAsync(HeroInfo hero, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(hero);
        return GetAsync($"v1/assets/items/by-hero-id/{hero.Id.ToString(CultureInfo.InvariantCulture)}", SmallBody, AssetsFor,
            root => DeadlockApiJson.Abilities(root, hero.Abilities), cancellationToken);
    }

    public void Forget()
    {
        foreach (var key in _cache.Keys.Where(key => !key.StartsWith(new Uri(_base, "v1/assets/").AbsoluteUri, StringComparison.Ordinal) && !IsPopulation(key)))
        {
            _cache.TryRemove(key, out _);
        }
    }

    private static bool IsPopulation(string key) =>
        (key.Contains("/v1/analytics/player-stats/metrics", StringComparison.Ordinal) && !key.Contains("account_ids=", StringComparison.Ordinal))
        || key.Contains("/v1/players/rank/distribution", StringComparison.Ordinal);

    internal static string Query(StatsWindow window, params (string Key, string? Value)[] extra)
    {
        ArgumentNullException.ThrowIfNull(window);
        var parts = new List<string>();
        foreach (var (key, value) in extra)
        {
            if (value is not null)
            {
                parts.Add(key + "=" + Uri.EscapeDataString(value));
            }
        }

        parts.Add("min_unix_timestamp=" + (window.From?.ToUnixTimeSeconds() ?? 0).ToString(CultureInfo.InvariantCulture));

        if (window.Modes switch { StatsModes.Ranked => "ranked", StatsModes.Normal => "unranked", _ => null } is { } mode)
        {
            parts.Add("match_mode=" + mode);
        }

        return parts.Count == 0 ? "" : "?" + string.Join('&', parts);
    }

    private async Task<T> GetAsync<T>(string pathAndQuery, int maxBodyBytes, TimeSpan keep, Func<JsonElement, T> map, CancellationToken cancellationToken,
        bool emptyIsNull = false, string cacheKeySuffix = "")
    {
        var uri = new Uri(_base, pathAndQuery);
        var key = uri.AbsoluteUri + cacheKeySuffix;
        if (_cache.TryGetValue(key, out var cached) && cached.Until > time.GetUtcNow())
        {
            return (T)cached.Value;
        }

        try
        {
            var value = (T)(await _shared.GetAsync(key, async shared =>
            {
                var body = await http.GetBytesAsync(uri, shared, RequestPriority.Interactive, maxBodyBytes).ConfigureAwait(false);
                if (emptyIsNull && body.Length == 0)
                {
                    return default(T)!;
                }

                using var document = DeadlockApiJson.Parse(body);
                return map(document.RootElement)!;
            }, cancellationToken).ConfigureAwait(false));
            _cache[key] = (time.GetUtcNow() + keep, value!);
            return value;
        }
        catch (HttpFailureException failure)
        {
            FailedLog(logger, failure, uri.AbsolutePath, failure.Failure, (int?)failure.StatusCode);
            throw Unavailable(failure);
        }
        catch (StatsShapeException shape)
        {
            FailedLog(logger, shape, uri.AbsolutePath, HttpFailure.Refused, null);
            throw new StatsUnavailableException(StatsUnavailableReason.Rejected, $"deadlock-api.com mandó una respuesta que no se acepta: {shape.Message}", shape);
        }
    }

    internal static StatsUnavailableException Unavailable(HttpFailureException failure)
    {
        var reason = failure switch
        {
            { Failure: HttpFailure.Status, StatusCode: HttpStatusCode.NotFound } => StatsUnavailableReason.NotFound,
            { Failure: HttpFailure.Deferred } => StatsUnavailableReason.Busy,
            { Failure: HttpFailure.Status, StatusCode: HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable } => StatsUnavailableReason.Busy,
            { Failure: HttpFailure.Timeout or HttpFailure.Network } => StatsUnavailableReason.Offline,
            { Failure: HttpFailure.Status, StatusCode: HttpStatusCode.GatewayTimeout or HttpStatusCode.BadGateway or HttpStatusCode.RequestTimeout }
                => StatsUnavailableReason.Offline,
            _ => StatsUnavailableReason.Rejected,
        };
        return new StatsUnavailableException(reason, failure.Message, failure);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "deadlock-api.com no dio {Path}: {Failure} ({Status})")]
    private static partial void FailedLog(ILogger logger, Exception exception, string path, HttpFailure failure, int? status);
}
