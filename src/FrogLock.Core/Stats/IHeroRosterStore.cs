namespace FrogLock.Core.Stats;

public sealed record HeroRoster(DateTimeOffset At, IReadOnlyList<HeroInfo> Heroes);

public interface IHeroRosterStore
{
    HeroRoster? Read();

    void Save(HeroRoster roster);
}
