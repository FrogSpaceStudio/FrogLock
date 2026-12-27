namespace FrogLock.Core.Stats;

public sealed record MatchDetail(long MatchId, DateTimeOffset Start, TimeSpan Duration, MatchMode Mode, int WinningTeam,
    IReadOnlyList<MatchPlayer> Players, IReadOnlyList<ObjectiveLoss> Objectives)
{
    public const int AmberTeam = 0;

    public IReadOnlyList<MidBossClaim> MidBosses { get; init; } = [];

    public IReadOnlyList<TimeSpan> KillTimes(int team)
    {
        var heroes = Players.Where(player => player.Team == team).Select(player => player.HeroId).ToHashSet();
        return Players.Where(player => player.Team != team).SelectMany(player => player.DeathsDetail)
            .Where(death => death.KillerHeroId is { } killer && heroes.Contains(killer)).Select(death => death.At).Order().ToList();
    }

    public static int KillsOn(MatchPlayer killer, MatchPlayer victim)
    {
        ArgumentNullException.ThrowIfNull(killer);
        ArgumentNullException.ThrowIfNull(victim);
        return victim.DeathsDetail.Count(death => death.KillerHeroId == killer.HeroId);
    }

    public int PlaceOf(MatchPlayer player, Func<MatchPlayer, double> value, bool lowerIsBetter = false)
    {
        ArgumentNullException.ThrowIfNull(value);
        var mine = value(player);
        return Players.Count(other => lowerIsBetter ? value(other) < mine : value(other) > mine) + 1;
    }

    public IReadOnlyList<(TimeSpan At, double Value)> AverageOverTime(Func<MatchSample, double> value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var times = Players.SelectMany(player => player.Samples.Select(sample => sample.At)).Distinct().Order().ToList();
        var average = new List<(TimeSpan, double)> { (TimeSpan.Zero, 0) };
        average.AddRange(times.Select(at => (at, Players.Average(player => player.SampleAt(at) is { } sample ? value(sample) : 0))));
        return average;
    }

    public MatchPlayer? PlayerOf(SteamAccountId account) => Players.FirstOrDefault(player => player.Account == account);

    public IReadOnlyList<(TimeSpan At, int Lead)> SoulLead(int team)
    {
        var times = Players.SelectMany(player => player.Samples.Select(sample => sample.At)).Distinct().Order().ToList();
        var lead = new List<(TimeSpan, int)> { (TimeSpan.Zero, 0) };
        foreach (var at in times)
        {
            var ours = 0;
            var theirs = 0;
            foreach (var player in Players)
            {
                var souls = player.SoulsAt(at);
                if (player.Team == team)
                {
                    ours += souls;
                }
                else
                {
                    theirs += souls;
                }
            }

            lead.Add((at, ours - theirs));
        }

        return lead;
    }
}

public sealed record MatchPlayer(SteamAccountId? Account, int Team, int HeroId, int Level, int Kills, int Deaths, int Assists, int Souls, int LastHits,
    int Denies, long HeroDamage, long ObjectiveDamage, long Healing, long DamageTaken, long DamageMitigated, long ShotsHit, long ShotsMissed,
    int HeadshotKills, IReadOnlyList<MatchSample> Samples, IReadOnlyList<ItemPurchase> Purchases, IReadOnlyList<DeathEvent> DeathsDetail)
{
    public int Creeps { get; init; }

    public int Neutrals { get; init; }

    public long HeroHits { get; init; }

    public long HeroHeadshots { get; init; }

    public int? MvpRank { get; init; }

    public double HeadshotShare => HeroHits == 0 ? 0 : HeroHeadshots / (double)HeroHits;

    public double Kda => (Kills + Assists) / (double)Math.Max(1, Deaths);

    public double Accuracy => ShotsHit + ShotsMissed == 0 ? 0 : ShotsHit / (double)(ShotsHit + ShotsMissed);

    public TimeSpan TimeDead => DeathsDetail.Aggregate(TimeSpan.Zero, (sum, death) => sum + death.Respawn);

    public TimeSpan LongestLife(TimeSpan duration)
    {
        var longest = TimeSpan.Zero;
        var alive = TimeSpan.Zero;
        foreach (var death in DeathsDetail.OrderBy(death => death.At))
        {
            longest = death.At - alive > longest ? death.At - alive : longest;
            alive = death.At + death.Respawn;
        }

        return duration - alive > longest ? duration - alive : longest;
    }

    public int SoulsAt(TimeSpan at) => SampleAt(at)?.Souls ?? 0;

    public MatchSample? SampleAt(TimeSpan at)
    {
        MatchSample? found = null;
        foreach (var sample in Samples)
        {
            if (sample.At > at)
            {
                break;
            }

            found = sample;
        }

        return found;
    }

    public IReadOnlyList<AbilityStep> AbilityOrder(IReadOnlyCollection<long> abilities)
    {
        ArgumentNullException.ThrowIfNull(abilities);
        var seen = new Dictionary<long, int>();
        var steps = new List<AbilityStep>();
        foreach (var item in Purchases.Where(item => abilities.Contains(item.ItemId)).OrderBy(item => item.At))
        {
            var times = seen.GetValueOrDefault(item.ItemId);
            seen[item.ItemId] = times + 1;
            steps.Add(new AbilityStep(item.ItemId, Math.Clamp(item.Level ?? times, 0, AbilityStep.MaxLevel)));
        }

        return steps;
    }
}

public sealed record MatchSample(TimeSpan At, int Souls, long Damage = 0);

public sealed record ItemPurchase(long ItemId, TimeSpan At, TimeSpan? GoneAt, bool Upgraded, int? Level = null)
{
    public bool Kept => GoneAt is null;

    public bool Sold => GoneAt is not null && !Upgraded;
}

public sealed record AbilityStep(long AbilityId, int Level)
{
    public const int MaxLevel = 3;
}

public sealed record MidBossClaim(TimeSpan At, int Team);

public sealed record DeathEvent(TimeSpan At, int? KillerHeroId, TimeSpan Respawn);

public sealed record ObjectiveLoss(TimeSpan At, ObjectiveKind Kind, int OwnerTeam);

public enum ObjectiveKind
{
    Guardian,
    Walker,
    BaseGuardian,
    Shrine,
    Patron,
    Other,
}
