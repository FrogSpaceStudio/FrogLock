namespace FrogLock.Core.Stats;

public sealed record PlayerCard(SteamAccountId Account, string Name, Uri? Avatar, int? MatchesLast30Days = null, Uri? LargeAvatar = null);

public sealed record HeroInfo(int Id, string Name, Uri? Head, Uri? Portrait, Uri? Backdrop)
{
    public IReadOnlyList<string> Abilities { get; init; } = [];
}

public sealed record AbilityInfo(long Id, string Name, Uri? Icon);

public sealed record TeamNames(string Amber, string Sapphire);

public sealed record ItemInfo(long Id, string Name, Uri? Image, int Tier);

public sealed record RankInfo(int Tier, string Name);

public sealed record StatsAssets(IReadOnlyDictionary<int, HeroInfo> Heroes, IReadOnlyDictionary<long, ItemInfo> Items, IReadOnlyList<RankInfo> Ranks)
{
    public static StatsAssets Empty { get; } = new(new Dictionary<int, HeroInfo>(), new Dictionary<long, ItemInfo>(), []);

    public HeroInfo HeroOrUnknown(int id) => Heroes.TryGetValue(id, out var hero) ? hero : new HeroInfo(id, "#" + id, null, null, null);
}

public enum MatchMode
{
    Normal,
    Ranked,

    Other,
}

public sealed record MatchRecord(long MatchId, int HeroId, DateTimeOffset Start, TimeSpan Duration, MatchMode Mode, bool Won, int Kills, int Deaths,
    int Assists, int Souls, int LastHits, int Denies, int HeroLevel)
{
    public double Kda => (Kills + Assists) / (double)Math.Max(1, Deaths);

    public double SoulsPerMinute => Duration.TotalMinutes > 0 ? Souls / Duration.TotalMinutes : 0;
}

public sealed record MetricSpread(double Average, double P10, double P25, double P50, double P75, double P90)
{
    public double PercentileOf(double value)
    {
        (double Percentile, double Value)[] points = [(10, P10), (25, P25), (50, P50), (75, P75), (90, P90)];
        if (value <= points[0].Value)
        {
            return points[0].Value <= 0 ? 1 : Math.Clamp(10 * value / points[0].Value, 1, 10);
        }

        for (var i = 1; i < points.Length; i++)
        {
            if (value <= points[i].Value)
            {
                var (lowP, lowV) = points[i - 1];
                var (highP, highV) = points[i];
                return highV <= lowV ? highP : lowP + ((value - lowV) / (highV - lowV) * (highP - lowP));
            }
        }

        return Math.Min(99, 90 + (9 * (value - P90) / Math.Max(1e-9, P90 - P75)));
    }
}

public enum StatsMetric
{
    DamagePerMinute,
    SoulsPerMinute,
    Accuracy,
    CritRate,
    Kda,
    LastHits,
    Deaths,
    ObjectiveDamagePerMinute,
}

public sealed record HeroRecord(int HeroId, int Matches, int Wins, int Kills, int Deaths, int Assists, TimeSpan TimePlayed,
    double SoulsPerMinute, double DamagePerMinute, double Accuracy, DateTimeOffset LastPlayed)
{
    public double WinRate => Matches == 0 ? 0 : Wins / (double)Matches;

    public double Kda => (Kills + Assists) / (double)Math.Max(1, Deaths);
}

public sealed record PeerRecord(SteamAccountId Account, int Matches, int Wins, IReadOnlyList<long> MatchIds)
{
    public double WinRate => Matches == 0 ? 0 : Wins / (double)Matches;
}

public sealed record PlayerRank(int Tier, int Subrank, DateTimeOffset? LastRankedMatch);

public sealed record RankShare(int Tier, long Players);

public sealed record ItemUsage(long ItemId, int Matches, int Wins);

public sealed record HeroMatchup(int EnemyHeroId, int Matches, int Wins)
{
    public double WinRate => Matches == 0 ? 0 : Wins / (double)Matches;
}
