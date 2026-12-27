using FrogLock.Core.Settings;

namespace FrogLock.Core.Stats;

public sealed record HeroRosterReading(IReadOnlyList<HeroInfo> Heroes, bool IsFallback = false);

public sealed class GetHeroRoster(IStatsProvider provider, IHeroRosterStore store, CurrentSettings settings, TimeProvider time)
{
    public static readonly TimeSpan Fresh = TimeSpan.FromHours(12);

    public async Task<HeroRosterReading> ExecuteAsync(bool network, CancellationToken cancellationToken)
    {
        if (!settings.Allows(DataFlow.DeadlockApiStats))
        {
            return new HeroRosterReading([]);
        }

        var saved = store.Read();
        var now = time.GetUtcNow();
        if (!network || (saved is not null && now - saved.At >= TimeSpan.Zero && now - saved.At < Fresh))
        {
            return new HeroRosterReading(saved?.Heroes ?? []);
        }

        try
        {
            var heroes = await provider.RosterAsync(cancellationToken).ConfigureAwait(false);
            if (heroes.Count > 0)
            {
                store.Save(new HeroRoster(now, heroes));
                return new HeroRosterReading(heroes);
            }
        }
        catch (StatsUnavailableException)
        {
        }

        return new HeroRosterReading(saved?.Heroes ?? [], IsFallback: true);
    }
}
