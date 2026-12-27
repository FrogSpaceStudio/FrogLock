using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Settings;
using FrogLock.Core.Stats;
using FrogLock.Desktop.Features.Explore;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;

namespace FrogLock.Desktop.Features.Stats;

public sealed record StatsServices(
    FindLocalAccounts FindLocal,
    NameAccounts Names,
    SearchPlayers Search,
    ChooseStatsAccount Choose,
    ReadStatsOverview Overview,
    ReadPopulation Population,
    ReadHeroDetail HeroDetail,
    ReadPeers Peers,
    RecordConsent Consent,
    CurrentSettings Settings,
    StatsImages Images,
    INavigator Navigator,
    TimeProvider Time,
    Func<CancellationToken, Task<IReadOnlyDictionary<string, int>>> CountHeroMods);

internal sealed record StatsPlace(SteamAccountId? Viewing, StatsTab Tab);

public sealed partial class StatsViewModel : ScreenViewModel
{
    public static readonly TimeSpan SearchDelay = TimeSpan.FromMilliseconds(300);

    private readonly StatsServices _services;
    private CancellationToken _loads;
    private CancellationTokenSource? _current;

    private CancellationTokenSource? _typing;
    private long _searchGeneration;
    private bool _settingQuery;
    private bool _started;
    private bool _settingFilters;

    private Task _showing = Task.CompletedTask;
    private StatsOverview? _overview;
    private IReadOnlyDictionary<StatsMetric, MetricSpread>? _population;
    private IReadOnlyDictionary<string, int> _heroMods = new Dictionary<string, int>();
    private IReadOnlyList<PlayerCard> _local = [];
    private bool _named;

    public StatsViewModel(StatsServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        Tabs =
        [
            new(StatsTab.Overview, Strings.Stats_TabOverview),
            new(StatsTab.Matches, Strings.Stats_TabMatches),
            new(StatsTab.Heroes, Strings.Stats_TabHeroes),
            new(StatsTab.Peers, Strings.Stats_TabPeers),
        ];
        SelectedTab = Tabs[0];
        Modes = [new(StatsModes.All, Strings.Stats_ModeAll), new(StatsModes.Ranked, Strings.Stats_ModeRanked), new(StatsModes.Normal, Strings.Stats_ModeNormal)];
        SelectedMode = Modes[0];
        Periods =
        [
            new(StatsPeriod.Last7Days, Strings.Stats_Period7),
            new(StatsPeriod.Last30Days, Strings.Stats_Period30),
            new(StatsPeriod.Last90Days, Strings.Stats_Period90),
            new(StatsPeriod.AllTime, Strings.Stats_PeriodAll),
        ];
        SelectedPeriod = Periods[1];
        Matches = new StatsMatchesPage(this);
        Heroes = new StatsHeroesPage(services, this);
        Peers = new StatsPeersPage(services, this);
        QueryResults.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasQueryResults));
            OnPropertyChanged(nameof(ShowsSearchWait));
            OnPropertyChanged(nameof(ShowsSearchTray));
        };
        Heroes.PropertyChanged += (_, _) => OnPropertyChanged(nameof(IsAsking));
        Peers.PropertyChanged += (_, _) => OnPropertyChanged(nameof(IsAsking));
    }

    public IReadOnlyList<StatsChoice<StatsTab>> Tabs { get; }

    public IReadOnlyList<StatsChoice<StatsModes>> Modes { get; }

    public IReadOnlyList<StatsChoice<StatsPeriod>> Periods { get; }

    [ObservableProperty]
    public partial StatsChoice<StatsTab> SelectedTab { get; set; }

    [ObservableProperty]
    public partial StatsChoice<StatsModes> SelectedMode { get; set; }

    [ObservableProperty]
    public partial StatsChoice<StatsPeriod> SelectedPeriod { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoAccount), nameof(IsLoading), nameof(IsFirstLoad), nameof(IsReady), nameof(IsFailed), nameof(IsWithdrawn),
        nameof(HasProfile), nameof(IsAsking), nameof(CanClaim))]
    public partial StatsPhase Phase { get; private set; } = StatsPhase.Loading;

    public bool HasNoAccount => Phase == StatsPhase.NoAccount;

    public bool IsLoading => Phase == StatsPhase.Loading;

    public bool IsFirstLoad => Phase == StatsPhase.Loading && Overview is null;

    public bool IsAsking => IsLoading || (IsHeroesTab && Heroes.IsDetailLoading) || (IsPeersTab && Peers.IsLoading);

    public bool IsReady => Phase == StatsPhase.Ready;

    public bool IsFailed => Phase == StatsPhase.Failed;

    public bool IsWithdrawn => Phase == StatsPhase.Withdrawn;

    public bool HasProfile => Overview is not null && Phase is StatsPhase.Ready or StatsPhase.Loading;

    [ObservableProperty]
    public partial string? FailureText { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsViewingOther), nameof(CanChangeAccount), nameof(CanClaim))]
    public partial SteamAccountId? Account { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsViewingOther), nameof(CanChangeAccount), nameof(CanClaim))]
    public partial SteamAccountId? Viewing { get; private set; }

    [ObservableProperty]
    public partial SteamAccountId? Shown { get; private set; }

    public bool IsViewingOther => Viewing is not null && Account is not null && Viewing != Account;

    public bool IsOwn => Viewing is not null && Viewing == Account;

    internal string Say(string own, string other) => IsOwn ? own : other;

    public ObservableCollection<PlayerChoice> Accounts { get; } = [];

    public bool CanChangeAccount => Accounts.Count > 1 && !IsViewingOther;

    public bool CanClaim => Accounts.Count == 0 && IsReady && Viewing != Account;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFirstLoad))]
    public partial StatsOverviewPage? Overview { get; private set; }

    public StatsMatchesPage Matches { get; }

    public StatsHeroesPage Heroes { get; }

    public StatsPeersPage Peers { get; }

    public bool IsOverviewTab => SelectedTab.Value == StatsTab.Overview;

    public bool IsMatchesTab => SelectedTab.Value == StatsTab.Matches;

    public bool IsHeroesTab => SelectedTab.Value == StatsTab.Heroes;

    public bool IsPeersTab => SelectedTab.Value == StatsTab.Peers;

    [ObservableProperty]
    public partial string Query { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSearchWait), nameof(ShowsSearchTray))]
    public partial bool IsSearching { get; private set; }

    public ObservableCollection<PlayerChoice> QueryResults { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQueryResults), nameof(ShowsSearchWait), nameof(ShowsSearchTray))]
    public partial string? QueryNote { get; private set; }

    public bool HasQueryResults => QueryResults.Count > 0 || QueryNote is not null;

    public bool ShowsSearchWait => IsSearching && !HasQueryResults;

    public bool ShowsSearchTray => HasQueryResults || ShowsSearchWait;

    public static IReadOnlyList<int> SkeletonRows { get; } = [.. Enumerable.Range(0, 3)];

    internal StatsServices Services => _services;

    internal StatsOverview? Data => _overview;

    internal IReadOnlyDictionary<StatsMetric, MetricSpread>? Population => _population;

    internal string? ModsOf(string hero) => !IsOwn ? null : HeroMods.Text(_heroMods, hero);

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        var allowed = _services.Settings.Allows(DataFlow.DeadlockApiStats);
        if (_started && allowed && Phase == StatsPhase.Ready)
        {
            _ = ResumeAsync(loads);
            return;
        }

        if (_started && allowed && Phase == StatsPhase.Loading && Viewing is { } viewing)
        {
            _ = ShowAsync(viewing);
            return;
        }

        _started = true;
        _ = StartAsync();
    }

    private async Task StartAsync()
    {
        if (!_services.Settings.Allows(DataFlow.DeadlockApiStats))
        {
            await ForgetAsync();
            Phase = StatsPhase.Withdrawn;
            return;
        }

        Phase = StatsPhase.Loading;
        try
        {
            await FindAccountsAsync(_loads);
        }
        catch (OperationCanceledException) when (_loads.IsCancellationRequested)
        {
            return;
        }

        if (Account is { } mine)
        {
            await ShowAsync(mine);
        }
        else
        {
            Phase = StatsPhase.NoAccount;
        }
    }

    private async Task ResumeAsync(CancellationToken loads)
    {
        _ = LoadPopulationAsync(loads);
        if (IsPeersTab)
        {
            _ = Peers.LoadAsync(loads);
        }

        var before = Account;
        try
        {
            await FindAccountsAsync(loads);
        }
        catch (OperationCanceledException) when (loads.IsCancellationRequested)
        {
            return;
        }

        if (Account is { } mine && mine != before && Viewing == before)
        {
            await ShowAsync(mine);
        }
    }

    private async Task FindAccountsAsync(CancellationToken cancellationToken)
    {
        var found = await _services.FindLocal.ExecuteAsync(cancellationToken);
        Account = found.Mine;
        if (!found.Accounts.SequenceEqual(_local.Select(card => card.Account)))
        {
            _local = [.. found.Accounts.Select(account => new PlayerCard(account, account.ToString(), null))];
            _named = false;
        }

        ListAccounts();
        if (_local.Count > 1 && !_named)
        {
            _ = NameAccountsAsync(found.Accounts, cancellationToken);
        }
    }

    private async Task NameAccountsAsync(IReadOnlyList<SteamAccountId> accounts, CancellationToken cancellationToken)
    {
        try
        {
            _local = await _services.Names.ExecuteAsync(accounts, cancellationToken);
            _named = true;
            ListAccounts();
        }
        catch (StatsUnavailableException)
        {
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void ListAccounts()
    {
        Accounts.Clear();
        foreach (var card in _local)
        {
            var isCurrent = card.Account == Account;
            Accounts.Add(Choice(card, isCurrent ? Strings.Stats_CurrentAccount : Strings.Stats_PlayedOnThisPc, UseAccountAsync, isCurrent));
        }

        OnPropertyChanged(nameof(CanChangeAccount));
        OnPropertyChanged(nameof(CanClaim));
    }

    private async Task UseAccountAsync(SteamAccountId account)
    {
        await _services.Choose.ExecuteAsync(account, CancellationToken.None);
        Account = account;
        ListAccounts();
        if (Shown != account || Phase != StatsPhase.Ready || _overview is null)
        {
            await ShowAsync(account);
            return;
        }

        Fill(_overview, Overview);
        Peers.Reset(someoneElse: false);
        if (SelectedTab.Value == StatsTab.Peers)
        {
            _ = Peers.LoadAsync(_loads);
        }
    }

    private void Fill(StatsOverview overview, StatsOverviewPage? before)
    {
        Overview = StatsOverviewPage.Build(overview, _population, this, before);
        Matches.Build(overview);
        Heroes.Build(overview);
    }

    internal void ShowTab(StatsTab tab) => SelectedTab = Tabs.First(option => option.Value == tab);

    internal void ShowHero(int hero)
    {
        Heroes.Select(hero);
        ShowTab(StatsTab.Heroes);
    }

    [RelayCommand]
    private Task ClaimAsync() => Viewing is { } viewing ? UseAccountAsync(viewing) : Task.CompletedTask;

    private async Task ForgetAsync()
    {
        _current?.Cancel();
        await _services.Choose.ExecuteAsync(null, CancellationToken.None);
        Account = null;
        Viewing = null;
        Shown = null;
        _overview = null;
        Overview = null;
        _local = [];
        _named = false;
        ListAccounts();
    }

    [RelayCommand]
    private Task RefreshAsync() => Viewing is { } viewing ? ShowAsync(viewing, again: true) : Task.CompletedTask;

    partial void OnQueryChanged(string value)
    {
        if (!_settingQuery)
        {
            _ = FindAsync(SearchDelay);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task SearchAsync() => FindAsync(TimeSpan.Zero);

    private async Task FindAsync(TimeSpan pause)
    {
        var text = Query.Trim();
        var (generation, typing) = NextSearch();
        IsSearching = text.Length >= SearchPlayers.MinimumNameLength || SteamAccountId.Parse(text) is not null;
        if (!IsSearching)
        {
            QueryResults.Clear();
            QueryNote = null;
            return;
        }

        OfferMatch(text);
        try
        {
            if (pause > TimeSpan.Zero)
            {
                await Task.Delay(pause, _services.Time, typing);
            }

            var found = await _services.Search.ExecuteAsync(text, typing);
            if (!IsCurrentSearch(generation))
            {
                return;
            }

            RemoveResults(choice => choice.Account is not null);
            foreach (var card in found)
            {
                QueryResults.Add(Choice(card, Detail(card), ViewOtherAsync));
            }

            QueryNote = QueryResults.Count == 0 ? Strings.Stats_NobodyFound : null;
        }
        catch (StatsUnavailableException failure)
        {
            if (IsCurrentSearch(generation))
            {
                RemoveResults(choice => choice.Account is not null);
                QueryNote = StatsTexts.Failure(failure.Reason);
            }
        }
        catch (OperationCanceledException) when (typing.IsCancellationRequested)
        {
            if (IsCurrentSearch(generation))
            {
                RemoveResults(choice => choice.Account is not null);
                QueryNote = null;
            }
        }
        finally
        {
            if (IsCurrentSearch(generation))
            {
                IsSearching = false;
            }
        }
    }

    private void OfferMatch(string text)
    {
        RemoveResults(choice => choice.Account is null);
        if (long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var match) && match is > 0 and < 100_000_000_000)
        {
            QueryResults.Insert(0, new PlayerChoice(null, Localized.Format(Strings.Stats_MatchNumber, StatsFormat.MatchNumber(match)), Strings.Stats_OpenThisMatch, null,
                new RelayCommand(() =>
                {
                    CloseSearch();
                    OpenMatch(match);
                })));
        }
    }

    private void RemoveResults(Predicate<PlayerChoice> goes)
    {
        for (var index = QueryResults.Count - 1; index >= 0; index--)
        {
            if (goes(QueryResults[index]))
            {
                QueryResults.RemoveAt(index);
            }
        }
    }

    private (long Generation, CancellationToken Typing) NextSearch()
    {
        var generation = ++_searchGeneration;
        _typing?.Cancel();
        _typing?.Dispose();
        _typing = CancellationTokenSource.CreateLinkedTokenSource(_loads);
        return (generation, _typing.Token);
    }

    private bool IsCurrentSearch(long generation) => _searchGeneration == generation;

    [RelayCommand]
    private void CloseSearch()
    {
        _searchGeneration++;
        _typing?.Cancel();
        _settingQuery = true;
        Query = "";
        _settingQuery = false;
        IsSearching = false;
        QueryResults.Clear();
        QueryNote = null;
    }

    private Task ViewOtherAsync(SteamAccountId account)
    {
        CloseSearch();
        return GoTo(account);
    }

    internal override object? Whereabouts => new StatsPlace(Viewing, SelectedTab.Value);

    internal override void ReturnToPlace(object? place)
    {
        if (place is not StatsPlace { Viewing: { } account } to)
        {
            return;
        }

        if (account == Viewing)
        {
            SelectedTab = TabOf(to.Tab);
        }
        else
        {
            _showing = ShowAsync(account, tab: to.Tab);
        }
    }

    internal override void ReturnToStart()
    {
        CloseSearch();
        var filtered = SelectedMode != Modes[0] || SelectedPeriod != Periods[1];
        _settingFilters = true;
        SelectedMode = Modes[0];
        SelectedPeriod = Periods[1];
        _settingFilters = false;
        SelectedTab = Tabs[0];
        if (Viewing is null)
        {
            return;
        }

        if (Account is not { } mine)
        {
            _current?.Cancel();
            Viewing = null;
            Phase = StatsPhase.NoAccount;
        }
        else if (filtered || Viewing != mine)
        {
            _showing = ShowAsync(mine, tab: StatsTab.Overview);
        }
    }

    private Task GoTo(SteamAccountId account)
    {
        _services.Navigator.NavigateTo(new StatsRoute(), new StatsPlace(account, StatsTab.Overview));
        return _showing;
    }

    private StatsChoice<StatsTab> TabOf(StatsTab tab) => Tabs.First(choice => choice.Value == tab);

    internal void OpenPlayer(SteamAccountId account) => _ = GoTo(account);

    [RelayCommand]
    private Task BackToMineAsync() => Account is { } mine ? GoTo(mine) : Task.CompletedTask;

    [RelayCommand]
    private Task RetryAsync() => Viewing is { } viewing ? ShowAsync(viewing) : StartAsync();

    [RelayCommand]
    private async Task AllowAsync()
    {
        await _services.Consent.ExecuteAsync(DataFlow.DeadlockApiStats, true, CancellationToken.None);
        await StartAsync();
    }

    internal void OpenMatch(long matchId)
    {
        if (Viewing is { } viewing)
        {
            _services.Navigator.NavigateTo(new StatsMatchRoute(matchId, viewing.Value, Account?.Value));
        }
    }

    internal void FindSkins(string hero) => OpenExplore.AtHero(_services.Navigator, hero);

    partial void OnSelectedTabChanged(StatsChoice<StatsTab> value)
    {
        OnPropertyChanged(nameof(IsOverviewTab));
        OnPropertyChanged(nameof(IsMatchesTab));
        OnPropertyChanged(nameof(IsHeroesTab));
        OnPropertyChanged(nameof(IsPeersTab));
        OnPropertyChanged(nameof(IsAsking));
        if (value.Value == StatsTab.Peers && _overview is not null)
        {
            _ = Peers.LoadAsync(_loads);
        }
    }

    partial void OnSelectedModeChanged(StatsChoice<StatsModes> value) => Reload();

    partial void OnSelectedPeriodChanged(StatsChoice<StatsPeriod> value) => Reload();

    private void Reload()
    {
        if (Viewing is { } viewing && _started && !_settingFilters)
        {
            _ = ShowAsync(viewing);
        }
    }

    private async Task ShowAsync(SteamAccountId account, bool again = false, StatsTab? tab = null)
    {
        _current?.Cancel();
        var current = CancellationTokenSource.CreateLinkedTokenSource(_loads);
        _current = current;
        Viewing = account;
        Phase = StatsPhase.Loading;
        FailureText = null;
        try
        {
            var mods = CountModsAsync(current.Token);
            var overview = await _services.Overview.ExecuteAsync(account, SelectedPeriod.Value, SelectedMode.Value, current.Token, again);
            _heroMods = await mods;
            _overview = overview;
            var someoneElse = Shown != account;
            if (Shown is not null && someoneElse)
            {
                SelectedTab = Tabs[0];
            }

            Fill(overview, again ? null : Overview);
            Peers.Reset(someoneElse);
            Shown = account;
            if (tab is { } wanted)
            {
                SelectedTab = TabOf(wanted);
            }

            Phase = StatsPhase.Ready;
            OnPropertyChanged(nameof(HasProfile));
            if (SelectedTab.Value == StatsTab.Peers)
            {
                _ = Peers.LoadAsync(current.Token);
            }

            _ = LoadPopulationAsync(current.Token);
        }
        catch (StatsUnavailableException failure)
        {
            if (failure.Reason == StatsUnavailableReason.Withdrawn)
            {
                Phase = StatsPhase.Withdrawn;
                return;
            }

            FailureText = StatsTexts.Failure(failure.Reason);
            Phase = StatsPhase.Failed;
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested)
        {
        }
    }

    private async Task<IReadOnlyDictionary<string, int>> CountModsAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _services.CountHeroMods(cancellationToken);
        }
#pragma warning disable CA1031
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return new Dictionary<string, int>();
        }
    }

    private async Task LoadPopulationAsync(CancellationToken cancellationToken)
    {
        if (_population is not null)
        {
            return;
        }

        try
        {
            _population = await _services.Population.ExecuteAsync(null, cancellationToken);
            if (_overview is not null)
            {
                Overview = StatsOverviewPage.Build(_overview, _population, this, Overview);
            }
        }
        catch (StatsUnavailableException)
        {
            Overview?.PopulationFailed();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private PlayerChoice Choice(PlayerCard card, string detail, Func<SteamAccountId, Task> choose, bool isCurrent = false) =>
        new(card.Account, card.Name, detail, _services.Images.Of(card.Avatar, Core.Inspection.Media.ThumbnailSpec.Icon),
            new AsyncRelayCommand(() => choose(card.Account)), isCurrent);

    private static string Detail(PlayerCard card) => card.MatchesLast30Days is { } matches
        ? Localized.Format(Strings.Stats_MatchesLast30, matches)
        : Localized.Format(Strings.Stats_AccountNumber, card.Account);
}

public static class StatsTexts
{
    public static string Failure(StatsUnavailableReason reason) => reason switch
    {
        StatsUnavailableReason.Withdrawn => Strings.Stats_FailureWithdrawn,
        StatsUnavailableReason.Busy => Strings.Stats_FailureBusy,
        StatsUnavailableReason.NotFound => Strings.Stats_FailureNotFound,
        StatsUnavailableReason.Rejected => Strings.Stats_FailureRejected,
        _ => Strings.Stats_FailureOffline,
    };
}
