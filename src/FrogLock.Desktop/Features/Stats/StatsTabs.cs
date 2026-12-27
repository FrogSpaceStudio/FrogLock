using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Inspection.Media;
using FrogLock.Core.Stats;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Stats;

public enum ResultFilter
{
    All,
    Wins,
    Losses,
}

public sealed partial class StatsMatchesPage(StatsViewModel screen) : ObservableObject
{
    public const int PageSize = 30;

    private MatchHistory? _period;
    private StatsAssets _assets = StatsAssets.Empty;
    private int _shown = PageSize;

    public IReadOnlyList<StatsChoice<ResultFilter>> Filters { get; } =
        [new(ResultFilter.All, Strings.Stats_FilterAll), new(ResultFilter.Wins, Strings.Stats_FilterWins), new(ResultFilter.Losses, Strings.Stats_FilterLosses)];

    [ObservableProperty]
    public partial StatsChoice<ResultFilter>? Filter { get; set; }

    public ObservableCollection<HeroChoice> HeroOptions { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeroText), nameof(HasHero))]
    public partial HeroChoice? Hero { get; set; }

    public string HeroText => Hero?.Text ?? Strings.Filters_AllHeroes;

    public bool HasHero => Hero is { HeroId: not 0 };

    public ObservableCollection<MatchDay> Days { get; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<bool> Strip { get; private set; } = [];

    [ObservableProperty]
    public partial string Subtitle { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<StatsFigure> Figures { get; private set; } = [];

    [ObservableProperty]
    public partial RichText StripNote { get; private set; } = RichText.Empty;

    [ObservableProperty]
    public partial RichText Shown { get; private set; } = RichText.Empty;

    public string VersusTitle => screen.Say(Strings.Stats_VersusYourAverage, Strings.Stats_VersusYourAverageOther);

    public string BestText => screen.Say(Strings.Stats_BestKda, Strings.Stats_BestKdaOther);

    [ObservableProperty]
    public partial bool HasMore { get; private set; }

    public bool IsEmpty => _period is { Count: 0 };

    internal void Build(StatsOverview data)
    {
        _period = data.Period;
        _assets = data.Assets;
        _shown = PageSize;
        Filter ??= Filters[0];
        var chosen = Hero?.HeroId ?? 0;
        HeroOptions.Clear();
        HeroOptions.Add(new(0, Strings.Filters_AllHeroes, null));
        foreach (var hero in data.Period.Matches.Select(match => data.Assets.HeroOrUnknown(match.HeroId)).DistinctBy(hero => hero.Id)
            .OrderBy(hero => hero.Name, StringComparer.CurrentCulture))
        {
            HeroOptions.Add(new(hero.Id, hero.Name, screen.Services.Images.Head(hero)));
        }

        Hero = HeroOptions.FirstOrDefault(option => option.HeroId == chosen) ?? HeroOptions[0];
        Strip = data.Period.Latest(data.Period.Count).Select(match => match.Won).ToList();
        Subtitle = Localized.Format(Strings.Stats_MatchHeaderContext, screen.SelectedPeriod.Text, screen.SelectedMode.Text);
        Figures =
        [
            new(Formats.Count(data.Period.Count), Strings.Stats_Matches),
            new(RichText.Of(Formats.Count(data.Period.Wins), Tone.Good), Strings.Stats_Wins),
            new(RichText.Of(Formats.Count(data.Period.Losses), Tone.Bad), Strings.Stats_Losses),
            new(data.Period.Count == 0 ? StatsFormat.Nothing : StatsFormat.Percent(data.Period.WinRate), Strings.Stats_OfWins),
        ];
        StripNote = StripText(data.Period, screen);
        Refresh();
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(VersusTitle));
        OnPropertyChanged(nameof(BestText));
    }

    [RelayCommand]
    private void ShowMore()
    {
        _shown += PageSize;
        Refresh();
    }

    partial void OnFilterChanged(StatsChoice<ResultFilter>? value)
    {
        _shown = PageSize;
        Refresh();
    }

    partial void OnHeroChanged(HeroChoice? value)
    {
        _shown = PageSize;
        Refresh();
    }

    private void Refresh()
    {
        Days.Clear();
        if (_period is null)
        {
            return;
        }

        var average = _period.Averages().SoulsPerMinute;
        var matches = _period.Matches.Where(match => (!HasHero || match.HeroId == Hero!.HeroId) && Filter?.Value switch
        {
            ResultFilter.Wins => match.Won,
            ResultFilter.Losses => !match.Won,
            _ => true,
        }).ToList();
        var bestKda = matches.Count == 0 ? -1 : matches.Max(match => match.Kda);
        var visible = matches.Take(_shown).ToList();
        foreach (var day in visible.GroupBy(match => match.Start.ToLocalTime().Date))
        {
            var rows = day.Select(match => Row(match, _assets, screen.Services.Images, screen, average, match.Kda == bestKda)).ToList();
            var wins = rows.Count(row => row.Won);
            Days.Add(new MatchDay(Formats.LongDate(day.First().Start), StatsFormat.Record(Strings.Stats_DaySummary, wins, rows.Count - wins),
                rows.AsEnumerable().Reverse().Select(row => row.Won).ToList(), rows));
        }

        HasMore = matches.Count > visible.Count;
        Shown = RichText.Format(Strings.Stats_Showing, visible.Count, matches.Count);
    }

    internal static MatchRow Row(MatchRecord match, StatsAssets assets, StatsImages images, StatsViewModel screen, double averageSoulsPerMinute, bool isBest,
        bool showsDay = false)
    {
        var hero = assets.HeroOrUnknown(match.HeroId);
        var versus = averageSoulsPerMinute <= 0 ? 0 : (match.SoulsPerMinute - averageSoulsPerMinute) / averageSoulsPerMinute;
        var when = showsDay ? Formats.Date(match.Start) : Formats.Time(match.Start);
        return new MatchRow(
            match.MatchId,
            match.Won,
            hero.Name,
            images.Head(hero),
            Localized.Format(Strings.Stats_MatchContext, Mode(match.Mode), match.HeroLevel),
            string.Join(" · ", Mode(match.Mode), StatsFormat.Clock(match.Duration), when),
            match.Won ? RichText.Of(Strings.Stats_Win, Tone.Win) : RichText.Of(Strings.Stats_Loss, Tone.Loss),
            StatsFormat.Clock(match.Duration),
            StatsFormat.Kda(match.Kills, match.Deaths, match.Assists),
            Localized.Format(Strings.Stats_KdaRatio, StatsFormat.OneDecimal(match.Kda)),
            StatsFormat.Thousands(match.Souls),
            Localized.Format(Strings.Stats_SoulsPerMinuteValue, StatsFormat.Whole(match.SoulsPerMinute)),
            Localized.Format(Strings.Stats_LastHitsDenies, match.LastHits, match.Denies),
            when,
            0.5 + versus,
            StatsFormat.WithSign(versus, StatsFormat.Percent),
            isBest,
            new RelayCommand(() => screen.OpenMatch(match.MatchId)));
    }

    internal static string Mode(MatchMode mode) => mode == MatchMode.Ranked ? Strings.Stats_ModeRanked : Strings.Stats_ModeNormal;

    private static RichText StripText(MatchHistory period, StatsViewModel screen)
    {
        if (period.Count == 0)
        {
            return RichText.Plain(Strings.Stats_NoMatchesInPeriod);
        }

        var best = period.Matches.GroupBy(match => match.Start.ToLocalTime().Date).Where(day => day.Count() >= 3)
            .MaxBy(day => day.Count(match => match.Won) / (double)day.Count());
        return best is null
            ? RichText.Format(Strings.Stats_StripNoteStreak, period.BestWinStreak)
            : RichText.Format(screen.Say(Strings.Stats_StripNote, Strings.Stats_StripNoteOther), Formats.LongDate(best.First().Start), best.Count(match => match.Won), best.Count(), period.BestWinStreak);
    }
}

public sealed partial class StatsHeroesPage(StatsServices services, StatsViewModel screen) : ObservableObject
{
    public const int FewMatches = 3;

    private StatsAssets _assets = StatsAssets.Empty;
    private CancellationTokenSource? _detail;

    public ObservableCollection<HeroRow> Rows { get; } = [];

    [ObservableProperty]
    public partial HeroRow? Selected { get; set; }

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    [ObservableProperty]
    public partial RichText Note { get; private set; } = RichText.Empty;

    [ObservableProperty]
    public partial ThumbnailSource? DetailBackdrop { get; private set; }

    [ObservableProperty]
    public partial ThumbnailSource? DetailHead { get; private set; }

    [ObservableProperty]
    public partial RichText DetailSummary { get; private set; } = RichText.Empty;

    public string BuildTitle => screen.Say(Strings.Stats_UsualBuild, Strings.Stats_UsualBuildOther);

    public string GoodTitle => screen.Say(Strings.Stats_GoodAgainst, Strings.Stats_GoodAgainstOther);

    public string HardTitle => screen.Say(Strings.Stats_HardAgainst, Strings.Stats_HardAgainstOther);

    public ObservableCollection<VersusRow> DetailVersus { get; } = [];

    public ObservableCollection<ItemChip> DetailItems { get; } = [];

    public ObservableCollection<MatchupRow> GoodAgainst { get; } = [];

    public ObservableCollection<MatchupRow> HardAgainst { get; } = [];

    public bool HasGoodAgainst => GoodAgainst.Count > 0;

    public bool HasHardAgainst => HardAgainst.Count > 0;

    [ObservableProperty]
    public partial RichText DetailNote { get; private set; } = RichText.Empty;

    [ObservableProperty]
    public partial RichText ItemsNote { get; private set; } = RichText.Empty;

    [ObservableProperty]
    public partial string FindSkinsText { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsDetailLoading { get; private set; }

    public bool IsEmpty => Rows.Count == 0;

    internal void Build(StatsOverview data)
    {
        _assets = data.Assets;
        Rows.Clear();
        var heroes = (data.Heroes ?? []).OrderByDescending(hero => hero.Matches).ToList();
        foreach (var hero in heroes)
        {
            Rows.Add(Row(hero, data.Assets, services.Images, screen));
        }

        Title = Localized.Format(Strings.Stats_HeroesPlayed, heroes.Count);
        Note = data.Heroes is null ? RichText.Plain(Strings.Stats_SectionUnavailable) : HeroesNote(heroes, data.Assets, screen);
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(BuildTitle));
        OnPropertyChanged(nameof(GoodTitle));
        OnPropertyChanged(nameof(HardTitle));
        Selected = Rows.FirstOrDefault();
    }

    internal void Select(int hero) => Selected = Rows.FirstOrDefault(row => row.HeroId == hero) ?? Selected;

    internal static HeroRow Row(HeroRecord hero, StatsAssets assets, StatsImages images, StatsViewModel screen)
    {
        var info = assets.HeroOrUnknown(hero.HeroId);
        return new HeroRow(hero.HeroId, info.Name, images.Head(info), hero.Matches < FewMatches ? Strings.Stats_FewMatches : Localized.Format(Strings.Stats_PlayedTime, StatsFormat.Played(hero.TimePlayed)),
            string.Join(" · ", Localized.Format(Strings.Stats_MatchesShort, Formats.Count(hero.Matches)), Localized.Format(Strings.Stats_KdaRatio, StatsFormat.OneDecimal(hero.Kda))),
            hero.Matches, hero.Wins, hero.WinRate, StatsFormat.Rate(hero.WinRate), hero.Matches < FewMatches,
            StatsFormat.OneDecimal(hero.Kda), StatsFormat.Whole(hero.SoulsPerMinute), StatsFormat.Whole(hero.DamagePerMinute), StatsFormat.Percent(hero.Accuracy),
            screen.ModsOf(info.Name), new RelayCommand(() => screen.ShowHero(hero.HeroId)));
    }

    [RelayCommand]
    private void FindSkins()
    {
        if (Selected is { } hero)
        {
            screen.FindSkins(hero.Name);
        }
    }

    partial void OnSelectedChanged(HeroRow? value)
    {
        if (value is not null)
        {
            _ = LoadDetailAsync(value);
        }
    }

    private async Task LoadDetailAsync(HeroRow hero)
    {
        _detail?.Cancel();
        var current = new CancellationTokenSource();
        _detail = current;
        var info = _assets.HeroOrUnknown(hero.HeroId);
        DetailBackdrop = services.Images.Backdrop(info);
        DetailHead = services.Images.Head(info);
        DetailSummary = RichText.Format(Strings.Stats_HeroSummary, hero.Matches, hero.Wins) + RichText.Plain(" · ") + hero.WinRateText;
        FindSkinsText = Localized.Format(Strings.Stats_FindSkins, hero.Name);
        if (screen.Viewing is not { } account)
        {
            return;
        }

        IsDetailLoading = true;
        try
        {
            var detail = await services.HeroDetail.ExecuteAsync(account, hero.HeroId, screen.SelectedPeriod.Value, screen.SelectedMode.Value, current.Token);
            ClearDetail();
            Fill(detail, hero);
        }
        catch (StatsUnavailableException failure)
        {
            ClearDetail();
            DetailNote = RichText.Plain(StatsTexts.Failure(failure.Reason));
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested)
        {
        }
        finally
        {
            if (_detail == current)
            {
                IsDetailLoading = false;
            }
        }
    }

    private void ClearDetail()
    {
        DetailVersus.Clear();
        DetailItems.Clear();
        GoodAgainst.Clear();
        HardAgainst.Clear();
        DetailNote = RichText.Empty;
        ItemsNote = RichText.Empty;
    }

    private void Fill(HeroDetail detail, HeroRow hero)
    {
        (StatsMetric Metric, string Label, Func<double, string> Format)[] rows =
        [
            (StatsMetric.SoulsPerMinute, Strings.Stats_SoulsPerMinute, StatsFormat.Whole),
            (StatsMetric.DamagePerMinute, Strings.Stats_DamagePerMinute, StatsFormat.Whole),
            (StatsMetric.Accuracy, Strings.Stats_Accuracy, StatsFormat.Percent),
            (StatsMetric.CritRate, Strings.Stats_CritRate, StatsFormat.Percent),
            (StatsMetric.ObjectiveDamagePerMinute, Strings.Stats_ObjectiveDamagePerMinute, StatsFormat.Whole),
        ];
        foreach (var (metric, label, format) in rows)
        {
            if (detail.Mine?.GetValueOrDefault(metric) is { } mine && detail.Everyone?.GetValueOrDefault(metric) is { } everyone)
            {
                var percentile = everyone.PercentileOf(mine.Average);
                DetailVersus.Add(new VersusRow(label, format(mine.Average), Localized.Format(Strings.Stats_MedianShort, format(everyone.P50)), percentile,
                    percentile >= VersusRow.Middle
                        ? Localized.Format(Strings.Stats_MoreThan, StatsFormat.Percent(percentile / 100))
                        : Localized.Format(Strings.Stats_LessThan, StatsFormat.Percent((100 - percentile) / 100)),
                    percentile >= VersusRow.Middle));
            }
        }

        var items = (detail.Items ?? []).OrderByDescending(item => item.Matches).Take(8).ToList();
        foreach (var item in items)
        {
            var info = _assets.Items.GetValueOrDefault(item.ItemId);
            DetailItems.Add(new ItemChip(info?.Name ?? item.ItemId.ToString(CultureInfo.InvariantCulture), services.Images.Of(info?.Image, ThumbnailSpec.Icon),
                Localized.Format(Strings.Stats_InMatches, item.Matches), Faded: false));
        }

        ItemsNote = items.Count == 0
            ? RichText.Plain(Strings.Stats_NoPurchases)
            : RichText.Format(screen.Say(Strings.Stats_ItemsNote, Strings.Stats_ItemsNoteOther), items[0].Matches, hero.Matches);
        var matchups = (detail.Matchups ?? []).Where(matchup => matchup.Matches >= FewMatches).ToList();
        foreach (var matchup in matchups.Where(matchup => matchup.WinRate > 0.5).OrderByDescending(matchup => matchup.WinRate).ThenByDescending(matchup => matchup.Matches).Take(3))
        {
            GoodAgainst.Add(Matchup(matchup));
        }

        foreach (var matchup in matchups.Where(matchup => matchup.WinRate < 0.5).OrderBy(matchup => matchup.WinRate).ThenByDescending(matchup => matchup.Matches).Take(3))
        {
            HardAgainst.Add(Matchup(matchup));
        }

        OnPropertyChanged(nameof(HasGoodAgainst));
        OnPropertyChanged(nameof(HasHardAgainst));
        DetailNote = DetailVersus.Count == 0
            ? RichText.Plain(Strings.Stats_VersusUnavailable)
            : RichText.Format(screen.Say(Strings.Stats_HeroVersusNote, Strings.Stats_HeroVersusNoteOther), hero.Name, StatsFormat.InSentence(DetailVersus.MaxBy(row => row.Position)!.Label));
    }

    private MatchupRow Matchup(HeroMatchup matchup)
    {
        var enemy = _assets.HeroOrUnknown(matchup.EnemyHeroId);
        return new MatchupRow(enemy.Name, services.Images.Head(enemy),
            RichText.Of(Localized.Format(Strings.Stats_WonOf, matchup.Wins, matchup.Matches), matchup.WinRate > 0.5 ? Tone.Good : Tone.Bad));
    }

    private static RichText HeroesNote(List<HeroRecord> heroes, StatsAssets assets, StatsViewModel screen)
    {
        var trusted = heroes.Where(hero => hero.Matches >= 5).ToList();
        if (trusted.Count == 0)
        {
            return RichText.Plain(Strings.Stats_HeroesNoteFew);
        }

        var best = trusted.MaxBy(hero => hero.WinRate)!;
        var most = heroes[0];
        return best.HeroId == most.HeroId
            ? RichText.Format(screen.Say(Strings.Stats_HeroesNoteSame, Strings.Stats_HeroesNoteSameOther), assets.HeroOrUnknown(best.HeroId).Name, StatsFormat.Percent(best.WinRate), best.Matches)
            : RichText.Format(screen.Say(Strings.Stats_HeroesNote, Strings.Stats_HeroesNoteOther), assets.HeroOrUnknown(best.HeroId).Name, StatsFormat.Percent(best.WinRate), best.Matches,
                assets.HeroOrUnknown(most.HeroId).Name);
    }
}

public sealed record GroupCard(string Rate, RichText Detail, IReadOnlyList<bool> Results, string Latest)
{
    public static GroupCard Empty { get; } = new(StatsFormat.Nothing, RichText.Empty, [], "");
}

public sealed partial class StatsPeersPage(StatsServices services, StatsViewModel screen) : ObservableObject
{
    private bool _loaded;

    public ObservableCollection<PeerRow> Mates { get; } = [];

    public ObservableCollection<PeerRow> Rivals { get; } = [];

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial string? Failure { get; private set; }

    [ObservableProperty]
    public partial GroupCard Group { get; private set; } = GroupCard.Empty;

    [ObservableProperty]
    public partial GroupCard Solo { get; private set; } = GroupCard.Empty;

    [ObservableProperty]
    public partial RichText Difference { get; private set; } = RichText.Plain(StatsFormat.Nothing);

    [ObservableProperty]
    public partial RichText GroupNote { get; private set; } = RichText.Empty;

    public string MatesSubtitle => screen.Say(Strings.Stats_SameTeam, Strings.Stats_SameTeamOther);

    public string WithThem => screen.Say(Strings.Stats_WithThem, Strings.Stats_WithThemOther);

    [ObservableProperty]
    public partial RichText MatesNote { get; private set; } = RichText.Empty;

    public string RivalsSubtitle => screen.Say(Strings.Stats_MetMost, Strings.Stats_MetMostOther);

    [ObservableProperty]
    public partial string RivalsNote { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasPeers { get; private set; }

    internal void Reset(bool someoneElse)
    {
        _loaded = false;
        if (someoneElse)
        {
            HasPeers = false;
            Mates.Clear();
            Rivals.Clear();
        }
    }

    internal async Task LoadAsync(CancellationToken cancellationToken)
    {
        if (_loaded || screen.Viewing is not { } account)
        {
            return;
        }

        _loaded = true;
        IsLoading = true;
        Failure = null;
        try
        {
            var peers = await services.Peers.ExecuteAsync(account, screen.SelectedPeriod.Value, screen.SelectedMode.Value, cancellationToken);
            Fill(peers);
        }
        catch (StatsUnavailableException failure)
        {
            _loaded = false;
            Failure = StatsTexts.Failure(failure.Reason);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _loaded = false;
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void Fill(PeersView peers)
    {
        var period = screen.Data?.Period;
        var periodRate = period?.WinRate ?? 0;
        if (peers.InGroup is { } group && peers.Solo is { } solo)
        {
            var oneSided = group.Count == 0 || solo.Count == 0;
            var difference = group.WinRate - solo.WinRate;
            Group = Card(group);
            Solo = Card(solo);
            Difference = oneSided ? RichText.Plain(StatsFormat.Nothing) : StatsFormat.WithSign(difference, StatsFormat.Points);
            GroupNote = oneSided
                ? RichText.Plain(Strings.Stats_GroupNoteOneSided)
                : RichText.Format(difference >= 0
                    ? screen.Say(Strings.Stats_GroupNoteBetter, Strings.Stats_GroupNoteBetterOther)
                    : screen.Say(Strings.Stats_GroupNoteWorse, Strings.Stats_GroupNoteWorseOther), StatsFormat.Whole(Math.Abs(difference) * 100));
        }
        else
        {
            Group = Solo = GroupCard.Empty;
            Difference = RichText.Plain(StatsFormat.Nothing);
            GroupNote = RichText.Plain(Strings.Stats_SectionUnavailable);
        }

        OnPropertyChanged(nameof(MatesSubtitle));
        OnPropertyChanged(nameof(WithThem));
        OnPropertyChanged(nameof(RivalsSubtitle));

        Mates.Clear();
        foreach (var mate in peers.Mates ?? [])
        {
            Mates.Add(Row(mate, screen, periodRate, period));
        }

        Rivals.Clear();
        foreach (var rival in peers.Rivals ?? [])
        {
            Rivals.Add(Rival(rival));
        }

        MatesNote = peers.Mates is null ? RichText.Plain(Strings.Stats_SectionUnavailable)
            : Mates.Count == 0 ? RichText.Plain(Strings.Stats_NoMates)
            : MatesText(peers.Mates, periodRate, screen);
        RivalsNote = peers.Rivals is null ? Strings.Stats_SectionUnavailable : Rivals.Count == 0 ? Strings.Stats_NoRivals : Strings.Stats_RivalsNote;
        HasPeers = true;
    }

    private static GroupCard Card(MatchHistory history)
    {
        var last = history.Latest(20).Select(match => match.Won).ToList();
        return new(
            history.Count == 0 ? StatsFormat.Nothing : StatsFormat.Percent(history.WinRate),
            RichText.Format(Strings.Stats_PeriodSummaryShort, Formats.Count(history.Count), RichText.Of(Formats.Count(history.Wins), Tone.Good),
                RichText.Of(Formats.Count(history.Losses), Tone.Bad)),
            last,
            Localized.Format(Strings.Stats_Last20, last.Count(won => won), last.Count(won => !won)));
    }

    internal static PeerRow Row(NamedPeer mate, StatsViewModel screen, double periodRate, MatchHistory? period = null)
    {
        var peer = mate.Peer;
        var without = periodRate;
        if (period is { Count: > 0 })
        {
            var shared = peer.MatchIds.ToHashSet();
            var rest = period.Matches.Where(match => !shared.Contains(match.MatchId)).ToList();
            without = rest.Count == 0 ? periodRate : rest.Count(match => match.Won) / (double)rest.Count;
        }

        var name = mate.Card?.Name ?? peer.Account.ToString();
        return new PeerRow(name, Formats.Initials(name), screen.Services.Images.Of(mate.Card?.Avatar, ThumbnailSpec.Icon),
            Localized.Format(Strings.Stats_Together, peer.Matches), peer.WinRate, StatsFormat.Rate(peer.WinRate), PeerRow.Position(peer.WinRate),
            PeerRow.Position(without), StatsFormat.WithSign(peer.WinRate - without, StatsFormat.Points), [], peer.Matches < 5, new RelayCommand(() => screen.OpenPlayer(peer.Account)));
    }

    private PeerRow Rival(NamedPeer rival)
    {
        var peer = rival.Peer;
        var name = rival.Card?.Name ?? peer.Account.ToString();
        var results = Enumerable.Repeat(true, peer.Wins).Concat(Enumerable.Repeat(false, peer.Matches - peer.Wins)).ToList();
        var few = peer.Matches < 5;
        var met = Localized.Format(Strings.Stats_Met, peer.Matches);
        return new PeerRow(name, Formats.Initials(name), services.Images.Of(rival.Card?.Avatar, ThumbnailSpec.Icon),
            few ? string.Join(" · ", met, Strings.Stats_FewMatches) : met, peer.WinRate, StatsFormat.Rate(peer.WinRate), double.NaN, double.NaN, null, results, few,
            new RelayCommand(() => screen.OpenPlayer(peer.Account)));
    }

    private static RichText MatesText(IReadOnlyList<NamedPeer> mates, double periodRate, StatsViewModel screen)
    {
        var trusted = mates.Where(mate => mate.Peer.Matches >= 5).ToList();
        var best = trusted.MaxBy(mate => mate.Peer.WinRate);
        var most = mates.Count == 0 ? null : mates.MaxBy(mate => mate.Peer.Matches);
        return best is null || most is null
            ? RichText.Plain(screen.Say(Strings.Stats_MatesNoteNone, Strings.Stats_MatesNoteNoneOther))
            : RichText.Format(screen.Say(Strings.Stats_PeersNote, Strings.Stats_PeersNoteOther), best.Card?.Name ?? best.Peer.Account.ToString(),
                RichText.Of(StatsFormat.Percent(best.Peer.WinRate), Tone.Good),
                most.Card?.Name ?? most.Peer.Account.ToString(), most.Peer.Matches, StatsFormat.Percent(periodRate));
    }
}
