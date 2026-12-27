using FrogLock.Core.Settings;

namespace FrogLock.Core.Stats;

public static class StatsWindows
{
    public static readonly TimeSpan PopulationSpan = TimeSpan.FromDays(3);

    public static StatsWindow Of(StatsPeriod period, StatsModes modes, DateTimeOffset now) => new(period switch
    {
        StatsPeriod.Last7Days => Hour(now).AddDays(-7),
        StatsPeriod.Last30Days => Hour(now).AddDays(-30),
        StatsPeriod.Last90Days => Hour(now).AddDays(-90),
        _ => null,
    }, modes);

    public static StatsWindow Population(DateTimeOffset now) => new(Hour(now) - PopulationSpan, StatsModes.All);

    public static StatsWindow RankShares(DateTimeOffset now) => new(Hour(now).AddDays(-7), StatsModes.Ranked);

    private static DateTimeOffset Hour(DateTimeOffset now) => now.AddTicks(-(now.UtcTicks % TimeSpan.TicksPerHour));
}

public sealed record NamedPeer(PeerRecord Peer, PlayerCard? Card);

public sealed record StatsOverview(
    PlayerCard Player,
    StatsAssets Assets,
    MatchHistory AllTime,
    MatchHistory Period,
    StatsWindow Window,
    IReadOnlyDictionary<StatsMetric, MetricSpread>? PeriodMetrics,
    IReadOnlyList<HeroRecord>? Heroes,
    IReadOnlyList<NamedPeer>? Mates,
    PlayerRank? Rank,
    bool RankKnown,
    IReadOnlyList<RankShare>? RankShares);

public sealed class ReadStatsOverview(IStatsProvider provider, CurrentSettings settings, TimeProvider time)
{
    public const int MatesShown = 4;

    public async Task<StatsOverview> ExecuteAsync(SteamAccountId account, StatsPeriod period, StatsModes modes, CancellationToken cancellationToken,
        bool again = false)
    {
        StatsFlow.EnsureAllowed(settings);
        if (again)
        {
            provider.Forget();
        }

        var now = time.GetUtcNow();
        var window = StatsWindows.Of(period, modes, now);
        var assets = Optional(provider.AssetsAsync(cancellationToken));
        var profile = Optional(provider.ProfilesAsync([account], cancellationToken));
        var history = provider.MatchHistoryAsync(account, cancellationToken);
        var metrics = Optional(provider.MetricsAsync(account, window, null, cancellationToken));
        var heroes = Optional(provider.HeroesAsync(account, window, cancellationToken));
        var mates = Optional(provider.MatesAsync(account, window, partyOnly: false, cancellationToken));
        var rank = Optional(provider.RankAsync(account, cancellationToken));
        var shares = Optional(provider.RankDistributionAsync(StatsWindows.RankShares(now), cancellationToken));

        var all = new MatchHistory(await history.ConfigureAwait(false));
        await Task.WhenAll(assets, profile, metrics, heroes, mates, rank, shares).ConfigureAwait(false);

        var topMates = (mates.Result.Value ?? []).OrderByDescending(peer => peer.Matches).Take(MatesShown).ToList();
        var names = topMates.Count == 0 ? [] : (await Optional(provider.ProfilesAsync(topMates.Select(peer => peer.Account).ToList(), cancellationToken))
            .ConfigureAwait(false)).Value ?? [];
        var player = profile.Result.Value is [var first, ..] ? first : new PlayerCard(account, account.ToString(), null);
        return new StatsOverview(
            player,
            assets.Result.Value ?? StatsAssets.Empty,
            all,
            all.In(window),
            window,
            metrics.Result.Value,
            heroes.Result.Value,
            mates.Result.Value is null ? null : topMates.Select(peer => new NamedPeer(peer, names.FirstOrDefault(card => card.Account == peer.Account))).ToList(),
            rank.Result.Value,
            rank.Result.Ok,
            shares.Result.Value);
    }

    internal static async Task<Outcome<T>> Optional<T>(Task<T> request)
    {
        try
        {
            return new Outcome<T>(await request.ConfigureAwait(false), true);
        }
        catch (StatsUnavailableException)
        {
            return new Outcome<T>(default, false);
        }
    }

    internal readonly record struct Outcome<T>(T? Value, bool Ok);
}

public sealed class ReadPopulation(IStatsProvider provider, CurrentSettings settings, TimeProvider time)
{
    public Task<IReadOnlyDictionary<StatsMetric, MetricSpread>> ExecuteAsync(int? heroId, CancellationToken cancellationToken)
    {
        StatsFlow.EnsureAllowed(settings);
        return provider.MetricsAsync(null, StatsWindows.Population(time.GetUtcNow()), heroId, cancellationToken);
    }
}

public sealed record MatchView(MatchDetail Detail, StatsAssets Assets, IReadOnlyDictionary<SteamAccountId, PlayerCard> Names, TeamNames? Teams = null);

public sealed class ReadMatch(IStatsProvider provider, CurrentSettings settings)
{
    public async Task<MatchView> ExecuteAsync(long matchId, CancellationToken cancellationToken)
    {
        StatsFlow.EnsureAllowed(settings);
        var assets = ReadStatsOverview.Optional(provider.AssetsAsync(cancellationToken));
        var teams = ReadStatsOverview.Optional(provider.TeamNamesAsync(cancellationToken));
        var detail = await provider.MatchAsync(matchId, cancellationToken).ConfigureAwait(false);
        var accounts = detail.Players.Select(player => player.Account).OfType<SteamAccountId>().ToList();
        var names = accounts.Count == 0 ? null : (await ReadStatsOverview.Optional(provider.ProfilesAsync(accounts, cancellationToken)).ConfigureAwait(false)).Value;
        return new MatchView(detail, (await assets.ConfigureAwait(false)).Value ?? StatsAssets.Empty,
            (names ?? []).ToDictionary(card => card.Account), (await teams.ConfigureAwait(false)).Value);
    }
}

public sealed class ReadAbilities(IStatsProvider provider, CurrentSettings settings)
{
    public async Task<IReadOnlyList<AbilityInfo>> ExecuteAsync(HeroInfo hero, CancellationToken cancellationToken)
    {
        StatsFlow.EnsureAllowed(settings);
        return (await ReadStatsOverview.Optional(provider.AbilitiesAsync(hero, cancellationToken)).ConfigureAwait(false)).Value ?? [];
    }
}

public sealed record HeroDetail(
    int HeroId,
    IReadOnlyDictionary<StatsMetric, MetricSpread>? Mine,
    IReadOnlyDictionary<StatsMetric, MetricSpread>? Everyone,
    IReadOnlyList<ItemUsage>? Items,
    IReadOnlyList<HeroMatchup>? Matchups);

public sealed class ReadHeroDetail(IStatsProvider provider, CurrentSettings settings, TimeProvider time)
{
    public async Task<HeroDetail> ExecuteAsync(SteamAccountId account, int heroId, StatsPeriod period, StatsModes modes, CancellationToken cancellationToken)
    {
        StatsFlow.EnsureAllowed(settings);
        var now = time.GetUtcNow();
        var window = StatsWindows.Of(period, modes, now);
        var mine = ReadStatsOverview.Optional(provider.MetricsAsync(account, window, heroId, cancellationToken));
        var everyone = ReadStatsOverview.Optional(provider.MetricsAsync(null, StatsWindows.Population(now), heroId, cancellationToken));
        var items = ReadStatsOverview.Optional(provider.ItemsAsync(account, heroId, window, cancellationToken));
        var matchups = ReadStatsOverview.Optional(provider.MatchupsAsync(account, heroId, window, cancellationToken));
        await Task.WhenAll(mine, everyone, items, matchups).ConfigureAwait(false);
        return new HeroDetail(heroId, mine.Result.Value, everyone.Result.Value, items.Result.Value, matchups.Result.Value);
    }
}

public sealed record PeersView(IReadOnlyList<NamedPeer>? Mates, IReadOnlyList<NamedPeer>? Rivals, MatchHistory? InGroup, MatchHistory? Solo);

public sealed class ReadPeers(IStatsProvider provider, CurrentSettings settings, TimeProvider time)
{
    public const int Shown = 12;

    public async Task<PeersView> ExecuteAsync(SteamAccountId account, StatsPeriod period, StatsModes modes, CancellationToken cancellationToken)
    {
        StatsFlow.EnsureAllowed(settings);
        var window = StatsWindows.Of(period, modes, time.GetUtcNow());
        var history = ReadStatsOverview.Optional(provider.MatchHistoryAsync(account, cancellationToken));
        var mates = ReadStatsOverview.Optional(provider.MatesAsync(account, window, partyOnly: false, cancellationToken));
        var party = ReadStatsOverview.Optional(provider.MatesAsync(account, window, partyOnly: true, cancellationToken));
        var rivals = ReadStatsOverview.Optional(provider.EnemiesAsync(account, window, cancellationToken));
        await Task.WhenAll(history, mates, party, rivals).ConfigureAwait(false);

        var topMates = (mates.Result.Value ?? []).OrderByDescending(peer => peer.Matches).Take(Shown).ToList();
        var topRivals = (rivals.Result.Value ?? []).OrderByDescending(peer => peer.Matches).Take(Shown).ToList();
        var wanted = topMates.Concat(topRivals).Select(peer => peer.Account).Distinct().ToList();
        var names = wanted.Count == 0 ? [] : (await ReadStatsOverview.Optional(provider.ProfilesAsync(wanted, cancellationToken)).ConfigureAwait(false)).Value ?? [];
        NamedPeer Named(PeerRecord peer) => new(peer, names.FirstOrDefault(card => card.Account == peer.Account));

        MatchHistory? inGroup = null;
        MatchHistory? solo = null;
        if (history.Result.Value is { } matches && party.Result.Value is { } partyMates)
        {
            var grouped = partyMates.SelectMany(peer => peer.MatchIds).ToHashSet();
            var periodMatches = new MatchHistory(matches).In(window).Matches;
            inGroup = new MatchHistory(periodMatches.Where(match => grouped.Contains(match.MatchId)));
            solo = new MatchHistory(periodMatches.Where(match => !grouped.Contains(match.MatchId)));
        }

        return new PeersView(mates.Result.Value is null ? null : topMates.Select(Named).ToList(),
            rivals.Result.Value is null ? null : topRivals.Select(Named).ToList(), inGroup, solo);
    }
}
