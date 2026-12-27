namespace FrogLock.Core.Stats;

public interface IStatsProvider
{
    Task<StatsAssets> AssetsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<HeroInfo>> RosterAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<PlayerCard>> ProfilesAsync(IReadOnlyCollection<SteamAccountId> accounts, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlayerCard>> SearchAsync(string name, CancellationToken cancellationToken);

    Task<IReadOnlyList<MatchRecord>> MatchHistoryAsync(SteamAccountId account, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<StatsMetric, MetricSpread>> MetricsAsync(SteamAccountId? account, StatsWindow window, int? heroId, CancellationToken cancellationToken);

    Task<IReadOnlyList<HeroRecord>> HeroesAsync(SteamAccountId account, StatsWindow window, CancellationToken cancellationToken);

    Task<IReadOnlyList<PeerRecord>> MatesAsync(SteamAccountId account, StatsWindow window, bool partyOnly, CancellationToken cancellationToken);

    Task<IReadOnlyList<PeerRecord>> EnemiesAsync(SteamAccountId account, StatsWindow window, CancellationToken cancellationToken);

    Task<PlayerRank?> RankAsync(SteamAccountId account, CancellationToken cancellationToken);

    Task<IReadOnlyList<RankShare>> RankDistributionAsync(StatsWindow window, CancellationToken cancellationToken);

    Task<IReadOnlyList<ItemUsage>> ItemsAsync(SteamAccountId account, int heroId, StatsWindow window, CancellationToken cancellationToken);

    Task<IReadOnlyList<HeroMatchup>> MatchupsAsync(SteamAccountId account, int heroId, StatsWindow window, CancellationToken cancellationToken);

    Task<MatchDetail> MatchAsync(long matchId, CancellationToken cancellationToken);

    Task<TeamNames?> TeamNamesAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<AbilityInfo>> AbilitiesAsync(HeroInfo hero, CancellationToken cancellationToken);

    void Forget();
}

public sealed record StatsWindow(DateTimeOffset? From, StatsModes Modes)
{
    public bool Includes(MatchRecord match)
    {
        ArgumentNullException.ThrowIfNull(match);
        return (From is null || match.Start >= From) && Modes switch
        {
            StatsModes.Ranked => match.Mode == MatchMode.Ranked,
            StatsModes.Normal => match.Mode == MatchMode.Normal,
            _ => match.Mode != MatchMode.Other,
        };
    }
}

public enum StatsModes
{
    All,
    Ranked,
    Normal,
}

public enum StatsPeriod
{
    Last7Days,
    Last30Days,
    Last90Days,
    AllTime,
}

public enum StatsUnavailableReason
{
    Withdrawn,

    Offline,

    Busy,

    NotFound,

    Rejected,
}

public sealed class StatsUnavailableException : Exception
{
    public StatsUnavailableException(StatsUnavailableReason reason, string message, Exception? inner = null)
        : base(message, inner) => Reason = reason;

    public StatsUnavailableException()
        : this(StatsUnavailableReason.Rejected, "Las estadísticas no están disponibles.")
    {
    }

    public StatsUnavailableException(string message)
        : this(StatsUnavailableReason.Rejected, message)
    {
    }

    public StatsUnavailableException(string message, Exception innerException)
        : this(StatsUnavailableReason.Rejected, message, innerException)
    {
    }

    public StatsUnavailableReason Reason { get; }
}
