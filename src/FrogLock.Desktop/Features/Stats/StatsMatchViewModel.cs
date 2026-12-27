using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Inspection.Media;
using FrogLock.Core.Stats;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Controls.Charts;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;

namespace FrogLock.Desktop.Features.Stats;

public sealed partial class StatsMatchViewModel(long matchId, SteamAccountId account, SteamAccountId? self, ReadMatch read, ReadAbilities abilities,
    StatsImages images, INavigator navigator) : ScreenViewModel
{
    private const string SpacedTriple = "{0} / {1} / {2}";

    private bool _loaded;
    private CancellationToken _loads;
    private MatchView? _view;
    private MatchPlayer? _me;
    private IReadOnlyList<LeadPoint> _lead = [];
    private IReadOnlyList<ChartTag> _leadTags = [];
    private RichText _leadSummary = RichText.Empty;

    private bool IsOwn => self == account;

    public string MatchNumber => StatsFormat.MatchNumber(matchId);

    public long MatchId => matchId;

    [ObservableProperty]
    public partial bool IsLoading { get; private set; } = true;

    [ObservableProperty]
    public partial string? Failure { get; private set; }

    [ObservableProperty]
    public partial bool IsReady { get; private set; }

    [ObservableProperty]
    public partial string Breadcrumb { get; private set; } = "";

    [ObservableProperty]
    public partial string? Context { get; private set; }

    [ObservableProperty]
    public partial bool HasProfile { get; private set; }

    [ObservableProperty]
    public partial string Hero { get; private set; } = "";

    [ObservableProperty]
    public partial RichText Line { get; private set; } = RichText.Empty;

    [ObservableProperty]
    public partial ThumbnailSource? Head { get; private set; }

    [ObservableProperty]
    public partial ThumbnailSource? Backdrop { get; private set; }

    public ObservableCollection<RichFigure> Figures { get; } = [];

    public ObservableCollection<StatsChoice<MatchChart>> Charts { get; } = [];

    [ObservableProperty]
    public partial StatsChoice<MatchChart>? SelectedChart { get; set; }

    [ObservableProperty]
    public partial bool IsLeadChart { get; private set; } = true;

    [ObservableProperty]
    public partial bool IsLeadBlue { get; private set; }

    [ObservableProperty]
    public partial bool IsLeadOrange { get; private set; }

    [ObservableProperty]
    public partial MatchTeam? Ours { get; private set; }

    [ObservableProperty]
    public partial MatchTeam? Theirs { get; private set; }

    [ObservableProperty]
    public partial string OursLegend { get; private set; } = "";

    [ObservableProperty]
    public partial string AverageLegend { get; private set; } = "";

    [ObservableProperty]
    public partial string OursAhead { get; private set; } = "";

    [ObservableProperty]
    public partial string TheirsAhead { get; private set; } = "";

    [ObservableProperty]
    public partial double Duration { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<LeadPoint> Points { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<LeadPoint>? Average { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<ChartTag> Tags { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartSpan> Dead { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartMark>? BossLines { get; private set; }

    [ObservableProperty]
    public partial RichText ChartSummary { get; private set; } = RichText.Empty;

    [ObservableProperty]
    public partial RichText LeadNote { get; private set; } = RichText.Empty;

    [ObservableProperty]
    public partial bool HasLead { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<ObjectiveMark> Objectives { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<double> OurKills { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<double> TheirKills { get; private set; } = [];

    [ObservableProperty]
    public partial int? Minute { get; set; }

    [ObservableProperty]
    public partial MatchMinute? MinuteSummary { get; private set; }

    public string EventsLabel => Say(Strings.Stats_You, Strings.Stats_ThisProfile);

    public string EventsName => Say(Strings.Stats_MarksName, Strings.Stats_MarksNameOther);

    public ObservableCollection<MatchEvent> Events { get; } = [];

    [ObservableProperty]
    public partial MatchEvent? SelectedEvent { get; set; }

    public IReadOnlyList<ObjectiveLegend> ObjectiveKinds { get; } =
    [
        new(ObjectiveKind.Guardian, Strings.Stats_Guardian),
        new(ObjectiveKind.Walker, Strings.Stats_Walker),
        new(ObjectiveKind.BaseGuardian, Strings.Stats_BaseGuardian),
        new(ObjectiveKind.Shrine, Strings.Stats_Shrine),
        new(ObjectiveKind.Patron, Strings.Stats_Patron),
        new(null, Strings.Stats_MidBossLine),
    ];

    [ObservableProperty]
    public partial string TakenByOurs { get; private set; } = "";

    [ObservableProperty]
    public partial string TakenByTheirs { get; private set; } = "";

    public string KillLegend => Say(Strings.Stats_KillAbove, Strings.Stats_KillAboveOther);

    public string DeathLegend => Say(Strings.Stats_DeathBelow, Strings.Stats_DeathBelowOther);

    public string PlacesTitle => Say(Strings.Stats_WherePlaced, Strings.Stats_WherePlacedOther);

    [ObservableProperty]
    public partial string PlacesHint { get; private set; } = "";

    public ObservableCollection<PlaceRow> Places { get; } = [];

    public IReadOnlyList<StatsChoice<ScoreView>> ScoreViews { get; } =
    [
        new(ScoreView.Summary, Strings.Stats_TabOverview),
        new(ScoreView.Combat, Strings.Stats_Combat),
        new(ScoreView.Economy, Strings.Stats_Economy),
    ];

    [ObservableProperty]
    public partial StatsChoice<ScoreView>? SelectedScore { get; set; }

    public ObservableCollection<ScoreTeam> Teams { get; } = [];

    private IEnumerable<ScoreRow> Rows => Teams.SelectMany(team => team.Players);

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        if (!_loaded)
        {
            _ = LoadAsync(loads);
        }
        else if (Rows.FirstOrDefault(row => row.IsOpen) is { Detail: { Abilities: null } detail } open)
        {
            _ = LoadAbilitiesAsync(open.Player, open.Team, detail);
        }
    }

    [RelayCommand]
    private void Back() => navigator.Leave();

    [RelayCommand]
    private Task RetryAsync() => LoadAsync(_loads);

    partial void OnSelectedChartChanged(StatsChoice<MatchChart>? value) => ShowChart();

    partial void OnSelectedScoreChanged(StatsChoice<ScoreView>? value) => ShowScore();

    partial void OnMinuteChanged(int? value) => MinuteSummary = value is { } minute && Ours is not null ? MinuteOf(minute) : null;

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        IsLoading = true;
        Failure = null;
        try
        {
            Fill(await read.ExecuteAsync(matchId, cancellationToken));
            _loaded = true;
            IsReady = true;
        }
        catch (StatsUnavailableException failure)
        {
            Failure = StatsTexts.Failure(failure.Reason);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void Fill(MatchView view)
    {
        _view = view;
        var detail = view.Detail;
        _me = detail.PlayerOf(account);
        HasProfile = _me is not null;
        Breadcrumb = Localized.Format(Strings.Stats_MatchBreadcrumb, Formats.LongDate(detail.Start), Formats.Time(detail.Start));
        Context = _me is null ? Localized.Format(Strings.Stats_MatchHeaderContext, StatsMatchesPage.Mode(detail.Mode), StatsFormat.Clock(detail.Duration)) : null;
        Duration = detail.Duration.TotalSeconds;
        var ours = _me?.Team ?? detail.WinningTeam;
        Ours = TeamOf(view.Teams, ours, 1);
        Theirs = TeamOf(view.Teams, 1 - ours, 2);
        OursLegend = _me is null ? Ours.Name : Localized.Format(Say(Strings.Stats_LegendYourTeam, Strings.Stats_LegendYourTeamOther), Ours.Name);
        AverageLegend = Localized.Format(Strings.Stats_AverageOf, detail.Players.Count);
        OursAhead = "▲ " + Localized.Format(Strings.Stats_TeamAhead, Ours.Name);
        TheirsAhead = "▼ " + Localized.Format(Strings.Stats_TeamAhead, Theirs.Name);
        TakenByOurs = Localized.Format(Strings.Stats_TakenBy, Ours.Name);
        TakenByTheirs = Localized.Format(Strings.Stats_TakenBy, Theirs.Name);

        FillHeader(detail, view.Assets);
        FillLead(detail);
        FillLanes(detail);
        FillPlaces(detail);
        FillScore(view);
    }

    private static MatchTeam TeamOf(TeamNames? names, int team, int position)
    {
        var isBlue = team != MatchDetail.AmberTeam;
        return new MatchTeam(team, names is null ? Localized.Format(Strings.Stats_TeamNumber, position) : isBlue ? names.Sapphire : names.Amber, isBlue);
    }

    private void FillHeader(MatchDetail detail, StatsAssets assets)
    {
        Figures.Clear();
        if (_me is not { } me)
        {
            return;
        }

        var hero = assets.HeroOrUnknown(me.HeroId);
        var won = detail.WinningTeam == me.Team;
        Hero = hero.Name;
        Head = images.Head(hero);
        Backdrop = images.Backdrop(hero);
        Line = RichText.Format(Strings.Stats_MatchLine, RichText.Plain(StatsMatchesPage.Mode(detail.Mode)), StatsFormat.Clock(detail.Duration), me.Level,
            RichText.Of(won ? Strings.Stats_Win : Strings.Stats_Loss, won ? Tone.Win : Tone.Loss));
        Figures.Add(new(KdaOf(me, SpacedTriple), RichText.Format(Strings.Stats_KdaFigure, StatsFormat.OneDecimal(me.Kda))));
        Add(StatsFormat.Whole(me.Souls), Strings.Stats_Souls);
        Add(StatsFormat.Whole(me.HeroDamage), Strings.Stats_HeroDamage);
        Figures.Add(new(RichText.Format(Strings.Stats_Pair, me.LastHits, me.Denies), RichText.Plain(Strings.Stats_LastHitsAndDenies)));
        Add(StatsFormat.Whole(me.ObjectiveDamage), Strings.Stats_ObjectiveDamage);
        Add(StatsFormat.Whole(me.Healing), Strings.Stats_Healing);

        void Add(string value, string label) => Figures.Add(new(RichText.Of(value, Tone.Strong), RichText.Plain(label)));
    }

    private void FillLead(MatchDetail detail)
    {
        var lead = detail.SoulLead(Ours!.Number);
        HasLead = lead.Count > 1;
        _lead = lead.Select(point => new LeadPoint(point.At.TotalSeconds, point.Lead)).ToList();
        _leadTags = HasLead ? LeadTags(lead) : [];
        _leadSummary = LeadText(lead, detail);
        LeadNote = HasLead ? LeadNoteText(lead, detail.Duration) : RichText.Plain(Strings.Stats_LeadUnavailable);

        Charts.Clear();
        Charts.Add(new(MatchChart.SoulLead, Strings.Stats_SoulLead));
        if (_me is { Samples.Count: > 0 })
        {
            Charts.Add(new(MatchChart.Souls, Say(Strings.Stats_YourSouls, Strings.Stats_YourSoulsOther)));
            Charts.Add(new(MatchChart.Damage, Say(Strings.Stats_YourDamage, Strings.Stats_YourDamageOther)));
        }

        SelectedChart = Charts[0];
        ShowChart();
    }

    private void ShowChart()
    {
        if (_view is not { Detail: var detail } || Ours is null || SelectedChart is not { Value: var chart })
        {
            return;
        }

        IsLeadChart = chart == MatchChart.SoulLead;
        IsLeadBlue = IsLeadChart && Ours.IsBlue;
        IsLeadOrange = IsLeadChart && Ours.IsOrange;
        BossLines = IsLeadChart ? detail.MidBosses.Select(boss => new ChartMark(boss.At.TotalSeconds, boss.Team == Ours.Number)).ToList() : null;
        if (IsLeadChart || _me is not { } me)
        {
            (Points, Average, Tags, ChartSummary) = (_lead, null, _leadTags, _leadSummary);
            return;
        }

        Func<MatchSample, double> value = chart == MatchChart.Souls ? sample => sample.Souls : sample => sample.Damage;
        var average = detail.AverageOverTime(value);
        Points = [new LeadPoint(0, 0), .. me.Samples.Select(sample => new LeadPoint(sample.At.TotalSeconds, value(sample)))];
        Average = average.Select(point => new LeadPoint(point.At.TotalSeconds, point.Value)).ToList();
        Tags = [];
        ChartSummary = RichText.Format(Strings.Stats_OwnSummary, StatsFormat.Whole(value(me.Samples[^1])), detail.Players.Count, StatsFormat.Whole(average[^1].Value));
    }

    private static List<ChartTag> LeadTags(IReadOnlyList<(TimeSpan At, int Lead)> lead)
    {
        var tags = new List<ChartTag>();
        var (best, worst, last) = (lead.MaxBy(point => point.Lead), lead.MinBy(point => point.Lead), lead[^1]);
        foreach (var peak in new[] { best, worst }.Where(peak => peak.Lead != 0))
        {
            tags.Add(new(peak.At.TotalSeconds, peak.Lead, Localized.Format(Strings.Stats_LeadPeak, Gain(peak.Lead), StatsFormat.Clock(peak.At))));
        }

        if (last != best && last != worst)
        {
            tags.Add(new(last.At.TotalSeconds, last.Lead, Localized.Format(Strings.Stats_LeadEnd, Gain(last.Lead))));
        }

        return tags;

        static string Gain(int value) => value == 0 ? "0" : "+" + StatsFormat.Thousands(Math.Abs(value));
    }

    private RichText LeadText(IReadOnlyList<(TimeSpan At, int Lead)> lead, MatchDetail detail)
    {
        var (ours, theirs) = (Ours!, Theirs!);
        double ahead = 0;
        for (var i = 1; i < lead.Count; i++)
        {
            if (lead[i].Lead > 0)
            {
                ahead += (lead[i].At - lead[i - 1].At).TotalSeconds;
            }
        }

        var share = detail.Duration.TotalSeconds <= 0 ? 0 : ahead / detail.Duration.TotalSeconds;
        var summary = RichText.Format(Strings.Stats_LeadSummary, StatsFormat.Percent(share),
            RichText.Of(Formats.Count(KillsOf(detail, ours)), ours.Tone), RichText.Of(Formats.Count(KillsOf(detail, theirs)), theirs.Tone),
            RichText.Of(Formats.Count(TakenBy(detail, ours)), ours.Tone), RichText.Of(Formats.Count(TakenBy(detail, theirs)), theirs.Tone));
        var worst = lead.MinBy(point => point.Lead);
        return worst.Lead >= 0
            ? summary
            : summary + RichText.Plain(" · ") + RichText.Format(Strings.Stats_LeadFurthest, RichText.Of(StatsFormat.Thousands(worst.Lead), theirs.Tone), StatsFormat.Clock(worst.At));
    }

    private RichText LeadNoteText(IReadOnlyList<(TimeSpan At, int Lead)> lead, TimeSpan duration)
    {
        var team = RichText.Of(Ours!.Name, Ours.Tone);
        var last = lead[^1].Lead;
        var lastBehind = lead.LastOrDefault(point => point.Lead < 0);
        return last >= 0 && lastBehind.At > TimeSpan.Zero
            ? RichText.Format(Strings.Stats_LeadNoteComeback, team, StatsFormat.Clock(lastBehind.At), StatsFormat.Thousands(last), StatsFormat.Played(duration - lastBehind.At))
            : last >= 0
                ? RichText.Format(Strings.Stats_LeadNoteAhead, team, StatsFormat.Thousands(last))
                : RichText.Format(Strings.Stats_LeadNoteBehind, team, StatsFormat.Thousands(-last));
    }

    private void FillLanes(MatchDetail detail)
    {
        var (ours, theirs) = (Ours!, Theirs!);
        MatchTeam Taker(int team) => team == ours.Number ? ours : theirs;
        ObjectiveMark Mark(TimeSpan at, ObjectiveKind? kind, MatchTeam taker) => new(at.TotalSeconds, taker == ours ? 0 : 1, kind, taker.IsBlue,
            $"{StatsFormat.Clock(at)}: {ObjectiveName(kind)}. {Localized.Format(Strings.Stats_TakenBy, taker.Name)}",
            RichText.Of(ObjectiveName(kind), Tone.Strong) + RichText.Plain(" · ") + RichText.Format(Strings.Stats_TakenBy, RichText.Of(taker.Name, taker.Tone)));

        Objectives = detail.Objectives.Where(objective => objective.Kind != ObjectiveKind.Other)
            .Select(objective => Mark(objective.At, objective.Kind, Taker(1 - objective.OwnerTeam)))
            .Concat(detail.MidBosses.Select(boss => Mark(boss.At, null, Taker(boss.Team))))
            .OrderBy(mark => mark.Seconds).ToList();
        OurKills = detail.KillTimes(ours.Number).Select(at => at.TotalSeconds).ToList();
        TheirKills = detail.KillTimes(theirs.Number).Select(at => at.TotalSeconds).ToList();

        Events.Clear();
        Dead = [];
        if (_me is not { } me)
        {
            return;
        }

        Dead = me.DeathsDetail.Select(death => new ChartSpan(death.At.TotalSeconds, (death.At + death.Respawn).TotalSeconds)).ToList();
        var rivals = detail.Players.Where(player => player.Team != me.Team).ToList();
        var kills = rivals.SelectMany(rival => rival.DeathsDetail.Where(death => death.KillerHeroId == me.HeroId).Select(death => (death.At, Rival: (MatchPlayer?)rival, IsKill: true)));
        var deaths = me.DeathsDetail.Select(death => (death.At, Rival: rivals.Find(rival => rival.HeroId == death.KillerHeroId), IsKill: false));
        foreach (var (at, rival, isKill) in kills.Concat(deaths).OrderBy(happened => happened.At))
        {
            Events.Add(EventOf(detail, me, at, rival, isKill));
        }

        SelectedEvent = Events.FirstOrDefault();
    }

    private MatchMinute MinuteOf(int minute)
    {
        var (ours, theirs) = (Ours!, Theirs!);
        bool IsIn(double seconds) => Timeline.Minute(seconds, Duration) == minute;
        RichText Kills(IReadOnlyList<double> kills, MatchTeam team) => RichText.Of(Formats.Count(kills.Count(IsIn)), team.Tone);

        var (from, to) = (minute * 60d, Math.Min(Duration, (minute + 1) * 60d));
        var kills = RichText.Of(ours.Name, ours.Tone) + RichText.Plain(" ") + Kills(OurKills, ours) + RichText.Plain(" – ")
            + Kills(TheirKills, theirs) + RichText.Plain(" ") + RichText.Of(theirs.Name, theirs.Tone);
        return new MatchMinute((from + to) / 2, $"{StatsFormat.Clock(TimeSpan.FromSeconds(from))} – {StatsFormat.Clock(TimeSpan.FromSeconds(to))}", kills,
            Objectives.Where(objective => IsIn(objective.Seconds)).ToList(), LeadBefore(TimeSpan.FromSeconds(to)));
    }

    private MatchEvent EventOf(MatchDetail detail, MatchPlayer me, TimeSpan at, MatchPlayer? rival, bool isKill)
    {
        var assets = _view!.Assets;
        var myName = NameOf(me);
        var what = rival is null
            ? Say(RichText.Plain(Strings.Stats_YouDied), RichText.Format(Strings.Stats_YouDiedOther, myName))
            : isKill
                ? RichText.Format(Say(Strings.Stats_YouKilled, Strings.Stats_YouKilledOther), Arguments(rival))
                : RichText.Format(Say(Strings.Stats_KilledYou, Strings.Stats_KilledYouOther), Arguments(rival));
        return new MatchEvent(at.TotalSeconds, isKill, rival is null ? null : images.Head(assets.HeroOrUnknown(rival.HeroId)), StatsFormat.Clock(at), what, LeadBefore(at));

        object[] Arguments(MatchPlayer other) => [NameOf(other), RichText.Of(assets.HeroOrUnknown(other.HeroId).Name, Tone.Soft), myName];
    }

    private RichText LeadBefore(TimeSpan at)
    {
        if (_lead.LastOrDefault(point => point.Seconds > 0 && point.Seconds <= at.TotalSeconds) is not { } sample)
        {
            return RichText.Empty;
        }

        var time = StatsFormat.Clock(TimeSpan.FromSeconds(sample.Seconds));
        var ahead = sample.Lead > 0 ? Ours! : Theirs!;
        return sample.Lead == 0
            ? RichText.Format(Strings.Stats_LeadAtEven, time)
            : RichText.Format(Strings.Stats_LeadAt, time, RichText.Of(ahead.Name, ahead.Tone), RichText.Of(StatsFormat.Thousands(Math.Abs(sample.Lead)), ahead.Tone));
    }

    private void FillPlaces(MatchDetail detail)
    {
        Places.Clear();
        PlacesHint = Localized.Format(Say(Strings.Stats_WherePlacedHint, Strings.Stats_WherePlacedHintOther), detail.Players.Count);
        if (_me is not { } me)
        {
            return;
        }

        (string Label, Func<MatchPlayer, double> Value, Func<double, string> Format, bool LowerIsBetter)[] figures =
        [
            (Strings.Stats_HeroDamage, player => player.HeroDamage, StatsFormat.Whole, false),
            (Strings.Stats_Souls, player => player.Souls, StatsFormat.Whole, false),
            (Strings.Stats_Kills, player => player.Kills, StatsFormat.Whole, false),
            (Strings.Stats_Deaths, player => player.Deaths, StatsFormat.Whole, true),
            (Strings.Stats_Healing, player => player.Healing, StatsFormat.Whole, false),
            (Strings.Stats_Accuracy, player => player.Accuracy, StatsFormat.Percent, false),
            (Strings.Stats_ObjectiveDamage, player => player.ObjectiveDamage, StatsFormat.Whole, false),
        ];
        foreach (var (label, value, format, lowerIsBetter) in figures)
        {
            var ranked = detail.Players.OrderBy(player => lowerIsBetter ? value(player) : -value(player)).ThenBy(player => player != me).ToList();
            var place = detail.PlaceOf(me, value, lowerIsBetter);
            var best = ranked[0];
            Places.Add(new PlaceRow(Localized.Format(Strings.Stats_Place, place), place <= 3, label, format(value(me)),
                ranked.Select(player => player == me ? PlaceOwner.Mine : player.Team == MatchDetail.AmberTeam ? PlaceOwner.Amber : PlaceOwner.Sapphire).ToList(),
                $"{Localized.Format(Strings.Stats_Place, 1)}: {NameOf(best)}, {_view!.Assets.HeroOrUnknown(best.HeroId).Name}",
                images.Head(_view.Assets.HeroOrUnknown(best.HeroId))));
        }
    }

    private void FillScore(MatchView view)
    {
        var detail = view.Detail;
        Teams.Clear();
        foreach (var team in new[] { Ours!, Theirs! })
        {
            var isOurs = team == Ours;
            var players = detail.Players.Where(player => player.Team == team.Number).ToList();
            Teams.Add(new ScoreTeam(team, detail.WinningTeam == team.Number,
                isOurs && _me is not null ? Say(Strings.Stats_YourTeam, Strings.Stats_YourTeamOther) : null,
                Formats.Count(KillsOf(detail, team)),
                RichText.Format(Strings.Stats_TeamLine, StatsFormat.Thousands(players.Sum(player => player.Souls)), TakenBy(detail, team)),
                isMirrored: !isOurs,
                players.Select(player => Row(player, team)).ToList()));
        }

        SelectedScore ??= ScoreViews[0];
        ShowScore();
        if (Rows.FirstOrDefault(row => row.IsProfile) is { } mine)
        {
            mine.IsOpen = true;
        }
    }

    private ScoreRow Row(MatchPlayer player, MatchTeam team)
    {
        var assets = _view!.Assets;
        var hero = assets.HeroOrUnknown(player.HeroId);
        var isProfile = player == _me;
        var tag = player.Account is { } person && person == self ? Strings.Stats_You : isProfile ? Strings.Stats_ThisProfile : null;
        var items = player.Purchases.Where(item => item.Kept && assets.Items.ContainsKey(item.ItemId)).OrderBy(item => item.At).Take(12)
            .Select(item => new ItemChip(assets.Items[item.ItemId].Name, ItemImage(item.ItemId), "", Faded: false)).ToList();
        return new ScoreRow(player, team, NameOf(player), Localized.Format(Strings.Stats_HeroAndLevel, hero.Name, player.Level), images.Head(hero), tag, isProfile,
            player.MvpRank == 1, items) { Opened = OnOpened };
    }

    private void ShowScore()
    {
        if (_view is not { Detail: var detail } || Teams.Count == 0 || SelectedScore is not { Value: var shown })
        {
            return;
        }

        var minutes = Math.Max(1e-9, detail.Duration.TotalMinutes);
        var columns = shown switch
        {
            ScoreView.Combat => new ScoreColumns(Strings.Stats_DamageTakenShort, Strings.Stats_DamageMitigatedShort, Strings.Stats_HeroDamage, Strings.Stats_Accuracy),
            ScoreView.Economy => new ScoreColumns(Strings.Stats_LastHitsDeniesShort, Strings.Stats_SoulsPerMinuteShort, Strings.Stats_Souls, Strings.Stats_Objectives),
            _ => new ScoreColumns(Strings.Stats_KdaLetters, Strings.Stats_Souls, Strings.Stats_HeroDamage, Strings.Stats_Healing),
        };
        Func<MatchPlayer, RichText> first = shown switch
        {
            ScoreView.Combat => player => RichText.Of(StatsFormat.Thousands(player.DamageTaken), Tone.Strong),
            ScoreView.Economy => player => RichText.Format(Strings.Stats_LastHitsDenies, player.LastHits, RichText.Of(Formats.Count(player.Denies), Tone.Soft)),
            _ => player => KdaOf(player, Strings.Stats_KdaTriple),
        };
        (Func<MatchPlayer, double> Value, Func<double, string> Format) second = shown switch
        {
            ScoreView.Combat => (player => player.DamageMitigated, StatsFormat.Thousands),
            ScoreView.Economy => (player => player.Souls / minutes, StatsFormat.Whole),
            _ => (player => player.Souls, StatsFormat.Thousands),
        };
        Func<MatchPlayer, double> bar = shown == ScoreView.Economy ? player => player.Souls : player => player.HeroDamage;
        (Func<MatchPlayer, double> Value, Func<double, string> Format) last = shown switch
        {
            ScoreView.Combat => (player => player.Accuracy, StatsFormat.Percent),
            ScoreView.Economy => (player => player.ObjectiveDamage, StatsFormat.Thousands),
            _ => (player => player.Healing, StatsFormat.Thousands),
        };
        var (topSecond, topBar, topLast) = (detail.Players.Max(second.Value), detail.Players.Max(bar), detail.Players.Max(last.Value));
        foreach (var team in Teams)
        {
            team.Columns = columns;
            foreach (var row in team.Players)
            {
                var (two, wide, four) = (second.Value(row.Player), bar(row.Player), last.Value(row.Player));
                row.Columns = columns;
                row.Cells = new ScoreCells(first(row.Player), second.Format(two), IsTop(two, topSecond), StatsFormat.Thousands(wide), topBar <= 0 ? 0 : wide / topBar,
                    IsTop(wide, topBar), last.Format(four), IsTop(four, topLast));
            }
        }

        static bool IsTop(double value, double top) => value > 0 && value == top;
    }

    private void OnOpened(ScoreRow opened)
    {
        foreach (var other in Rows.Where(row => row != opened))
        {
            other.IsOpen = false;
        }

        if (opened.Detail is null && opened.Player.Account is { } person)
        {
            opened.Detail = DetailOf(opened, person);
            _ = LoadAbilitiesAsync(opened.Player, opened.Team, opened.Detail);
        }
    }

    private PlayerMatch DetailOf(ScoreRow row, SteamAccountId person)
    {
        var (detail, assets) = (_view!.Detail, _view.Assets);
        var player = row.Player;
        var isSelf = person == self;
        var shop = player.Purchases.Where(item => assets.Items.ContainsKey(item.ItemId)).OrderBy(item => item.At).ToList();
        var duels = detail.Players.Where(rival => rival.Team != player.Team)
            .Select(rival => new RivalDuel(assets.HeroOrUnknown(rival.HeroId).Name, images.Head(assets.HeroOrUnknown(rival.HeroId)),
                MatchDetail.KillsOn(player, rival), MatchDetail.KillsOn(rival, player))).ToList();
        return new PlayerMatch(
            isSelf ? Strings.Stats_YourMatch : Localized.Format(Strings.Stats_MatchOf, row.Name),
            isSelf ? Strings.Stats_SeeYourProfile : Localized.Format(Strings.Stats_SeeProfileOf, row.Name),
            new RelayCommand(() => OpenPlayer(person)),
            shop.Select(item => Purchase(item, assets.Items[item.ItemId].Name)).ToList(),
            Localized.Format(Strings.Stats_BuildSummary, shop.Count, shop.Count(item => item.Upgraded), shop.Count(item => item.Sold), shop.Count(item => item.Kept)),
            duels,
            isSelf ? Strings.Stats_AgainstEachRivalHint : Strings.Stats_AgainstEachRivalHintOther,
            NumbersOf(player, detail),
            Localized.Format(Strings.Stats_PlayerFiguresHint, detail.Players.Count));
    }

    private PurchaseChip Purchase(ItemPurchase item, string name)
    {
        var time = StatsFormat.Clock(item.At);
        var fate = item.Upgraded ? Strings.Stats_ItemUpgraded : item.Sold ? Strings.Stats_ItemSold : null;
        return new PurchaseChip(ItemImage(item.ItemId), time, !item.Kept, item.Upgraded ? "↑" : item.Sold ? "×" : null,
            fate is null ? $"{name}, {time}" : $"{name}, {time}, {fate}");
    }

    private static List<NumberRow> NumbersOf(MatchPlayer player, MatchDetail detail)
    {
        var minutes = Math.Max(1e-9, detail.Duration.TotalMinutes);
        var teamKills = detail.Players.GroupBy(other => other.Team).ToDictionary(team => team.Key, team => Math.Max(1, team.Sum(other => other.Kills)));
        static string Clock(TimeSpan time) => StatsFormat.Clock(time);
        (string Label, Func<MatchPlayer, double> Value, string Text, bool LowerIsBetter)[] figures =
        [
            (Strings.Stats_KillShare, Share, StatsFormat.Percent(Share(player)), false),
            (Strings.Stats_DamagePerMinute, other => other.HeroDamage, StatsFormat.Whole(player.HeroDamage / minutes), false),
            (Strings.Stats_SoulsPerMinute, other => other.Souls, StatsFormat.Whole(player.Souls / minutes), false),
            (Strings.Stats_LastHitsAndDenies, other => other.LastHits, Localized.Format(Strings.Stats_Pair, player.LastHits, player.Denies), false),
            (Strings.Stats_CreepsAndNeutrals, other => other.Creeps, Localized.Format(Strings.Stats_Pair, player.Creeps, player.Neutrals), false),
            (Strings.Stats_TimeDead, other => other.TimeDead.TotalSeconds, Clock(player.TimeDead), true),
            (Strings.Stats_Accuracy, other => other.Accuracy, StatsFormat.Percent(player.Accuracy), false),
            (Strings.Stats_HeadshotShare, other => other.HeadshotShare, StatsFormat.Percent(player.HeadshotShare), false),
            (Strings.Stats_DamageTaken, other => other.DamageTaken, StatsFormat.Whole(player.DamageTaken), false),
            (Strings.Stats_DamageMitigated, other => other.DamageMitigated, StatsFormat.Whole(player.DamageMitigated), false),
            (Strings.Stats_Healing, other => other.Healing, StatsFormat.Whole(player.Healing), false),
            (Strings.Stats_LongestLife, other => other.LongestLife(detail.Duration).TotalSeconds, Clock(player.LongestLife(detail.Duration)), false),
        ];
        return figures.Select(figure =>
        {
            var place = detail.PlaceOf(player, figure.Value, figure.LowerIsBetter);
            return new NumberRow(figure.Label, figure.Text, Localized.Format(Strings.Stats_Place, place), place <= 3);
        }).ToList();

        double Share(MatchPlayer other) => (other.Kills + other.Assists) / (double)teamKills[other.Team];
    }

    private async Task LoadAbilitiesAsync(MatchPlayer player, MatchTeam team, PlayerMatch into)
    {
        IReadOnlyList<AbilityInfo> known = [];
        try
        {
            known = await abilities.ExecuteAsync(_view!.Assets.HeroOrUnknown(player.HeroId), _loads);
        }
        catch (StatsUnavailableException)
        {
        }
        catch (OperationCanceledException) when (_loads.IsCancellationRequested)
        {
            return;
        }

        var steps = player.AbilityOrder(known.Select(ability => ability.Id).ToList());
        into.Abilities = steps.Count == 0
            ? []
            : known.Select(ability => new AbilityRow(ability.Name, images.Of(ability.Icon, ThumbnailSpec.Icon),
                steps.Select(step => new AbilityCell(step.AbilityId == ability.Id ? step.Level : null, team.IsBlue)).ToList(),
                Localized.Format(Strings.Stats_AbilitySpoken, ability.Name,
                    string.Join(", ", steps.Index().Where(step => step.Item.AbilityId == ability.Id).Select(step => Formats.Count(step.Index + 1)))))).ToList();
    }

    private void OpenPlayer(SteamAccountId person) => navigator.NavigateTo(new StatsRoute(), new StatsPlace(person, StatsTab.Overview));

    private T Say<T>(T own, T other) => IsOwn ? own : other;

    private string NameOf(MatchPlayer player) => player.Account is not { } person
        ? Strings.Stats_HiddenPlayer
        : _view!.Names.TryGetValue(person, out var card) ? card.Name : Localized.Format(Strings.Stats_AccountNumber, person.Value.ToString(CultureInfo.InvariantCulture));

    private ThumbnailSource? ItemImage(long item) => images.Of(_view!.Assets.Items.GetValueOrDefault(item)?.Image, ThumbnailSpec.Icon);

    private static RichText KdaOf(MatchPlayer player, string format) =>
        RichText.Format(format, player.Kills, RichText.Of(Formats.Count(player.Deaths), Tone.Bad), RichText.Of(Formats.Count(player.Assists), Tone.Soft));

    private static int KillsOf(MatchDetail detail, MatchTeam team) => detail.Players.Where(player => player.Team == team.Number).Sum(player => player.Kills);

    private static int TakenBy(MatchDetail detail, MatchTeam team) => detail.Objectives.Count(objective => objective.OwnerTeam != team.Number);

    private static string ObjectiveName(ObjectiveKind? kind) => kind switch
    {
        ObjectiveKind.Guardian => Strings.Stats_Guardian,
        ObjectiveKind.Walker => Strings.Stats_Walker,
        ObjectiveKind.BaseGuardian => Strings.Stats_BaseGuardian,
        ObjectiveKind.Shrine => Strings.Stats_Shrine,
        ObjectiveKind.Patron => Strings.Stats_Patron,
        _ => Strings.Stats_MidBoss,
    };
}
