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

    public ObservableCollection<StatsChoice<int>> HeroOptions { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeroText), nameof(HasHero))]
    public partial StatsChoice<int>? Hero { get; set; }

    public string HeroText => Hero?.Text ?? Strings.Filters_AllHeroes;

    public bool HasHero => Hero is { Value: not 0 };

    public ObservableCollection<MatchDay> Days { get; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<bool> Strip { get; private set; } = [];

    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    [ObservableProperty]
    public partial string StripNote { get; private set; } = "";

    [ObservableProperty]
    public partial string Shown { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasMore { get; private set; }

    public bool IsEmpty => _period is { Count: 0 };

    internal void Build(StatsOverview data)
    {
        _period = data.Period;
        _assets = data.Assets;
        _shown = PageSize;
        Filter ??= Filters[0];
        var chosen = Hero?.Value ?? 0;
        HeroOptions.Clear();
        HeroOptions.Add(new(0, Strings.Filters_AllHeroes));
        foreach (var hero in data.Period.Matches.Select(match => data.Assets.HeroOrUnknown(match.HeroId)).DistinctBy(hero => hero.Id)
            .OrderBy(hero => hero.Name, StringComparer.CurrentCulture))
        {
            HeroOptions.Add(new(hero.Id, hero.Name));
        }

        Hero = HeroOptions.FirstOrDefault(option => option.Value == chosen) ?? HeroOptions[0];
        Strip = data.Period.Latest(data.Period.Count).Select(match => match.Won).ToList();
        Summary = Localized.Format(Strings.Stats_PeriodSummary, data.Period.Count, data.Period.Wins, data.Period.Losses, StatsFormat.Percent(data.Period.WinRate));
        StripNote = StripText(data.Period);
        Refresh();
        OnPropertyChanged(nameof(IsEmpty));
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

    partial void OnHeroChanged(StatsChoice<int>? value)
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
        var matches = _period.Matches.Where(match => (!HasHero || match.HeroId == Hero!.Value) && Filter?.Value switch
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
            Days.Add(new MatchDay(Formats.LongDate(day.First().Start), Localized.Format(Strings.Stats_DaySummary, wins, rows.Count - wins),
                rows.AsEnumerable().Reverse().Select(row => row.Won).ToList(), rows));
        }

        HasMore = matches.Count > visible.Count;
        Shown = Localized.Format(Strings.Stats_Showing, visible.Count, matches.Count);
    }

    internal static MatchRow Row(MatchRecord match, StatsAssets assets, StatsImages images, StatsViewModel screen, double averageSoulsPerMinute, bool isBest,
        bool showsDay = false)
    {
        var hero = assets.HeroOrUnknown(match.HeroId);
        var versus = averageSoulsPerMinute <= 0 ? 50 : Math.Clamp(50 + ((match.SoulsPerMinute - averageSoulsPerMinute) / averageSoulsPerMinute * 100), 0, 100);
        return new MatchRow(
            match.MatchId,
            match.Won,
            hero.Name,
            images.Head(hero),
            Localized.Format(Strings.Stats_MatchContext, Mode(match.Mode), match.HeroLevel),
            match.Won ? Strings.Stats_Win : Strings.Stats_Loss,
            StatsFormat.Clock(match.Duration),
            StatsFormat.Kda(match.Kills, match.Deaths, match.Assists),
            Localized.Format(Strings.Stats_KdaRatio, StatsFormat.OneDecimal(match.Kda)),
            StatsFormat.Thousands(match.Souls),
            Localized.Format(Strings.Stats_LastHitsDenies, match.LastHits, match.Denies),
            Formats.Time(match.Start),
            showsDay ? Formats.Date(match.Start) : Localized.Format(Strings.Stats_MatchHeaderContext, Mode(match.Mode), Formats.Time(match.Start)),
            versus,
            Localized.Format(Strings.Stats_SoulsPerMinuteValue, StatsFormat.Whole(match.SoulsPerMinute)),
            isBest,
            new RelayCommand(() => screen.OpenMatch(match.MatchId)));
    }

    internal static string Mode(MatchMode mode) => mode == MatchMode.Ranked ? Strings.Stats_ModeRanked : Strings.Stats_ModeNormal;

    private static string StripText(MatchHistory period)
    {
        if (period.Count == 0)
        {
            return Strings.Stats_NoMatchesInPeriod;
        }

        var best = period.Matches.GroupBy(match => match.Start.ToLocalTime().Date).Where(day => day.Count() >= 3)
            .MaxBy(day => day.Count(match => match.Won) / (double)day.Count());
        return best is null
            ? Localized.Format(Strings.Stats_StripNoteStreak, period.BestWinStreak)
            : Localized.Format(Strings.Stats_StripNote, Formats.LongDate(best.First().Start), best.Count(match => match.Won), best.Count(), period.BestWinStreak);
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
    public partial string Note { get; private set; } = "";

    [ObservableProperty]
    public partial ThumbnailSource? DetailBackdrop { get; private set; }

    [ObservableProperty]
    public partial ThumbnailSource? DetailPortrait { get; private set; }

    [ObservableProperty]
    public partial string DetailSummary { get; private set; } = "";

    public ObservableCollection<VersusRow> DetailVersus { get; } = [];

    public ObservableCollection<ItemChip> DetailItems { get; } = [];

    public ObservableCollection<MatchupRow> GoodAgainst { get; } = [];

    public ObservableCollection<MatchupRow> HardAgainst { get; } = [];

    public bool HasGoodAgainst => GoodAgainst.Count > 0;

    public bool HasHardAgainst => HardAgainst.Count > 0;

    [ObservableProperty]
    public partial string DetailNote { get; private set; } = "";

    [ObservableProperty]
    public partial string ItemsNote { get; private set; } = "";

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
        var most = heroes.Count == 0 ? 1 : heroes[0].Matches;
        foreach (var hero in heroes)
        {
            Rows.Add(Row(hero, data.Assets, services.Images, most, screen));
        }

        Title = Localized.Format(Strings.Stats_HeroesPlayed, heroes.Count);
        Note = data.Heroes is null ? Strings.Stats_SectionUnavailable : HeroesNote(heroes, data.Assets);
        OnPropertyChanged(nameof(IsEmpty));
        Selected = Rows.FirstOrDefault();
    }

    internal static HeroRow Row(HeroRecord hero, StatsAssets assets, StatsImages images, int mostMatches, StatsViewModel screen)
    {
        var info = assets.HeroOrUnknown(hero.HeroId);
        return new HeroRow(hero.HeroId, info.Name, images.Head(info), hero.Matches < FewMatches ? Strings.Stats_FewMatches : Localized.Format(Strings.Stats_PlayedTime, StatsFormat.Played(hero.TimePlayed)),
            hero.Matches, hero.Matches / (double)Math.Max(1, mostMatches), hero.WinRate, StatsFormat.Percent(hero.WinRate), hero.Matches < FewMatches,
            StatsFormat.OneDecimal(hero.Kda), StatsFormat.Whole(hero.SoulsPerMinute), StatsFormat.Whole(hero.DamagePerMinute), StatsFormat.Percent(hero.Accuracy),
            screen.ModsOf(info.Name));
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
        DetailPortrait = services.Images.Portrait(info);
        DetailSummary = Localized.Format(Strings.Stats_HeroSummary, hero.Matches, hero.WinRateText, hero.Played);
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
            DetailNote = StatsTexts.Failure(failure.Reason);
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
        DetailNote = "";
        ItemsNote = "";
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
                    Localized.Format(Strings.Stats_MoreThan, StatsFormat.Whole(percentile))));
            }
        }

        var items = (detail.Items ?? []).OrderByDescending(item => item.Matches).Take(8).ToList();
        foreach (var item in items)
        {
            var info = _assets.Items.GetValueOrDefault(item.ItemId);
            DetailItems.Add(new ItemChip(info?.Name ?? item.ItemId.ToString(CultureInfo.InvariantCulture), services.Images.Of(info?.Image, ThumbnailSpec.Icon),
                Localized.Format(Strings.Stats_InMatches, item.Matches), Faded: false));
        }

        ItemsNote = items.Count == 0 ? Strings.Stats_NoPurchases : Localized.Format(Strings.Stats_ItemsNote, items[0].Matches, hero.Matches);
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
            ? Strings.Stats_VersusUnavailable
            : Localized.Format(Strings.Stats_HeroVersusNote, hero.Name, StatsFormat.InSentence(DetailVersus.MaxBy(row => row.Position)!.Label));
    }

    private MatchupRow Matchup(HeroMatchup matchup)
    {
        var enemy = _assets.HeroOrUnknown(matchup.EnemyHeroId);
        return new MatchupRow(enemy.Name, services.Images.Head(enemy), Localized.Format(Strings.Stats_WonOf, matchup.Wins, matchup.Matches), matchup.WinRate);
    }

    private static string HeroesNote(List<HeroRecord> heroes, StatsAssets assets)
    {
        var trusted = heroes.Where(hero => hero.Matches >= 5).ToList();
        if (trusted.Count == 0)
        {
            return Strings.Stats_HeroesNoteFew;
        }

        var best = trusted.MaxBy(hero => hero.WinRate)!;
        var most = heroes[0];
        return best.HeroId == most.HeroId
            ? Localized.Format(Strings.Stats_HeroesNoteSame, assets.HeroOrUnknown(best.HeroId).Name, StatsFormat.Percent(best.WinRate), best.Matches)
            : Localized.Format(Strings.Stats_HeroesNote, assets.HeroOrUnknown(best.HeroId).Name, StatsFormat.Percent(best.WinRate), best.Matches,
                assets.HeroOrUnknown(most.HeroId).Name);
    }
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
    public partial string GroupRate { get; private set; } = "";

    [ObservableProperty]
    public partial double GroupFraction { get; private set; }

    [ObservableProperty]
    public partial string GroupDetail { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<bool> GroupResults { get; private set; } = [];

    [ObservableProperty]
    public partial string SoloRate { get; private set; } = "";

    [ObservableProperty]
    public partial double SoloFraction { get; private set; }

    [ObservableProperty]
    public partial string SoloDetail { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<bool> SoloResults { get; private set; } = [];

    [ObservableProperty]
    public partial string GroupNote { get; private set; } = "";

    [ObservableProperty]
    public partial string MatesNote { get; private set; } = "";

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
            (GroupRate, GroupFraction, GroupDetail, GroupResults) = Card(group);
            (SoloRate, SoloFraction, SoloDetail, SoloResults) = Card(solo);
            GroupNote = group.Count == 0 || solo.Count == 0
                ? Strings.Stats_GroupNoteOneSided
                : Localized.Format(group.WinRate >= solo.WinRate ? Strings.Stats_GroupNoteBetter : Strings.Stats_GroupNoteWorse,
                    StatsFormat.Whole(Math.Abs(group.WinRate - solo.WinRate) * 100));
        }
        else
        {
            GroupNote = Strings.Stats_SectionUnavailable;
        }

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

        MatesNote = peers.Mates is null ? Strings.Stats_SectionUnavailable : Mates.Count == 0 ? Strings.Stats_NoMates : MatesText(peers.Mates, periodRate);
        RivalsNote = peers.Rivals is null ? Strings.Stats_SectionUnavailable : Rivals.Count == 0 ? Strings.Stats_NoRivals : Strings.Stats_RivalsNote;
        HasPeers = true;
    }

    private static (string, double, string, IReadOnlyList<bool>) Card(MatchHistory history) => (
        history.Count == 0 ? StatsFormat.Nothing : StatsFormat.Percent(history.WinRate),
        history.WinRate,
        Localized.Format(Strings.Stats_PeriodSummaryShort, history.Count, history.Wins, history.Losses),
        history.Latest(20).Select(match => match.Won).ToList());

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
        var difference = (peer.WinRate - without) * 100;
        return new PeerRow(name, Formats.Initials(name), screen.Services.Images.Of(mate.Card?.Avatar, ThumbnailSpec.Icon),
            Localized.Format(Strings.Stats_Together, peer.Matches), peer.Matches, StatsFormat.Percent(peer.WinRate), peer.WinRate * 100, without * 100,
            Localized.Format(Strings.Stats_DifferencePoints, (difference >= 0 ? "+" : "−") + StatsFormat.Whole(Math.Abs(difference))),
            [], peer.Matches < 5, new RelayCommand(() => screen.OpenPlayer(peer.Account)));
    }

    private PeerRow Rival(NamedPeer rival)
    {
        var peer = rival.Peer;
        var name = rival.Card?.Name ?? peer.Account.ToString();
        var results = Enumerable.Repeat(true, peer.Wins).Concat(Enumerable.Repeat(false, peer.Matches - peer.Wins)).ToList();
        return new PeerRow(name, Formats.Initials(name), services.Images.Of(rival.Card?.Avatar, ThumbnailSpec.Icon), Localized.Format(Strings.Stats_Met, peer.Matches),
            peer.Matches, StatsFormat.Percent(peer.WinRate), peer.WinRate * 100, double.NaN, "", results, peer.Matches < 5,
            new RelayCommand(() => screen.OpenPlayer(peer.Account)));
    }

    private static string MatesText(IReadOnlyList<NamedPeer> mates, double periodRate)
    {
        var trusted = mates.Where(mate => mate.Peer.Matches >= 5).ToList();
        var best = trusted.MaxBy(mate => mate.Peer.WinRate);
        var most = mates.Count == 0 ? null : mates.MaxBy(mate => mate.Peer.Matches);
        return best is null || most is null
            ? Strings.Stats_MatesNoteNone
            : Localized.Format(Strings.Stats_PeersNote, best.Card?.Name ?? best.Peer.Account.ToString(), StatsFormat.Percent(best.Peer.WinRate),
                most.Card?.Name ?? most.Peer.Account.ToString(), most.Peer.Matches, StatsFormat.Percent(periodRate));
    }
}
