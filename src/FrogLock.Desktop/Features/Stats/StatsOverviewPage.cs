using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Stats;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Controls.Charts;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Stats;

public sealed partial class StatsOverviewPage : ObservableObject
{
    private StatsOverviewPage()
    {
    }

    public string Name { get; private init; } = "";

    public string Initials => Formats.Initials(Name);

    public ThumbnailSource? Avatar { get; private init; }

    public string Meta { get; private init; } = "";

    public ThumbnailSource? Backdrop { get; private init; }

    public ThumbnailSource? Portrait { get; private init; }

    public string? MostPlayed { get; private init; }

    public ThumbnailSource? MostPlayedHead { get; private init; }

    public string? TrackedSince { get; private init; }

    public string? BestStreak { get; private init; }

    public IReadOnlyList<StatsFigure> AllTime { get; private init; } = [];

    public IReadOnlyList<double> Form { get; private init; } = [];

    public double FormReference { get; private init; } = double.NaN;

    public IReadOnlyList<bool> Last60 { get; private init; } = [];

    public string FormSubtitle { get; private init; } = "";

    public string FormNote { get; private init; } = "";

    public string FormLegend { get; private init; } = "";

    public bool HasForm => Form.Count > 1;

    public string? SpotlightName { get; private init; }

    public string? SpotlightMods { get; private init; }

    public bool HasSpotlightMods => SpotlightMods is not null;

    public ThumbnailSource? SpotlightPortrait { get; private init; }

    public ThumbnailSource? SpotlightBackdrop { get; private init; }

    public string SpotlightMatches { get; private init; } = "";

    public IReadOnlyList<StatsFigure> SpotlightFigures { get; private init; } = [];

    public IReadOnlyList<HeroRow> OtherHeroes { get; private init; } = [];

    public bool HasSpotlight => SpotlightName is not null;

    public IRelayCommand? FindSkins { get; private init; }

    public string FindSkinsText { get; private init; } = "";

    public string WinRate { get; private init; } = "";

    public double WinFraction { get; private init; }

    public string WinsLosses { get; private init; } = "";

    public string? WinDelta { get; private init; }

    public IReadOnlyList<bool> Last20 { get; private init; } = [];

    public string Last20Text { get; private init; } = "";

    public IReadOnlyList<FigureCard> Figures { get; private init; } = [];

    public IReadOnlyList<MatchRow> Recent { get; private init; } = [];

    public bool HasRecent => Recent.Count > 0;

    public IReadOnlyList<VersusRow> Versus { get; private init; } = [];

    [ObservableProperty]
    public partial string VersusNote { get; private set; } = "";

    public bool HasVersus => Versus.Count > 0;

    public IReadOnlyList<SessionBar> Sessions { get; private init; } = [];

    public IReadOnlyList<SessionLabel> SessionLabels { get; private init; } = [];

    public string SessionsNote { get; private init; } = "";

    public string RankName { get; private init; } = "";

    public IReadOnlyList<double> RankShares { get; private init; } = [];

    public int RankHighlight { get; private init; } = -1;

    public string RankNote { get; private init; } = "";

    public IReadOnlyList<PeerRow> Mates { get; private init; } = [];

    public string MatesNote { get; private init; } = "";

    public void PopulationFailed() => VersusNote = Strings.Stats_VersusUnavailable;

    internal static StatsOverviewPage Build(StatsOverview data, IReadOnlyDictionary<StatsMetric, MetricSpread>? population, StatsViewModel screen,
        StatsOverviewPage? before)
    {
        var images = screen.Services.Images;
        var assets = data.Assets;
        var all = data.AllTime;
        var period = data.Period;
        var mostPlayed = all.MostPlayedHero is { } heroId ? assets.HeroOrUnknown(heroId) : null;
        var heroes = (data.Heroes ?? []).OrderByDescending(hero => hero.Matches).ToList();
        var spotlight = heroes.Count > 0 ? assets.HeroOrUnknown(heroes[0].HeroId) : null;
        var mine = data.PeriodMetrics;
        var averages = period.Averages();
        var allAverages = all.Averages();
        var none = period.Count == 0;

        var page = new StatsOverviewPage
        {
            Name = data.Player.Name,
            Avatar = Keep(before?.Avatar, images.LargeAvatar(data.Player)),
            Meta = all.LastMatch is { } last
                ? Localized.Format(Strings.Stats_BannerMeta, Formats.LongDate(last), Formats.Time(last))
                : Strings.Stats_BannerMetaNoMatches,
            Backdrop = mostPlayed is null ? null : Keep(before?.Backdrop, images.Backdrop(mostPlayed)),
            Portrait = mostPlayed is null ? null : Keep(before?.Portrait, images.Portrait(mostPlayed)),
            MostPlayed = mostPlayed is null ? null : Localized.Format(Strings.Stats_MostlyHero, mostPlayed.Name),
            MostPlayedHead = mostPlayed is null ? null : Keep(before?.MostPlayedHead, images.Head(mostPlayed)),
            TrackedSince = all.FirstMatch is { } first ? Localized.Format(Strings.Stats_TrackedSince, Formats.Date(first)) : null,
            BestStreak = all.BestWinStreak > 1 ? Localized.Format(Strings.Stats_BestStreak, all.BestWinStreak) : null,
            AllTime =
            [
                new(Formats.Count(all.Count), Strings.Stats_Matches),
                new(Formats.Count(all.Wins), Strings.Stats_Wins),
                new(Formats.Count(all.Losses), Strings.Stats_Losses),
                new(StatsFormat.Percent(all.WinRate), Strings.Stats_WinRate),
                new(StatsFormat.OneDecimal(all.Kda), Strings.Stats_Kda),
                new(StatsFormat.Played(all.TimePlayed), Strings.Stats_Played),
                new(Formats.Count(all.HeroesPlayed), Strings.Stats_Heroes),
            ],
            Form = all.Form(),
            FormReference = all.Count == 0 ? double.NaN : all.WinRate,
            Last60 = all.Latest(MatchHistory.FormSpan).Select(match => match.Won).ToList(),
            FormSubtitle = Localized.Format(Strings.Stats_FormSubtitle, MatchHistory.FormWindow, MatchHistory.FormSpan),
            FormNote = FormText(all),
            FormLegend = Localized.Format(Strings.Stats_FormLegend, StatsFormat.Percent(all.WinRate)),
            SpotlightName = spotlight?.Name,
            SpotlightMods = spotlight is null ? null : screen.ModsOf(spotlight.Name),
            SpotlightPortrait = spotlight is null ? null : Keep(before?.SpotlightPortrait, images.Portrait(spotlight)),
            SpotlightBackdrop = spotlight is null ? null : Keep(before?.SpotlightBackdrop, images.Backdrop(spotlight)),
            SpotlightMatches = heroes.Count == 0 ? "" : Localized.Format(Strings.Stats_HeroMatchesPlayed, heroes[0].Matches, StatsFormat.Played(heroes[0].TimePlayed)),
            SpotlightFigures = heroes.Count == 0 ? [] :
            [
                new(StatsFormat.Percent(heroes[0].WinRate), Strings.Stats_WinRate),
                new(StatsFormat.OneDecimal(heroes[0].Kda), Strings.Stats_Kda),
                new(StatsFormat.Whole(heroes[0].SoulsPerMinute), Strings.Stats_SoulsPerMinuteShort),
            ],
            OtherHeroes = heroes.Skip(1).Take(3).Select(hero => StatsHeroesPage.Row(hero, assets, images, heroes[0].Matches, screen)).ToList(),
            FindSkins = spotlight is null ? null : new RelayCommand(() => screen.FindSkins(spotlight.Name)),
            FindSkinsText = spotlight is null ? "" : Localized.Format(Strings.Stats_FindSkins, spotlight.Name),
            WinRate = none ? StatsFormat.Nothing : StatsFormat.Percent(period.WinRate),
            WinFraction = period.WinRate,
            WinsLosses = Localized.Format(Strings.Stats_WinsLosses, period.Wins, period.Losses),
            WinDelta = none ? null : StatsFormat.Delta(period.WinRate - all.WinRate, StatsFormat.Points, 0.01),
            Last20 = period.Latest(20).Select(match => match.Won).ToList(),
            Last20Text = Localized.Format(Strings.Stats_Last20, period.Latest(20).Count(match => match.Won), period.Latest(20).Count(match => !match.Won)),
            Figures =
            [
                new(Strings.Stats_Kda, none ? StatsFormat.Nothing : StatsFormat.OneDecimal(period.Kda),
                    none ? "" : Localized.Format(Strings.Stats_KdaPerMatch, StatsFormat.OneDecimal(averages.Kills), StatsFormat.OneDecimal(averages.Deaths), StatsFormat.OneDecimal(averages.Assists)),
                    none ? null : StatsFormat.Delta(period.Kda - all.Kda, StatsFormat.OneDecimal, 0.05),
                    period.Latest(12).Select(match => match.Kda).ToList(), Median(population, StatsMetric.Kda), MedianText(population, StatsMetric.Kda, StatsFormat.OneDecimal)),
                new(Strings.Stats_SoulsPerMinute, none ? StatsFormat.Nothing : StatsFormat.Whole(averages.SoulsPerMinute),
                    none ? "" : Localized.Format(Strings.Stats_SoulsPerMatch, StatsFormat.Thousands(period.Matches.Average(match => match.Souls))),
                    none ? null : StatsFormat.Delta(averages.SoulsPerMinute - allAverages.SoulsPerMinute, StatsFormat.Whole, 5),
                    period.Latest(12).Select(match => match.SoulsPerMinute).ToList(), Median(population, StatsMetric.SoulsPerMinute),
                    MedianText(population, StatsMetric.SoulsPerMinute, StatsFormat.Whole)),
                new(Strings.Stats_DamagePerMinute, !none && mine?.GetValueOrDefault(StatsMetric.DamagePerMinute) is { } damage ? StatsFormat.Whole(damage.Average) : StatsFormat.Nothing,
                    Strings.Stats_AgainstHeroes, null, null, Median(population, StatsMetric.DamagePerMinute),
                    MedianText(population, StatsMetric.DamagePerMinute, StatsFormat.Whole)),
                new(Strings.Stats_Accuracy, !none && mine?.GetValueOrDefault(StatsMetric.Accuracy) is { } accuracy ? StatsFormat.Percent(accuracy.Average) : StatsFormat.Nothing,
                    !none && mine?.GetValueOrDefault(StatsMetric.CritRate) is { } crits ? Localized.Format(Strings.Stats_CritShare, StatsFormat.Percent(crits.Average)) : "",
                    null, null, Median(population, StatsMetric.Accuracy), MedianText(population, StatsMetric.Accuracy, StatsFormat.Percent)),
            ],
            Recent = period.Matches.Take(6).Select(match => StatsMatchesPage.Row(match, assets, images, screen, averages.SoulsPerMinute, isBest: false, showsDay: true)).ToList(),
            Versus = VersusRows(mine, population, period),
            Sessions = ChartData.Bars(all.BySessionPosition()),
            SessionLabels = all.BySessionPosition().Select(Label).ToList(),
            SessionsNote = SessionsText(all.BySessionPosition()),
            RankName = Rank(data, assets),
            RankShares = Shares(data.RankShares, assets),
            RankHighlight = data.Rank?.Tier ?? -1,
            RankNote = data.Rank is null ? Strings.Stats_RankNoteUnranked : Localized.Format(Strings.Stats_RankNote, Rank(data, assets)),
            Mates = (data.Mates ?? []).Select(peer => StatsPeersPage.Row(peer, screen, period.WinRate)).ToList(),
            MatesNote = data.Mates is null ? Strings.Stats_SectionUnavailable : MatesText(data.Mates, period.WinRate),
        };
        page.VersusNote = none ? Strings.Stats_NoMatchesInPeriod : population is null ? Strings.Stats_VersusLoading : VersusText(page.Versus);
        return page;
    }

    internal static ThumbnailSource? Keep(ThumbnailSource? before, ThumbnailSource? now) =>
        before is not null && now is not null && before.Image == now.Image && before.Spec == now.Spec ? before : now;

    private static SessionLabel Label(SessionPosition position)
    {
        var name = Localized.Format(position.AndLater ? Strings.Stats_PositionAndLater : Strings.Stats_Position, position.Position);
        var rate = position.Matches == 0 ? StatsFormat.Nothing : StatsFormat.Percent(position.WinRate);
        return new SessionLabel(name, rate, Formats.Count(position.Matches), $"{name}: {rate}, {Localized.Format(Strings.Stats_MatchesShort, position.Matches)}");
    }

    private static double Median(IReadOnlyDictionary<StatsMetric, MetricSpread>? population, StatsMetric metric) =>
        population?.GetValueOrDefault(metric)?.P50 ?? double.NaN;

    private static string? MedianText(IReadOnlyDictionary<StatsMetric, MetricSpread>? population, StatsMetric metric, Func<double, string> format) =>
        population?.GetValueOrDefault(metric) is { } spread ? Localized.Format(Strings.Stats_PlayersMedian, format(spread.P50)) : null;

    private static string FormText(MatchHistory all)
    {
        var form = all.Form();
        if (form.Count < 2)
        {
            return Strings.Stats_FormFewMatches;
        }

        var latest = all.Latest(MatchHistory.FormWindow);
        var wins = latest.Count(match => match.Won);
        var trend = form[^1] - form[0];
        var key = trend > 0.03 ? Strings.Stats_FormUp : trend < -0.03 ? Strings.Stats_FormDown : Strings.Stats_FormSteady;
        return Localized.Format(key, wins, latest.Count, StatsFormat.Percent(form[0]));
    }

    private static List<VersusRow> VersusRows(IReadOnlyDictionary<StatsMetric, MetricSpread>? mine, IReadOnlyDictionary<StatsMetric, MetricSpread>? population,
        MatchHistory period)
    {
        if (mine is null || population is null || period.Count == 0)
        {
            return [];
        }

        (StatsMetric Metric, string Label, Func<double, string> Format, bool LowerIsBetter)[] rows =
        [
            (StatsMetric.DamagePerMinute, Strings.Stats_DamagePerMinute, StatsFormat.Whole, false),
            (StatsMetric.SoulsPerMinute, Strings.Stats_SoulsPerMinute, StatsFormat.Whole, false),
            (StatsMetric.Accuracy, Strings.Stats_Accuracy, StatsFormat.Percent, false),
            (StatsMetric.Kda, Strings.Stats_Kda, StatsFormat.OneDecimal, false),
            (StatsMetric.LastHits, Strings.Stats_LastHits, StatsFormat.Whole, false),
            (StatsMetric.Deaths, Strings.Stats_Deaths, StatsFormat.OneDecimal, true),
        ];
        var result = new List<VersusRow>();
        foreach (var (metric, label, format, lowerIsBetter) in rows)
        {
            if (mine.GetValueOrDefault(metric) is not { } own || population.GetValueOrDefault(metric) is not { } all)
            {
                continue;
            }

            var value = metric == StatsMetric.Kda ? period.Kda : own.Average;
            var percentile = all.PercentileOf(value);
            var place = lowerIsBetter
                ? Localized.Format(Strings.Stats_LessThan, StatsFormat.Whole(100 - percentile))
                : Localized.Format(Strings.Stats_MoreThan, StatsFormat.Whole(percentile));
            result.Add(new VersusRow(label, format(value), Localized.Format(Strings.Stats_MedianShort, format(all.P50)), percentile, place));
        }

        return result;
    }

    private static string VersusText(IReadOnlyList<VersusRow> rows)
    {
        if (rows.Count == 0)
        {
            return Strings.Stats_VersusUnavailable;
        }

        static double Score(VersusRow row) => row.Label == Strings.Stats_Deaths ? 100 - row.Position : row.Position;
        var best = rows.MaxBy(Score)!;
        var worst = rows.MinBy(Score)!;
        return Localized.Format(Strings.Stats_VersusNote, StatsFormat.InSentence(best.Label), StatsFormat.InSentence(worst.Label));
    }

    private static string SessionsText(IReadOnlyList<SessionPosition> positions)
    {
        var enough = positions.Where(position => position.Matches >= 5).ToList();
        if (enough.Count == 0)
        {
            return Strings.Stats_SessionsFewMatches;
        }

        var best = enough.MaxBy(position => position.WinRate)!;
        var drop = enough.FirstOrDefault(position => position.Position > 1 && position.WinRate < 0.5);
        return drop is null
            ? Localized.Format(Strings.Stats_SessionsBest, best.Position)
            : Localized.Format(Strings.Stats_SessionsBestAndDrop, best.Position, drop.Position);
    }

    private static string Rank(StatsOverview data, StatsAssets assets)
    {
        if (!data.RankKnown)
        {
            return Strings.Stats_SectionUnavailable;
        }

        if (data.Rank is not { } rank)
        {
            return Strings.Stats_Unranked;
        }

        var name = assets.Ranks.FirstOrDefault(info => info.Tier == rank.Tier)?.Name ?? rank.Tier.ToString(System.Globalization.CultureInfo.CurrentCulture);
        return Localized.Format(Strings.Stats_RankWithSubrank, name, rank.Subrank);
    }

    private static List<double> Shares(IReadOnlyList<RankShare>? shares, StatsAssets assets)
    {
        if (shares is null || shares.Count == 0)
        {
            return [];
        }

        var tiers = Math.Max(12, assets.Ranks.Count);
        var total = (double)Math.Max(1, shares.Sum(share => share.Players));
        return Enumerable.Range(0, tiers).Select(tier => shares.Where(share => share.Tier == tier).Sum(share => share.Players) / total).ToList();
    }

    private static string MatesText(IReadOnlyList<NamedPeer> mates, double winRate)
    {
        var best = mates.Where(mate => mate.Peer.Matches >= 5).MaxBy(mate => mate.Peer.WinRate);
        return best is null || best.Peer.WinRate <= winRate
            ? Strings.Stats_MatesNoteNone
            : Localized.Format(Strings.Stats_MatesNoteBest, best.Card?.Name ?? best.Peer.Account.ToString(), StatsFormat.Percent(best.Peer.WinRate));
    }
}
