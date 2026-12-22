using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Inspection.Media;
using FrogLock.Core.Stats;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Controls.Charts;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;

namespace FrogLock.Desktop.Features.Stats;

public sealed record ScoreRow(string Name, string HeroLine, ThumbnailSource? Head, string Kda, string Souls, double DamageShare, string Damage,
    string Healing, IReadOnlyList<ItemChip> Items, bool IsYou, bool IsRival, ICommand? Open)
{
    public bool CanOpen => Open is not null;

    public string Spoken => $"{Name}: {HeroLine}, {Kda}, {Strings.Stats_Souls} {Souls}, {Strings.Stats_HeroDamage} {Damage}, {Strings.Stats_Healing} {Healing}";
}

public sealed record ScoreTeam(string Title, string Result, string Summary, bool IsYours, IReadOnlyList<ScoreRow> Players);

public sealed record RivalDuel(string Hero, ThumbnailSource? Head, string Text, IReadOnlyList<bool> Marks);

public sealed record RankedFigure(string Label, string Value, string Place, double Position);

public sealed partial class StatsMatchViewModel(long matchId, SteamAccountId account, ReadMatch read, StatsImages images, INavigator navigator) : ScreenViewModel
{
    private bool _loaded;

    public string MatchNumber => StatsFormat.MatchNumber(matchId);

    public long MatchId => matchId;

    [ObservableProperty]
    public partial bool IsLoading { get; private set; } = true;

    [ObservableProperty]
    public partial string? Failure { get; private set; }

    [ObservableProperty]
    public partial string Breadcrumb { get; private set; } = "";

    [ObservableProperty]
    public partial string Hero { get; private set; } = "";

    [ObservableProperty]
    public partial string Level { get; private set; } = "";

    [ObservableProperty]
    public partial bool Won { get; private set; }

    [ObservableProperty]
    public partial string Result { get; private set; } = "";

    [ObservableProperty]
    public partial string Context { get; private set; } = "";

    [ObservableProperty]
    public partial ThumbnailSource? Portrait { get; private set; }

    [ObservableProperty]
    public partial ThumbnailSource? Backdrop { get; private set; }

    public ObservableCollection<StatsFigure> Figures { get; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<LeadPoint> Lead { get; private set; } = [];

    [ObservableProperty]
    public partial double Duration { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<ChartSpan> Dead { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<double> Deaths { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartMark> Objectives { get; private set; } = [];

    [ObservableProperty]
    public partial string LeadSummary { get; private set; } = "";

    [ObservableProperty]
    public partial string LeadNote { get; private set; } = "";

    private const int TimeColumns = 6;

    public ObservableCollection<string> TimeAxis { get; } = [];

    [ObservableProperty]
    public partial string End { get; private set; } = "";

    [ObservableProperty]
    public partial string LeadLegend { get; private set; } = "";

    public ObservableCollection<ScoreTeam> Teams { get; } = [];

    public ObservableCollection<ItemChip> Build { get; } = [];

    [ObservableProperty]
    public partial string BuildSummary { get; private set; } = "";

    public ObservableCollection<RivalDuel> Duels { get; } = [];

    public ObservableCollection<RankedFigure> Ranked { get; } = [];

    [ObservableProperty]
    public partial string RankedNote { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasYou { get; private set; }

    public bool HasLead => Lead.Count > 1;

    public bool HasLeadNote => LeadNote.Length > 0;

    protected override void OnActivated(CancellationToken loads)
    {
        if (!_loaded)
        {
            _ = LoadAsync(loads);
        }
    }

    [RelayCommand]
    private void Back() => navigator.ReturnTo(new StatsRoute());

    [RelayCommand]
    private Task RetryAsync() => LoadAsync(CancellationToken.None);

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        IsLoading = true;
        Failure = null;
        try
        {
            var view = await read.ExecuteAsync(matchId, cancellationToken);
            Fill(view);
            _loaded = true;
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
        var detail = view.Detail;
        var assets = view.Assets;
        Breadcrumb = Localized.Format(Strings.Stats_MatchBreadcrumb, Formats.LongDate(detail.Start), Formats.Time(detail.Start));
        Duration = detail.Duration.TotalSeconds;
        TimeAxis.Clear();
        foreach (var at in Enumerable.Range(0, TimeColumns).Select(step => detail.Duration * step / TimeColumns))
        {
            TimeAxis.Add(StatsFormat.Clock(at));
        }

        End = StatsFormat.Clock(detail.Duration);

        var me = detail.PlayerOf(account);
        HasYou = me is not null;
        var myTeam = me?.Team ?? detail.WinningTeam;
        if (me is not null)
        {
            var hero = assets.HeroOrUnknown(me.HeroId);
            Hero = hero.Name;
            Level = Localized.Format(Strings.Stats_Level, me.Level);
            Portrait = images.Portrait(hero);
            Backdrop = images.Backdrop(hero);
            var damageRank = detail.Players.Count(player => player.HeroDamage > me.HeroDamage) + 1;
            Figures.Clear();
            Figures.Add(new(StatsFormat.Kda(me.Kills, me.Deaths, me.Assists), Localized.Format(Strings.Stats_KdaFigure, StatsFormat.OneDecimal(me.Kda))));
            Figures.Add(new(StatsFormat.Whole(me.Souls), Strings.Stats_Souls));
            Figures.Add(new(StatsFormat.Whole(me.HeroDamage), Localized.Format(Strings.Stats_HeroDamagePlace, damageRank)));
            Figures.Add(new(Localized.Format(Strings.Stats_Pair, me.LastHits, me.Denies), Strings.Stats_LastHitsAndDenies));
            Figures.Add(new(StatsFormat.Whole(me.ObjectiveDamage), Strings.Stats_ObjectiveDamage));
            Figures.Add(new(StatsFormat.Whole(me.Healing), Strings.Stats_Healing));
            Dead = me.DeathsDetail.Select(death => new ChartSpan(death.At.TotalSeconds, (death.At + death.Respawn).TotalSeconds)).ToList();
            Deaths = me.DeathsDetail.Select(death => death.At.TotalSeconds).ToList();
        }

        Won = detail.WinningTeam == myTeam;
        Result = Won ? Strings.Stats_Win : Strings.Stats_Loss;
        Context = Localized.Format(Strings.Stats_MatchHeaderContext, StatsMatchesPage.Mode(detail.Mode), StatsFormat.Clock(detail.Duration));

        var lead = detail.SoulLead(myTeam);
        Lead = lead.Select(point => new LeadPoint(point.At.TotalSeconds, point.Lead)).ToList();
        OnPropertyChanged(nameof(HasLead));
        Objectives = detail.Objectives.Select(objective => new ChartMark(objective.At.TotalSeconds, objective.OwnerTeam != myTeam)).ToList();
        LeadSummary = LeadText(lead, detail, myTeam);
        LeadLegend = me is null ? Strings.Stats_LeadLegendWinner : Strings.Stats_LeadLegend;
        LeadNote = lead.Count < 2 ? Strings.Stats_LeadUnavailable : me is null ? "" : LeadNoteText(lead, detail.Duration);
        OnPropertyChanged(nameof(HasLeadNote));

        Teams.Clear();
        var maxDamage = Math.Max(1, detail.Players.Max(player => player.HeroDamage));
        foreach (var team in new[] { myTeam, 1 - myTeam })
        {
            var players = detail.Players.Where(player => player.Team == team).ToList();
            Teams.Add(new ScoreTeam(
                me is null ? Localized.Format(Strings.Stats_TeamNumber, team == myTeam ? 1 : 2) : team == myTeam ? Strings.Stats_YourTeam : Strings.Stats_Rivals,
                detail.WinningTeam == team ? Strings.Stats_TeamWon : Strings.Stats_TeamLost,
                Localized.Format(Strings.Stats_TeamSummary, players.Sum(player => player.Kills), StatsFormat.Thousands(players.Sum(player => player.Souls))),
                team == myTeam,
                players.Select(player => Score(player, view, maxDamage, player == me, team != myTeam)).ToList()));
        }

        if (me is not null)
        {
            FillYou(me, detail, assets);
        }
    }

    private ScoreRow Score(MatchPlayer player, MatchView view, long maxDamage, bool isYou, bool isRival)
    {
        var hero = view.Assets.HeroOrUnknown(player.HeroId);
        var name = player.Account is { } id && view.Names.TryGetValue(id, out var card) ? card.Name : Strings.Stats_HiddenPlayer;
        var items = player.Purchases.Where(item => item.SoldAt is null && view.Assets.Items.ContainsKey(item.ItemId)).Select(item => Chip(item, view.Assets)).Take(12).ToList();
        return new ScoreRow(name, Localized.Format(Strings.Stats_HeroAndLevel, hero.Name, player.Level), images.Head(hero),
            StatsFormat.Kda(player.Kills, player.Deaths, player.Assists), StatsFormat.Thousands(player.Souls), player.HeroDamage / (double)maxDamage,
            StatsFormat.Thousands(player.HeroDamage), StatsFormat.Thousands(player.Healing), items, isYou, isRival,
            player.Account is { } person ? new RelayCommand(() => OpenPlayer(person)) : null);
    }

    private void OpenPlayer(SteamAccountId person)
    {
        navigator.ReturnTo(new StatsRoute());
        if (navigator.Current is StatsViewModel stats)
        {
            stats.OpenPlayer(person);
        }
    }

    private void FillYou(MatchPlayer me, MatchDetail detail, StatsAssets assets)
    {
        var shop = me.Purchases.Where(item => assets.Items.ContainsKey(item.ItemId)).ToList();
        Build.Clear();
        foreach (var item in shop.OrderBy(item => item.At))
        {
            var chip = Chip(item, assets);
            Build.Add(chip with { Caption = StatsFormat.Clock(item.At), Faded = item.SoldAt is not null || item.Upgraded });
        }

        BuildSummary = Localized.Format(Strings.Stats_BuildSummary, shop.Count, shop.Count(item => item.SoldAt is not null), shop.Count(item => item.SoldAt is null));

        Duels.Clear();
        foreach (var enemy in detail.Players.Where(player => player.Team != me.Team))
        {
            var kills = enemy.DeathsDetail.Count(death => death.KillerHeroId == me.HeroId);
            var deaths = me.DeathsDetail.Count(death => death.KillerHeroId == enemy.HeroId);
            var hero = assets.HeroOrUnknown(enemy.HeroId);
            Duels.Add(new RivalDuel(hero.Name, images.Head(hero), Localized.Format(Strings.Stats_Duel, kills, deaths),
                [.. Enumerable.Repeat(true, kills), .. Enumerable.Repeat(false, deaths)]));
        }

        Ranked.Clear();
        var minutes = Math.Max(1e-9, detail.Duration.TotalMinutes);
        (string Label, Func<MatchPlayer, double> Value, Func<double, string> Format, bool LowerIsBetter)[] figures =
        [
            (Strings.Stats_KillShare, player => (player.Kills + player.Assists) / (double)Math.Max(1, detail.Players.Where(other => other.Team == player.Team).Sum(other => other.Kills)), StatsFormat.Percent, false),
            (Strings.Stats_DamagePerMinute, player => player.HeroDamage / minutes, StatsFormat.Whole, false),
            (Strings.Stats_SoulsPerMinute, player => player.Souls / minutes, StatsFormat.Whole, false),
            (Strings.Stats_Accuracy, player => player.Accuracy, StatsFormat.Percent, false),
            (Strings.Stats_LastHits, player => player.LastHits, StatsFormat.Whole, false),
            (Strings.Stats_DamageTaken, player => player.DamageTaken, StatsFormat.Thousands, false),
            (Strings.Stats_DamageMitigated, player => player.DamageMitigated, StatsFormat.Thousands, false),
            (Strings.Stats_Healing, player => player.Healing, StatsFormat.Thousands, false),
            (Strings.Stats_TimeDead, player => player.TimeDead.TotalSeconds, seconds => StatsFormat.Clock(TimeSpan.FromSeconds(seconds)), true),
            (Strings.Stats_LongestLife, player => player.LongestLife(detail.Duration).TotalSeconds, seconds => StatsFormat.Clock(TimeSpan.FromSeconds(seconds)), false),
        ];
        var count = detail.Players.Count;
        foreach (var (label, value, format, lowerIsBetter) in figures)
        {
            var mine = value(me);
            var place = detail.Players.Count(player => lowerIsBetter ? value(player) < mine : value(player) > mine) + 1;
            Ranked.Add(new RankedFigure(label, format(mine), Localized.Format(Strings.Stats_Place, place),
                count <= 1 ? 50 : (count - place) / (double)(count - 1) * 100));
        }

        var best = Ranked.MaxBy(figure => figure.Position)!;
        var worst = Ranked.MinBy(figure => figure.Position)!;
        RankedNote = Localized.Format(Strings.Stats_RankedNote, StatsFormat.InSentence(best.Label), StatsFormat.InSentence(worst.Label), count);
    }

    private ItemChip Chip(ItemPurchase item, StatsAssets assets)
    {
        var info = assets.Items.GetValueOrDefault(item.ItemId);
        return new ItemChip(info?.Name ?? item.ItemId.ToString(CultureInfo.InvariantCulture), images.Of(info?.Image, ThumbnailSpec.Icon), "", Faded: false);
    }

    private static string LeadText(IReadOnlyList<(TimeSpan At, int Lead)> lead, MatchDetail detail, int myTeam)
    {
        double ahead = 0;
        for (var i = 1; i < lead.Count; i++)
        {
            if (lead[i].Lead > 0)
            {
                ahead += (lead[i].At - lead[i - 1].At).TotalSeconds;
            }
        }

        var share = detail.Duration.TotalSeconds <= 0 ? 0 : ahead / detail.Duration.TotalSeconds;
        var mine = detail.Players.Where(player => player.Team == myTeam).Sum(player => player.Kills);
        var theirs = detail.Players.Where(player => player.Team != myTeam).Sum(player => player.Kills);
        var taken = detail.Objectives.Count(objective => objective.OwnerTeam != myTeam);
        var lost = detail.Objectives.Count(objective => objective.OwnerTeam == myTeam);
        var worst = lead.MinBy(point => point.Lead);
        return Localized.Format(Strings.Stats_LeadSummary, StatsFormat.Percent(share), mine, theirs, taken, lost,
            StatsFormat.Thousands(Math.Min(0, worst.Lead)), StatsFormat.Clock(worst.At));
    }

    private static string LeadNoteText(IReadOnlyList<(TimeSpan At, int Lead)> lead, TimeSpan duration)
    {
        var last = lead[^1].Lead;
        var lastBehind = lead.LastOrDefault(point => point.Lead < 0);
        return last >= 0 && lastBehind.At > TimeSpan.Zero
            ? Localized.Format(Strings.Stats_LeadNoteComeback, StatsFormat.Clock(lastBehind.At), StatsFormat.Thousands(last), StatsFormat.Clock(duration - lastBehind.At))
            : last >= 0
                ? Localized.Format(Strings.Stats_LeadNoteAhead, StatsFormat.Thousands(last))
                : Localized.Format(Strings.Stats_LeadNoteBehind, StatsFormat.Thousands(-last));
    }
}
