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

    public RichText Meta { get; private init; } = RichText.Empty;

    public ThumbnailSource? Backdrop { get; private init; }

    public RichText? MostPlayed { get; private init; }

    public ThumbnailSource? MostPlayedHead { get; private init; }

    public RichText? BestStreak { get; private init; }

    public RichText? RankChip { get; private init; }

    public IReadOnlyList<StatsFigure> AllTime { get; private init; } = [];

    public IReadOnlyList<double> Form { get; private init; } = [];

    public double FormReference { get; private init; } = double.NaN;

    public IReadOnlyList<bool> Last60 { get; private init; } = [];

    public string FormSubtitle { get; private init; } = "";

    public string FormNow { get; private init; } = "";

    public RichText? FormChange { get; private init; }

    public RichText FormNote { get; private init; } = RichText.Empty;

    public string FormLegend { get; private init; } = "";

    public string FormStart { get; private init; } = "";

    public string FormStripName { get; private init; } = "";

    public string HeroesTitle { get; private init; } = "";

    public string? SpotlightName { get; private init; }

    public string? SpotlightMods { get; private init; }

    public bool HasSpotlightMods => SpotlightMods is not null;

    public ThumbnailSource? SpotlightHead { get; private init; }

    public ThumbnailSource? SpotlightBackdrop { get; private init; }

    public IReadOnlyList<StatsFigure> SpotlightFigures { get; private init; } = [];

    public IReadOnlyList<HeroRow> OtherHeroes { get; private init; } = [];

    public bool HasSpotlight => SpotlightName is not null;

    public IRelayCommand? FindSkins { get; private init; }

    public string FindSkinsText { get; private init; } = "";

    public IReadOnlyList<FigureCard> Figures { get; private init; } = [];

    public IReadOnlyList<MatchRow> Recent { get; private init; } = [];

    public bool HasRecent => Recent.Count > 0;

    public IRelayCommand? SeeMatches { get; private init; }

    public string VersusSubtitle { get; private init; } = "";

    public string Me { get; private init; } = "";

    public IReadOnlyList<VersusRow> Versus { get; private init; } = [];

    [ObservableProperty]
    public partial RichText VersusNote { get; private set; } = RichText.Empty;

    [ObservableProperty]
    public partial bool IsComparing { get; private set; }

    public bool HasVersus => Versus.Count > 0;

    public string SessionsSubtitle { get; private init; } = "";

    public IReadOnlyList<SessionBar> Sessions { get; private init; } = [];

    public IReadOnlyList<SessionLabel> SessionLabels { get; private init; } = [];

    public RichText SessionsNote { get; private init; } = RichText.Empty;

    public string RankName { get; private init; } = "";

    public bool HasRank => RankHighlight >= 0;

    public string? RankAbove { get; private init; }

    public bool HasRankShares => RankShares.Count > 0;

    public IReadOnlyList<double> RankShares { get; private init; } = [];

    public int RankHighlight { get; private init; } = -1;

    public RichText RankNote { get; private init; } = RichText.Empty;

    public IReadOnlyList<PeerRow> Mates { get; private init; } = [];

    public RichText MatesNote { get; private init; } = RichText.Empty;

    public IRelayCommand? SeeMates { get; private init; }

    public void PopulationFailed()
    {
        VersusNote = RichText.Plain(Strings.Stats_VersusUnavailable);
        IsComparing = false;
    }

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
        var form = all.Form();
        var last60 = all.Latest(MatchHistory.FormSpan).Select(match => match.Won).ToList();
        var last20 = period.Latest(20).Select(match => match.Won).ToList();

        var page = new StatsOverviewPage
        {
            Name = data.Player.Name,
            Avatar = Keep(before?.Avatar, images.LargeAvatar(data.Player)),
            Meta = all is { LastMatch: { } last, FirstMatch: { } first }
                ? RichText.Format(Strings.Stats_BannerMeta, Formats.LongDate(last), Formats.Time(last)) + RichText.Plain(" · ")
                    + RichText.Format(Strings.Stats_TrackedSince, Formats.LongDate(first))
                : RichText.Plain(Strings.Stats_BannerMetaNoMatches),
            Backdrop = mostPlayed is null ? null : Keep(before?.Backdrop, images.Backdrop(mostPlayed)),
            MostPlayed = mostPlayed is null ? null : RichText.Format(Strings.Stats_MostlyHero, mostPlayed.Name),
            MostPlayedHead = mostPlayed is null ? null : Keep(before?.MostPlayedHead, images.Head(mostPlayed)),
            BestStreak = all.BestWinStreak > 1 ? RichText.Format(Strings.Stats_BestStreak, RichText.Of(Formats.Count(all.BestWinStreak), Tone.Good)) : null,
            RankChip = data.Rank is null ? null : RichText.Format(Strings.Stats_RankChip, Rank(data, assets)),
            AllTime =
            [
                new(Formats.Count(all.Count), Strings.Stats_Matches),
                new(RichText.Of(Formats.Count(all.Wins), Tone.Good), Strings.Stats_Wins),
                new(RichText.Of(Formats.Count(all.Losses), Tone.Bad), Strings.Stats_Losses),
                new(StatsFormat.Percent(all.WinRate), Strings.Stats_OfWins),
                new(StatsFormat.OneDecimal(all.Kda), Strings.Stats_Kda),
                new(StatsFormat.Played(all.TimePlayed), Strings.Stats_Played),
                new(Formats.Count(all.HeroesPlayed), Strings.Stats_Heroes),
            ],
            Form = form.Count < 2 ? [] : [.. Enumerable.Repeat(double.NaN, last60.Count - form.Count), .. form],
            FormReference = all.Count == 0 ? double.NaN : all.WinRate,
            Last60 = last60,
            FormSubtitle = Localized.Format(Strings.Stats_FormSubtitle, MatchHistory.FormWindow, last60.Count),
            FormStart = last60.Count < 2 ? "" : Localized.Format(Strings.Stats_MatchesAgo, last60.Count),
            FormStripName = Localized.Format(Strings.Stats_LatestMatchesName, last60.Count),
            FormNow = form.Count < 2 ? "" : StatsFormat.Percent(form[^1]),
            FormChange = form.Count < 2 ? null : StatsFormat.Delta(form[^1] - form[0], StatsFormat.Points, 0.01) is { } change
                ? RichText.Format(Strings.Stats_FormChange, change, RichText.Plain(Formats.Count(form.Count)))
                : null,
            FormNote = FormText(all, form, screen),
            FormLegend = Localized.Format(screen.Say(Strings.Stats_FormLegend, Strings.Stats_FormLegendOther), StatsFormat.Percent(all.WinRate)),
            HeroesTitle = screen.Say(Strings.Stats_YourHeroes, Strings.Stats_YourHeroesOther),
            SpotlightName = spotlight?.Name,
            SpotlightMods = spotlight is null ? null : screen.ModsOf(spotlight.Name),
            SpotlightHead = spotlight is null ? null : Keep(before?.SpotlightHead, images.Head(spotlight)),
            SpotlightBackdrop = spotlight is null ? null : Keep(before?.SpotlightBackdrop, images.Backdrop(spotlight)),
            SpotlightFigures = heroes.Count == 0 ? [] :
            [
                new(Formats.Count(heroes[0].Matches), Strings.Stats_Matches),
                new(StatsFormat.Rate(heroes[0].WinRate), Strings.Stats_WinRate),
                new(StatsFormat.OneDecimal(heroes[0].Kda), Strings.Stats_Kda),
                new(StatsFormat.Whole(heroes[0].SoulsPerMinute), Strings.Stats_SoulsPerMinuteShort),
            ],
            OtherHeroes = heroes.Skip(1).Take(4).Select(hero => StatsHeroesPage.Row(hero, assets, images, screen)).ToList(),
            FindSkins = spotlight is null ? null : new RelayCommand(() => screen.FindSkins(spotlight.Name)),
            FindSkinsText = spotlight is null ? "" : Localized.Format(Strings.Stats_FindSkins, spotlight.Name),
            Figures =
            [
                new(Strings.Stats_WinRate, none ? StatsFormat.Nothing : StatsFormat.Percent(period.WinRate), StatsFormat.Record(Strings.Stats_WinsLosses, period.Wins, period.Losses),
                    none ? null : StatsFormat.Delta(period.WinRate - all.WinRate, StatsFormat.Points, 0.01),
                    none ? null : RichText.Plain(Localized.Format(Strings.Stats_Last20, last20.Count(won => won), last20.Count(won => !won))), Results: last20),
                new(Strings.Stats_Kda, none ? StatsFormat.Nothing : StatsFormat.OneDecimal(period.Kda),
                    none ? RichText.Empty : RichText.Format(Strings.Stats_KdaPerMatch, StatsFormat.OneDecimal(averages.Kills),
                        RichText.Of(StatsFormat.OneDecimal(averages.Deaths), Tone.Bad), RichText.Of(StatsFormat.OneDecimal(averages.Assists), Tone.Soft)),
                    none ? null : StatsFormat.Delta(period.Kda - all.Kda, StatsFormat.OneDecimal, 0.05), MedianText(population, StatsMetric.Kda, StatsFormat.OneDecimal),
                    period.Latest(12).Select(match => match.Kda).ToList(), Median(population, StatsMetric.Kda)),
                new(Strings.Stats_SoulsPerMinute, none ? StatsFormat.Nothing : StatsFormat.Whole(averages.SoulsPerMinute),
                    none ? RichText.Empty : RichText.Format(Strings.Stats_SoulsPerMatch, StatsFormat.Thousands(period.Matches.Average(match => match.Souls))),
                    none ? null : StatsFormat.Delta(averages.SoulsPerMinute - allAverages.SoulsPerMinute, StatsFormat.Whole, 5),
                    MedianText(population, StatsMetric.SoulsPerMinute, StatsFormat.Whole),
                    period.Latest(12).Select(match => match.SoulsPerMinute).ToList(), Median(population, StatsMetric.SoulsPerMinute)),
                new(Strings.Stats_DamagePerMinute, !none && mine?.GetValueOrDefault(StatsMetric.DamagePerMinute) is { } damage ? StatsFormat.Whole(damage.Average) : StatsFormat.Nothing,
                    RichText.Plain(Strings.Stats_AgainstHeroes), null, MedianText(population, StatsMetric.DamagePerMinute, StatsFormat.Whole)),
                new(Strings.Stats_Accuracy, !none && mine?.GetValueOrDefault(StatsMetric.Accuracy) is { } accuracy ? StatsFormat.Percent(accuracy.Average) : StatsFormat.Nothing,
                    !none && mine?.GetValueOrDefault(StatsMetric.CritRate) is { } crits ? RichText.Format(Strings.Stats_CritShare, StatsFormat.Percent(crits.Average)) : RichText.Empty,
                    null, MedianText(population, StatsMetric.Accuracy, StatsFormat.Percent)),
            ],
            Recent = period.Matches.Take(6).Select(match => StatsMatchesPage.Row(match, assets, images, screen, averages.SoulsPerMinute, isBest: false, showsDay: true)).ToList(),
            SeeMatches = new RelayCommand(() => screen.ShowTab(StatsTab.Matches)),
            VersusSubtitle = screen.Say(Strings.Stats_VersusSubtitle, Strings.Stats_VersusSubtitleOther),
            Me = screen.Say(Strings.Stats_You, Strings.Stats_ThisProfile),
            Versus = VersusRows(mine, population, period),
            SessionsSubtitle = screen.Say(Strings.Stats_SessionsSubtitle, Strings.Stats_SessionsSubtitleOther),
            Sessions = ChartData.Bars(all.BySessionPosition()),
            SessionLabels = all.BySessionPosition().Select(Label).ToList(),
            SessionsNote = SessionsText(all.BySessionPosition(), screen),
            RankName = Rank(data, assets),
            RankShares = Shares(data.RankShares, assets),
            RankHighlight = data.Rank?.Tier ?? -1,
            RankAbove = Above(data.RankShares, data.Rank) is { } above ? Localized.Format(Strings.Stats_RankAbove, StatsFormat.Percent(above)) : null,
            RankNote = data.Rank is not null ? RichText.Format(screen.Say(Strings.Stats_RankNote, Strings.Stats_RankNoteOther), Rank(data, assets))
                : RichText.Plain(!data.RankKnown ? Strings.Stats_SectionUnavailable : screen.Say(Strings.Stats_RankNoteUnranked, Strings.Stats_RankNoteUnrankedOther)),
            Mates = (data.Mates ?? []).Select(peer => StatsPeersPage.Row(peer, screen, period.WinRate)).ToList(),
            MatesNote = data.Mates is null ? RichText.Plain(Strings.Stats_SectionUnavailable) : MatesText(data.Mates, period.WinRate, screen),
            SeeMates = new RelayCommand(() => screen.ShowTab(StatsTab.Peers)),
        };
        page.IsComparing = !none && population is null;
        page.VersusNote = none ? RichText.Plain(Strings.Stats_NoMatchesInPeriod) : page.IsComparing ? RichText.Plain(Strings.Stats_VersusLoading) : VersusText(page.Versus, screen);
        return page;
    }

    internal static ThumbnailSource? Keep(ThumbnailSource? before, ThumbnailSource? now) =>
        before is not null && now is not null && before.Image == now.Image && before.Spec == now.Spec ? before : now;

    private static SessionLabel Label(SessionPosition position)
    {
        var name = Localized.Format(position.AndLater ? Strings.Stats_PositionAndLater : Strings.Stats_Position, position.Position);
        var rate = position.Matches == 0 ? StatsFormat.Nothing : StatsFormat.Percent(position.WinRate);
        return new SessionLabel(name, position.Matches == 0 ? RichText.Plain(rate) : StatsFormat.Rate(position.WinRate), Localized.Format(Strings.Stats_MatchesShort, Formats.Count(position.Matches)), $"{name}: {rate}, {Localized.Format(Strings.Stats_MatchesShort, position.Matches)}");
    }

    private static double Median(IReadOnlyDictionary<StatsMetric, MetricSpread>? population, StatsMetric metric) =>
        population?.GetValueOrDefault(metric)?.P50 ?? double.NaN;

    private static RichText? MedianText(IReadOnlyDictionary<StatsMetric, MetricSpread>? population, StatsMetric metric, Func<double, string> format) =>
        population?.GetValueOrDefault(metric) is { } spread ? RichText.Format(Strings.Stats_PlayersMedian, RichText.Of(format(spread.P50), Tone.Soft)) : null;

    private static RichText FormText(MatchHistory all, IReadOnlyList<double> form, StatsViewModel screen)
    {
        if (form.Count < 2)
        {
            return RichText.Plain(screen.Say(Strings.Stats_FormFewMatches, Strings.Stats_FormFewMatchesOther));
        }

        var latest = all.Latest(MatchHistory.FormWindow);
        var wins = latest.Count(match => match.Won);
        var trend = form[^1] - form[0];
        var key = trend > 0.03 ? screen.Say(Strings.Stats_FormUp, Strings.Stats_FormUpOther)
            : trend < -0.03 ? screen.Say(Strings.Stats_FormDown, Strings.Stats_FormDownOther)
            : screen.Say(Strings.Stats_FormSteady, Strings.Stats_FormSteadyOther);
        return RichText.Format(key, wins, latest.Count, StatsFormat.Percent(form[0]), RichText.Plain(Formats.Count(form.Count)));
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
                ? Localized.Format(Strings.Stats_LessThan, StatsFormat.Percent((100 - percentile) / 100))
                : Localized.Format(Strings.Stats_MoreThan, StatsFormat.Percent(percentile / 100));
            result.Add(new VersusRow(label, format(value), Localized.Format(Strings.Stats_MedianShort, format(all.P50)), percentile, place,
                lowerIsBetter ? percentile < VersusRow.Middle : percentile >= VersusRow.Middle));
        }

        return result;
    }

    private static RichText VersusText(IReadOnlyList<VersusRow> rows, StatsViewModel screen)
    {
        if (rows.Count == 0)
        {
            return RichText.Plain(Strings.Stats_VersusUnavailable);
        }

        static double Score(VersusRow row) => row.Label == Strings.Stats_Deaths ? 100 - row.Position : row.Position;
        var best = rows.MaxBy(Score)!;
        var worst = rows.MinBy(Score)!;
        return RichText.Format(screen.Say(Strings.Stats_VersusNote, Strings.Stats_VersusNoteOther), StatsFormat.InSentence(best.Label), StatsFormat.InSentence(worst.Label));
    }

    private static RichText SessionsText(IReadOnlyList<SessionPosition> positions, StatsViewModel screen)
    {
        var enough = positions.Where(position => position.Matches >= 5).ToList();
        if (enough.Count == 0)
        {
            return RichText.Plain(screen.Say(Strings.Stats_SessionsFewMatches, Strings.Stats_SessionsFewMatchesOther));
        }

        var best = enough.MaxBy(position => position.WinRate)!;
        var drop = enough.FirstOrDefault(position => position.Position > 1 && position.WinRate < 0.5);
        return drop is null
            ? RichText.Format(screen.Say(Strings.Stats_SessionsBest, Strings.Stats_SessionsBestOther), best.Position)
            : RichText.Format(screen.Say(Strings.Stats_SessionsBestAndDrop, Strings.Stats_SessionsBestAndDropOther), best.Position, drop.Position);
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

    internal static double? Above(IReadOnlyList<RankShare>? shares, PlayerRank? rank)
    {
        var ranked = (shares ?? []).Where(share => share.Tier > 0).ToList();
        var below = ranked.Where(share => share.Tier < rank?.Tier).Sum(share => share.Players);
        return below == 0 ? null : below / (double)ranked.Sum(share => share.Players);
    }

    private static RichText MatesText(IReadOnlyList<NamedPeer> mates, double winRate, StatsViewModel screen)
    {
        var best = mates.Where(mate => mate.Peer.Matches >= 5).MaxBy(mate => mate.Peer.WinRate);
        return best is null || best.Peer.WinRate <= winRate
            ? RichText.Plain(screen.Say(Strings.Stats_MatesNoteNone, Strings.Stats_MatesNoteNoneOther))
            : RichText.Format(screen.Say(Strings.Stats_MatesNoteBest, Strings.Stats_MatesNoteBestOther), best.Card?.Name ?? best.Peer.Account.ToString(),
                RichText.Of(StatsFormat.Percent(best.Peer.WinRate), Tone.Good));
    }
}
