namespace FrogLock.Core.Stats;

public sealed class MatchHistory
{
    public const int FormWindow = 20;

    public const int FormSpan = 60;

    public static readonly TimeSpan SessionGap = TimeSpan.FromHours(2);

    public MatchHistory(IEnumerable<MatchRecord> matches)
    {
        ArgumentNullException.ThrowIfNull(matches);
        Matches = matches.Where(match => match.Mode != MatchMode.Other).OrderByDescending(match => match.Start).ToList();
    }

    public IReadOnlyList<MatchRecord> Matches { get; }

    public int Count => Matches.Count;

    public int Wins => Matches.Count(match => match.Won);

    public int Losses => Count - Wins;

    public double WinRate => Count == 0 ? 0 : Wins / (double)Count;

    public double Kda => (Matches.Sum(match => match.Kills) + Matches.Sum(match => match.Assists)) / (double)Math.Max(1, Matches.Sum(match => match.Deaths));

    public TimeSpan TimePlayed => Matches.Aggregate(TimeSpan.Zero, (sum, match) => sum + match.Duration);

    public int HeroesPlayed => Matches.Select(match => match.HeroId).Distinct().Count();

    public DateTimeOffset? FirstMatch => Matches.Count == 0 ? null : Matches[^1].Start;

    public DateTimeOffset? LastMatch => Matches.Count == 0 ? null : Matches[0].Start;

    public int? MostPlayedHero => Matches.Count == 0
        ? null
        : Matches.Select((match, index) => (match.HeroId, index)).GroupBy(pair => pair.HeroId)
            .OrderByDescending(group => group.Count()).ThenBy(group => group.Min(pair => pair.index)).First().Key;

    public int BestWinStreak
    {
        get
        {
            var best = 0;
            var current = 0;
            foreach (var match in Matches)
            {
                current = match.Won ? current + 1 : 0;
                best = Math.Max(best, current);
            }

            return best;
        }
    }

    public MatchHistory In(StatsWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return new MatchHistory(Matches.Where(window.Includes));
    }

    public IReadOnlyList<MatchRecord> Latest(int count) => Matches.Take(count).Reverse().ToList();

    public IReadOnlyList<double> Form()
    {
        var chronological = Matches.Take(FormSpan + FormWindow - 1).Reverse().ToList();
        var start = Math.Max(0, chronological.Count - FormSpan);
        var form = new List<double>();
        for (var i = start; i < chronological.Count; i++)
        {
            var from = Math.Max(0, i - FormWindow + 1);
            var span = chronological.Skip(from).Take(i - from + 1).ToList();
            form.Add(span.Count(match => match.Won) / (double)span.Count);
        }

        return form;
    }

    public IReadOnlyList<SessionPosition> BySessionPosition(int positions = 6)
    {
        var tally = new (int Matches, int Wins)[positions];
        MatchRecord? previous = null;
        var position = 0;
        foreach (var match in Matches.Reverse())
        {
            position = previous is not null && match.Start - (previous.Start + previous.Duration) <= SessionGap ? position + 1 : 0;
            var slot = Math.Min(position, positions - 1);
            tally[slot] = (tally[slot].Matches + 1, tally[slot].Wins + (match.Won ? 1 : 0));
            previous = match;
        }

        return tally.Select((count, index) => new SessionPosition(index + 1, index == positions - 1, count.Matches, count.Wins)).ToList();
    }

    public IReadOnlyDictionary<long, int> SessionPositions()
    {
        var positions = new Dictionary<long, int>();
        MatchRecord? previous = null;
        var position = 0;
        foreach (var match in Matches.Reverse())
        {
            position = previous is not null && match.Start - (previous.Start + previous.Duration) <= SessionGap ? position + 1 : 1;
            positions[match.MatchId] = position;
            previous = match;
        }

        return positions;
    }

    public PeriodAverages Averages() => Count == 0
        ? new PeriodAverages(0, 0, 0, 0, 0)
        : new PeriodAverages(Matches.Average(match => match.Kills), Matches.Average(match => match.Deaths), Matches.Average(match => match.Assists),
            Matches.Sum(match => match.Souls) / Math.Max(1e-9, TimePlayed.TotalMinutes), Matches.Average(match => match.LastHits));
}

public sealed record SessionPosition(int Position, bool AndLater, int Matches, int Wins)
{
    public double WinRate => Matches == 0 ? 0 : Wins / (double)Matches;
}

public sealed record PeriodAverages(double Kills, double Deaths, double Assists, double SoulsPerMinute, double LastHits);
