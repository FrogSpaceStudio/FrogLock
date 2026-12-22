namespace FrogLock.Core.Stats;

public sealed record MatchDetail(long MatchId, DateTimeOffset Start, TimeSpan Duration, MatchMode Mode, int WinningTeam,
    IReadOnlyList<MatchPlayer> Players, IReadOnlyList<ObjectiveLoss> Objectives)
{
    public MatchPlayer? PlayerOf(SteamAccountId account) => Players.FirstOrDefault(player => player.Account == account);

    public IReadOnlyList<(TimeSpan At, int Lead)> SoulLead(int team)
    {
        var times = Players.SelectMany(player => player.SoulsOverTime.Select(point => point.At)).Distinct().Order().ToList();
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
    int HeadshotKills, IReadOnlyList<SoulsPoint> SoulsOverTime, IReadOnlyList<ItemPurchase> Purchases, IReadOnlyList<DeathEvent> DeathsDetail)
{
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

    public int SoulsAt(TimeSpan at)
    {
        var souls = 0;
        foreach (var point in SoulsOverTime)
        {
            if (point.At > at)
            {
                break;
            }

            souls = point.Souls;
        }

        return souls;
    }
}

public sealed record SoulsPoint(TimeSpan At, int Souls);

public sealed record ItemPurchase(long ItemId, TimeSpan At, TimeSpan? SoldAt, bool Upgraded);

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
