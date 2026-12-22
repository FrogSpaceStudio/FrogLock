using FrogLock.Desktop.Features.Filters;
using FrogLock.Desktop.Features.Library;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Stats;

public sealed class HeroMods(AppState state, LibraryImages images)
{
    public async Task<IReadOnlyDictionary<string, int>> CountAsync(CancellationToken cancellationToken)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var snapshot = state.Snapshot;
        foreach (var entry in snapshot.Entries.Where(entry => entry.Release is not null && snapshot.Facts.GetValueOrDefault(entry.Id)?.Chosen is not null))
        {
            if ((await images.KnownPublicationAsync(entry.Release, cancellationToken))?.Hero is { } hero)
            {
                var key = HeroName.Key(hero);
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }
        }

        return counts;
    }

    public static string Text(IReadOnlyDictionary<string, int> counts, string hero)
    {
        ArgumentNullException.ThrowIfNull(counts);
        return counts.GetValueOrDefault(HeroName.Key(hero)) switch
        {
            0 => Strings.Shell_NoModsYet,
            1 => Localized.Format(Strings.Shell_OneModChosen, 1),
            var count => Localized.Format(Strings.Shell_ModsChosen, count),
        };
    }
}
