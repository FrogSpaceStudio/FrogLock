using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Inspection.Media;
using FrogLock.Core.Operations;
using FrogLock.Core.Settings;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Filters;
using FrogLock.Desktop.Features.ModFiles;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Explore;

public enum ExplorePhase
{
    Blocked,

    Loading,

    Ready,

    Failed,
}

public sealed partial class ExploreViewModel : ScreenViewModel, IDisposable
{
    public static readonly TimeSpan SearchDelay = TimeSpan.FromMilliseconds(300);

    private const int FewCards = 12;

    private const int Tries = 2;

    private const int HeroTries = 6;

    public static readonly TimeSpan SkeletonDelay = TimeSpan.FromMilliseconds(150);

    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(24);

    private readonly SearchCatalog _search;
    private readonly ComplementSearch _complement;
    private readonly SyncCatalog _sync;
    private readonly CatalogAccess _access;
    private readonly RecordConsent _consent;
    private readonly UpdateSetting _update;
    private readonly INavigator _navigator;
    private readonly TimeProvider _time;
    private readonly CurrentSettings _settings;
    private readonly RequestThumbnail? _thumbnails;
    private readonly GetCardFacts? _facts;
    private readonly AppState? _library;
    private readonly DownloadRecommended? _download;
    private readonly GetCategories? _categories;
    private readonly GetCollectionCover? _covers;
    private readonly OperationQueue? _queue;
    private readonly SoundPlayer? _sounds;

    private readonly Dictionary<CatalogSection, Task> _syncs = [];
    private readonly HashSet<CatalogSection> _resuming = [];
    private CancellationTokenSource _lifetime = new();

    private IReadOnlyList<CatalogCategory> _modTree = [];

    private IReadOnlyList<CatalogCategory> _heroTree = [];

    private IReadOnlyList<CatalogCategory> _tree = [];
    private CancellationToken _loads;
    private CancellationTokenSource? _typing;
    private CancellationTokenSource? _inflight;
    private CatalogQuery? _requested;
    private HashSet<ProviderItemId> _held = [];
    private long _generation;
    private long _factsGeneration;

    private static readonly TimeSpan _factsDelay = TimeSpan.FromMilliseconds(300);
    private bool _applying;

    private AdultContentPolicy? _policyShown;

    private CatalogBookmark _bookmark = CatalogBookmark.Start;
    private readonly HashSet<ProviderItemId> _shown = [];
    private bool _isEnd;
    private int _hiddenAdult;

    public ExploreViewModel(SearchCatalog search, ComplementSearch complement, SyncCatalog sync, CatalogAccess access, RecordConsent consent,
        UpdateSetting update, CurrentSettings settings, INavigator navigator, TimeProvider time, RequestThumbnail? thumbnails = null, AppState? library = null,
        GetCardFacts? facts = null, DownloadRecommended? download = null, GetCategories? categories = null, GetCollectionCover? covers = null,
        OperationQueue? queue = null, SoundPlayer? sounds = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _sounds = sounds;
        _settings = settings;
        _categories = categories;
        _covers = covers;
        _queue = queue;
        _thumbnails = thumbnails;
        _facts = facts;
        _library = library;
        _download = download;
        if (library is not null)
        {
            _held = Held(library.Snapshot);
            library.PropertyChanged += OnLibraryChanged;
        }

        _search = search;
        _complement = complement;
        _sync = sync;
        _access = access;
        _consent = consent;
        _update = update;
        _navigator = navigator;
        _time = time;
        Filters = new FilterBarViewModel(NsfwFilter.Hide, time, thumbnails);
        Filters.ShowNsfw(NsfwOf(settings.Get(SettingsRegistry.AdultContent)));
        Filters.Changed += OnFiltersChanged;
        Filters.SortChanged += OnSortChanged;
        _applying = true;
        SelectedSection = Sections[0];
        _applying = false;
    }

    public static IReadOnlyList<int> SkeletonCards { get; } = [.. Enumerable.Range(0, CatalogQuery.PageSize)];

    public static IReadOnlyList<SectionOption> Sections =>
    [
        new(CatalogSection.Mod, Strings.Explore_SectionMods),
        new(CatalogSection.Collection, Strings.Explore_TypeCollections),
        new(CatalogSection.Sound, Strings.Explore_Sounds),
        new(CatalogSection.Wip, Strings.Explore_TypeWips),
    ];

    public FilterBarViewModel Filters { get; }

    public event Action? Restarted;

    public ObservableCollection<CatalogCard> Cards { get; } = [];

    public ObservableCollection<ExploreStatus> Statuses { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SearchPlaceholder))]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    public partial SectionOption SelectedSection { get; set; }

    public CatalogSection Section => SelectedSection?.Value ?? CatalogSection.Mod;


    public string SearchPlaceholder => Section switch
    {
        CatalogSection.Sound => Strings.Explore_SearchSounds,
        CatalogSection.Wip => Strings.Explore_SearchWips,
        CatalogSection.Collection => Strings.Explore_SearchCollections,
        _ => Strings.Explore_SearchMods,
    };

    [ObservableProperty]
    public partial string? SyncText { get; private set; }

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBlocked), nameof(IsLoading), nameof(IsFailed), nameof(HasCards), nameof(IsEmpty), nameof(CanSearch),
        nameof(EmptyText), nameof(CanAskProvider),
        nameof(IsPlainEmpty))]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    public partial ExplorePhase Phase { get; private set; } = ExplorePhase.Loading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FailureText))]
    public partial CatalogFailure? Failure { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SavedText), nameof(HiddenText), nameof(HasCards), nameof(IsEmpty),
        nameof(EmptyText), nameof(CanAskProvider), nameof(IsPlainEmpty), nameof(CorrectionText))]
    public partial CatalogResults? Results { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty), nameof(CanAskProvider), nameof(IsPlainEmpty))]
    public partial bool IsLoadingMore { get; private set; }

    [ObservableProperty]
    public partial bool CanKeepLooking { get; private set; }

    [ObservableProperty]
    public partial string? MoreFailure { get; private set; }

    [ObservableProperty]
    public partial string? Notice { get; private set; }

    [ObservableProperty]
    public partial StatusTone NoticeTone { get; private set; } = StatusTone.Warn;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ImagesAllowText))]
    public partial string? ImagesNotice { get; private set; }

    [ObservableProperty]
    public partial bool ShowsImages { get; private set; }

    public string? ImagesAllowText => ImagesNotice is not null && !_settings.Allows(DataFlow.GameBananaImages) ? Strings.Explore_AllowImages : null;

    [ObservableProperty]
    public partial bool IsUpdating { get; private set; }

    [ObservableProperty]
    public partial bool IsSwitching { get; private set; }

    [ObservableProperty]
    public partial bool IsSkeletonVisible { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    public partial bool IsSyncing { get; private set; }

    [ObservableProperty]
    public partial CatalogSyncOutcome? LastSync { get; private set; }

    [ObservableProperty]
    public partial CatalogSyncProgress? SyncProgress { get; private set; }

    public double ScrollOffset { get; set; }

    public bool IsScrolled { get; set; }

    public CatalogCard? LastOpened { get; private set; }

    public int LastOpenedIndex { get; private set; } = -1;

    public bool IsSample => _access.IsSample;

    public bool IsBlocked => Phase == ExplorePhase.Blocked;

    public bool IsLoading => Phase == ExplorePhase.Loading;

    public bool IsFailed => Phase == ExplorePhase.Failed;

    public bool HasCards => Phase == ExplorePhase.Ready && Cards.Count > 0;

    public bool IsEmpty => Phase == ExplorePhase.Ready && Cards.Count == 0 && !IsLoadingMore;

    public bool CanSearch => Phase != ExplorePhase.Blocked;

    public string? FailureText => Failure is { } failure ? FailureTexts.Catalog(failure) : null;

    public string? FiguresText => IsSample ? null : Localized.Format(Strings.Explore_FiguresFrom, "GameBanana");

    public string? SavedText => Results is { Page.Freshness: { Fallback: null, Revalidating: false } freshness } results
        ? Localized.Format(results.IsLocal ? Strings.Explore_CatalogFrom : Strings.Explore_RetrievedAt, Formats.Time(freshness.SavedAt))
        : null;

    public string? HiddenText => _hiddenAdult > 0
        ? Localized.Format(Strings.Explore_DueToAdultContent, _hiddenAdult, (_hiddenAdult == 1 ? Strings.Explore_Hidden : Strings.Explore_Hidden2))
        : null;

    public string? CorrectionText => Results is { Corrections.Count: > 0 } results
        ? Localized.Format(Strings.Explore_NoMatchesForSimilarTo,
            string.Join(", ", results.Corrections.Select(correction => Localized.Format(Strings.Common_Quoted, correction.Typed))),
            string.Join(", ", results.Corrections.Select(correction => Localized.Format(Strings.Common_Quoted, correction.Suggested))))
        : null;

    public string EmptyText => Results is { IsLocal: true, Coverage: { State: CoverageState.Partial } coverage }
        ? Localized.Format(Strings.Explore_NothingMatchesAmongSaved, Formats.Count(coverage.Saved), Noun(Section, coverage.Saved))
        : Section switch
        {
            CatalogSection.Mod => Strings.Explore_NoModMatchesTheSearch,
            CatalogSection.Sound => Strings.Explore_NoSoundMatches,
            CatalogSection.Wip => Strings.Explore_NoWipMatches,
            _ => Strings.Explore_NoCollectionMatches,
        };

    public bool CanAskProvider => IsEmpty && Results is { IsLocal: true, Coverage.State: CoverageState.Partial } && Search.Length > 0;

    public string ClearText => (Search.Length > 0, Filters.HasFilters) switch
    {
        (true, true) => Strings.Explore_ClearSearchAndFilters,
        (true, false) => Strings.Explore_ClearSearch,
        _ => Strings.Common_ClearFilters,
    };

    public bool IsPlainEmpty => IsEmpty && !CanAskProvider;

    internal Task Loading { get; private set; } = Task.CompletedTask;

    internal Task Syncing => _syncs.GetValueOrDefault(Section) ?? Task.CompletedTask;

    public void Dispose()
    {
        if (_library is not null)
        {
            _library.PropertyChanged -= OnLibraryChanged;
        }

        _lifetime.Cancel();
        _lifetime.Dispose();
        _typing?.Dispose();
        _inflight?.Dispose();
        _inflight = null;
    }

    protected override void OnSuspended()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
        _lifetime = new CancellationTokenSource();
    }

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        if (_queue is not null && _library is not null)
        {
            _queue.ProgressChanged += OnProgress;
            CardStates.CatchUp(_library);
        }

        _download?.Mark(Cards);

        var nsfw = NsfwOf(_settings.Get(SettingsRegistry.AdultContent));
        var policyChanged = _policyShown is { } shown && shown != _settings.Get(SettingsRegistry.AdultContent);
        if (Filters.Nsfw != NsfwFilter.Only && Filters.Nsfw != nsfw)
        {
            Filters.ShowNsfw(nsfw);
        }

        if (policyChanged && _requested is not null)
        {
            Load();
            StartSync(force: false);
            return;
        }

        if (Results is null || Phase != ExplorePhase.Ready || (_requested is { } asked && Results.Page.Query != asked))
        {
            Load();
        }

        StartSync(force: false);
    }

    protected override void OnDeactivated()
    {
        if (_queue is not null)
        {
            _queue.ProgressChanged -= OnProgress;
        }

        _sounds?.Stop();
        _typing?.Cancel();
        _inflight?.Cancel();
        Interlocked.Increment(ref _generation);
        IsUpdating = false;
        IsSwitching = false;
        IsLoadingMore = false;
        IsSkeletonVisible = false;
    }

    internal override void ReturnToStart() => StartOver(BarSort.Default);

    internal void StartOver(BarSort sort)
    {
        ScrollOffset = 0;
        LastOpened = null;
        LastOpenedIndex = -1;
        var before = Query();
        _applying = true;
        _typing?.Cancel();
        Search = "";
        Filters.OfferRelevance(false);
        Filters.OfferLocalSorts(true, relevance: false);
        Filters.Sort = Filters.SortOptions.First(option => option.Value == sort);
        Filters.Reset();
        Filters.ShowNsfw(NsfwOf(_settings.Get(SettingsRegistry.AdultContent)));
        _applying = false;
        OnPropertyChanged(nameof(ClearText));
        if (Section != Sections[0].Value)
        {
            SelectedSection = Sections[0];
        }
        else if (Query() != before)
        {
            Load();
        }
    }

    internal void ShowHero(string hero) => Filters.ShowOnlyHero(hero, NsfwOf(_settings.Get(SettingsRegistry.AdultContent)));

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task PlayAsync(CatalogCard card) => _sounds?.ToggleAsync(card) ?? Task.CompletedTask;

    [RelayCommand]
    private void Open(CatalogCard card)
    {
        LastOpened = card;
        LastOpenedIndex = card.Index;
        if (card.IsCollection)
        {
            OpenCollection(card);
            return;
        }

        _navigator.NavigateTo(new ModDetailRoute(card.Item.Id));
    }

    private void OpenCollection(CatalogCard card)
    {
        _navigator.NavigateTo(new CollectionRoute(card.Item.Id));
        (_navigator.Current as CollectionViewModel)?.Introduce(card.Item);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task DownloadAsync(CatalogCard card)
    {
        LastOpened = card;
        LastOpenedIndex = card.Index;
        if (card.IsCollection)
        {
            OpenCollection(card);
            (_navigator.Current as CollectionViewModel)?.StartWhenRead();
            return;
        }

        if (_download is null || !await _download.ExecuteAsync(card, _loads))
        {
            _navigator.NavigateTo(new ModDetailRoute(card.Item.Id));
        }
    }

    [RelayCommand]
    private void LoadMore()
    {
        if (!CanKeepLooking && MoreFailure is null)
        {
            Continue();
        }
    }

    [RelayCommand]
    private void KeepLooking()
    {
        CanKeepLooking = false;
        MoreFailure = null;
        Continue();
    }

    private void Continue()
    {
        if (Phase == ExplorePhase.Ready && Results is not null && !_isEnd && !IsLoadingMore && Loading.IsCompleted && _inflight is { } inflight)
        {
            Loading = MoreAsync(Interlocked.Read(ref _generation), inflight.Token);
        }
    }

    private async Task MoreAsync(long generation, CancellationToken cancellationToken)
    {
        if (Results is not { } results)
        {
            return;
        }

        IsLoadingMore = true;
        try
        {
            var more = await _search.ContinueAsync(results, _bookmark, _shown, cancellationToken);
            if (!IsCurrent(generation))
            {
                return;
            }

            _bookmark = more.Bookmark;
            _isEnd = more.IsEnd;
            _hiddenAdult += more.HiddenAdult;
            OnPropertyChanged(nameof(HiddenText));
            Append(more.Items, results.Policy, more.Categories.Count > 0 ? more.Categories : _tree);
            CanKeepLooking = more.Items.Count == 0 && !more.IsEnd;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (CatalogUnavailableException exception) when (IsCurrent(generation))
        {
            MoreFailure = Localized.Format(Strings.Explore_CouldNotLoadMore, FailureTexts.Catalog(exception.Failure));
        }
        catch (CatalogUnavailableException)
        {
        }
        finally
        {
            if (IsCurrent(generation))
            {
                IsLoadingMore = false;
                CardsChanged();
            }
        }
    }

    private async Task FillAsync(long generation, CancellationToken cancellationToken)
    {
        var limit = Section == CatalogSection.Collection && Filters.HasHeroes ? HeroTries : Tries;
        for (var tries = 0; tries < limit && IsCurrent(generation) && Phase == ExplorePhase.Ready && !_isEnd && MoreFailure is null && Cards.Count < FewCards; tries++)
        {
            await MoreAsync(generation, cancellationToken);
            CanKeepLooking = false;
        }

        if (IsCurrent(generation) && Phase == ExplorePhase.Ready)
        {
            CanKeepLooking = !_isEnd && MoreFailure is null && Cards.Count < FewCards;
        }
    }

    private void Append(IReadOnlyList<CatalogItem> items, AdultContentPolicy policy, IReadOnlyList<CatalogCategory> tree)
    {
        var added = new List<CatalogCard>(items.Count);
        foreach (var item in items.Where(item => _shown.Add(item.Id)))
        {
            added.Add(new CatalogCard(item, Cards.Count + added.Count, policy == AdultContentPolicy.Blur && item.Rating == ContentRating.Adult, _thumbnails, tree, _covers));
        }

        MarkHeld(added);
        foreach (var card in added)
        {
            Cards.Add(card);
        }

        ShowsImages = ImagesNotice is null && Cards.Any(card => card.HasMedia);
        _ = ShowFactsAsync(added, tree, _factsGeneration);
    }

    [RelayCommand]
    private void Retry() => Load();

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private async Task RefreshAsync()
    {
        StartSync(force: true);
        await Syncing;
        Load();
        await Loading;
    }

    private bool CanRefresh() => Phase != ExplorePhase.Blocked && !IsSyncing;

    [RelayCommand]
    private void AskProvider()
    {
        if (_requested is { } query)
        {
            var generation = NextGeneration();
            var inflight = Restart(ref _inflight);
            Loading = ComplementAsync(query, generation, inflight);
        }
    }

    [RelayCommand]
    private async Task AllowAsync(CancellationToken cancellationToken)
    {
        await _consent.ExecuteAsync(DataFlow.GameBananaCatalog, true, cancellationToken);
        Load();
        StartSync(force: false);
    }

    [RelayCommand]
    private async Task AllowImagesAsync(CancellationToken cancellationToken)
    {
        await _consent.ExecuteAsync(DataFlow.GameBananaImages, true, cancellationToken);
        ShowAgain();
    }

    private void ShowAgain()
    {
        if (Results is { } shown && Phase == ExplorePhase.Ready)
        {
            Show(shown, renew: true);
        }
    }

    [RelayCommand]
    private void ClearFilters()
    {
        _applying = true;
        _typing?.Cancel();
        Search = "";
        Filters.OfferRelevance(false);
        Filters.Reset();
        _applying = false;
        OnFiltersChanged();
    }

    partial void OnSearchChanged(string value)
    {
        OnPropertyChanged(nameof(ClearText));
        if (_applying)
        {
            return;
        }

        Filters.OfferRelevance(Section != CatalogSection.Collection && value.Trim().Length > 0);
        var typing = Restart(ref _typing);
        var generation = NextGeneration();
        Loading = TypeAsync(generation, typing);
    }

    partial void OnSelectedSectionChanged(SectionOption value)
    {
        if (_applying || value is null)
        {
            return;
        }

        _sounds?.Stop();
        Filters.Reset();
        Filters.ShowNsfw(NsfwOf(_settings.Get(SettingsRegistry.AdultContent)));
        _tree = Section == CatalogSection.Mod ? _modTree : [];
        LastSync = null;
        SyncProgress = null;
        IsSyncing = _syncs.TryGetValue(Section, out var running) && !running.IsCompleted;
        ScrollOffset = 0;
        ShowsFor(Section);
        OfferFilters();
        Load();
        StartSync(force: false);
    }

    private void ShowsFor(CatalogSection section)
    {
        Filters.ShowsHeroes = section is CatalogSection.Mod or CatalogSection.Collection;
        Filters.ShowsSizes = section == CatalogSection.Collection;
        Filters.ShowsCategories = section != CatalogSection.Collection;
        Filters.ShowsFilters = section != CatalogSection.Collection;
        Filters.OfferLocalSorts(section != CatalogSection.Collection, Search.Trim().Length > 0);
    }

    private static HashSet<ProviderItemId> Held(AppSnapshot snapshot) =>
        [.. snapshot.Entries.Select(entry => entry.Release?.Item).OfType<ProviderItemId>()];

    private void OnLibraryChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.Snapshot) && _library is not null)
        {
            _held = Held(_library.Snapshot);
            MarkHeld(Cards);
        }
    }

    private void OnProgress(Guid operation, OperationProgress progress) =>
        Dispatcher.UIThread.Post(() => CardStates.Progress(Cards, _library!.Snapshot, operation, progress));

    private void MarkHeld(IReadOnlyCollection<CatalogCard> cards)
    {
        if (_library is not null)
        {
            CardStates.MarkChosen(cards, _library.Snapshot);
        }

        _download?.Mark(cards);
    }

    partial void OnLastSyncChanged(CatalogSyncOutcome? value) => UpdateStatuses();

    partial void OnSyncProgressChanged(CatalogSyncProgress? value) => UpdateStatuses();

    partial void OnIsSyncingChanged(bool value) => UpdateStatuses();

    private static string Noun(CatalogSection section, long count) => (section, count == 1) switch
    {
        (CatalogSection.Sound, true) => Strings.Explore_Sound,
        (CatalogSection.Sound, false) => Strings.Explore_SoundsLower,
        (CatalogSection.Wip, true) => Strings.Explore_WipOne,
        (CatalogSection.Wip, false) => Strings.Explore_WipMany,
        (CatalogSection.Collection, true) => Strings.Explore_CollectionOne,
        (CatalogSection.Collection, false) => Strings.Explore_CollectionMany,
        (_, true) => Strings.Common_Mod,
        _ => Strings.Common_Mods,
    };

    private void OnFiltersChanged()
    {
        OnPropertyChanged(nameof(ClearText));
        if (PolicyWanted() is { } policy)
        {
            Loading = SaveAdultThenReloadAsync(policy);
            return;
        }

        LoadUnlessApplying();
    }

    private void OnSortChanged() => LoadUnlessApplying();

    private AdultContentPolicy? PolicyWanted() => (Filters.Nsfw, _settings.Get(SettingsRegistry.AdultContent)) switch
    {
        (NsfwFilter.Hide, not AdultContentPolicy.Hide) => AdultContentPolicy.Hide,
        (NsfwFilter.Show, AdultContentPolicy.Hide) => AdultContentPolicy.Show,
        _ => null,
    };

    private static NsfwFilter NsfwOf(AdultContentPolicy policy) => policy == AdultContentPolicy.Hide ? NsfwFilter.Hide : NsfwFilter.Show;

    private void LoadUnlessApplying()
    {
        if (!_applying)
        {
            Load();
        }
    }

    private CatalogFilters AllFilters()
    {
        var heroes = Filters.ChosenHeroes.Select(Id).ToList();
        var categories = Filters.ChosenCategories.Select(Id).ToList();
        var excludes = Filters.Match.Excludes;
        if (!excludes && heroes.Count > 0 && SkinsRoot is { } skins)
        {
            categories.Remove(skins.Id);
        }

        List<long> chosen = [.. heroes, .. categories];
        return new(excludes ? null : chosen, excludes ? chosen : null, null, Filters.Nsfw == NsfwFilter.Only, Filters.HideOutdated,
            Filters.AddedSince, Filters.UpdatedSince, Filters.Size.Min, Filters.Size.Max);

        static long Id(string key) => long.Parse(key, CultureInfo.InvariantCulture);
    }

    private CatalogSort SortOf => Filters.Sort.Value switch
    {
        BarSort.Relevance => CatalogSort.Relevance,
        BarSort.Trending => CatalogSort.Trending,
        BarSort.Newest => CatalogSort.Newest,
        BarSort.MostDownloaded => CatalogSort.MostDownloaded,
        _ => CatalogSort.Recommended,
    };

    private CatalogQuery Query() => new(Section, Search, SortOf, 1, AllFilters())
    {
        Owned = SortOf == CatalogSort.Recommended ? new OwnedItems(_held.Where(item => item.Section == Section).Select(item => item.Id)) : OwnedItems.None,
    };

    private async Task TypeAsync(long generation, CancellationToken typing)
    {
        var query = Query();
        _requested = query;
        var inflight = Restart(ref _inflight);
        var local = await LoadAsync(query, generation, network: false, inflight);
        try
        {
            await Task.Delay(SearchDelay, _time, typing);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!IsCurrent(generation))
        {
            return;
        }

        if (local is null)
        {
            await LoadAsync(query, generation, network: true, inflight);
        }
        else if (local is { IsLocal: true, Coverage.State: CoverageState.Partial } && query.Text.Length > 0)
        {
            await ComplementAsync(query, generation, inflight);
        }

        await FillAsync(generation, inflight);
    }

    private async Task SaveAdultThenReloadAsync(AdultContentPolicy policy)
    {
        await _update.ExecuteAsync(SettingsRegistry.AdultContent, policy, _loads);
        Load();
        await Loading;
    }

    private void Load()
    {
        var generation = NextGeneration();
        _typing?.Cancel();
        var inflight = Restart(ref _inflight);
        _requested = Query();
        IsSwitching = Phase == ExplorePhase.Ready && Results is { } seen && seen.Page.Query != _requested;
        Loading = LoadAndFillAsync(_requested, generation, inflight);
    }

    private async Task LoadAndFillAsync(CatalogQuery query, long generation, CancellationToken cancellationToken)
    {
        if (await LoadAsync(query, generation, network: true, cancellationToken) is not null)
        {
            await FillAsync(generation, cancellationToken);
        }
    }

    private CancellationToken Restart(ref CancellationTokenSource? source)
    {
        source?.Cancel();
        source?.Dispose();
        source = CancellationTokenSource.CreateLinkedTokenSource(_loads);
        return source.Token;
    }

    private long NextGeneration()
    {
        IsLoadingMore = false;
        return Interlocked.Increment(ref _generation);
    }

    private bool IsCurrent(long generation) => Interlocked.Read(ref _generation) == generation;

    private async Task<CatalogResults?> LoadAsync(CatalogQuery query, long generation, bool network, CancellationToken cancellationToken)
    {
        var ready = Phase == ExplorePhase.Ready && Results is not null;
        var showing = ready && IsOf(query.Section);
        if (ready)
        {
            IsUpdating = network;
        }
        else if (network)
        {
            Phase = ExplorePhase.Loading;
        }

        if (!showing && (ready || network))
        {
            _ = RevealSkeletonAsync(query.Section, cancellationToken);
        }

        try
        {
            var results = await _search.ExecuteAsync(query, network, cancellationToken);
            if (!IsCurrent(generation) || results is null)
            {
                return results;
            }

            Show(results);
            if (results.Page.Freshness.Revalidating && network)
            {
                var fresh = await _search.ExecuteAsync(query, network, cancellationToken);
                if (IsCurrent(generation) && fresh is not null)
                {
                    Show(fresh);
                }
            }

            return results;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (CatalogUnavailableException exception) when (IsCurrent(generation))
        {
            Fail(exception.Failure, showing);
            return null;
        }
        catch (CatalogUnavailableException)
        {
            return null;
        }
        finally
        {
            if (IsCurrent(generation) && (network || Phase == ExplorePhase.Ready))
            {
                IsUpdating = false;
                IsSwitching = false;
                IsSkeletonVisible = false;
            }
        }
    }

    private async Task ComplementAsync(CatalogQuery query, long generation, CancellationToken cancellationToken)
    {
        IsUpdating = true;
        try
        {
            var results = await _complement.ExecuteAsync(query, cancellationToken);
            if (IsCurrent(generation))
            {
                Show(results);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (CatalogUnavailableException exception) when (IsCurrent(generation))
        {
            NoticeTone = StatusTone.Warn;
            Notice = Localized.Format(Strings.Explore_CouldNotAskGameBanana, FailureTexts.Catalog(exception.Failure));
        }
        catch (CatalogUnavailableException)
        {
        }
        finally
        {
            if (IsCurrent(generation))
            {
                IsUpdating = false;
            }
        }
    }

    private bool IsOf(CatalogSection section) => Results is { } seen && seen.Page.Query.Section == section;

    private void Forget()
    {
        Cards.Clear();
        _hiddenAdult = 0;
        CanKeepLooking = false;
        MoreFailure = null;
        Notice = null;
        Results = null;
        UpdateStatuses();
    }

    private async Task RevealSkeletonAsync(CatalogSection section, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(SkeletonDelay, _time, cancellationToken);
            if (Phase == ExplorePhase.Ready && !IsOf(section))
            {
                Forget();
                Phase = ExplorePhase.Loading;
                IsUpdating = false;
                IsSwitching = false;
            }

            IsSkeletonVisible = Phase == ExplorePhase.Loading;
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void StartSync(bool force) => StartSync(Section, force);

    private void StartSync(CatalogSection section, bool force)
    {
        if (_access.Blocked() is not null)
        {
            return;
        }

        if (!force && _syncs.TryGetValue(section, out var running) && !running.IsCompleted)
        {
            return;
        }

        _syncs[section] = SyncAsync(section, force);
    }

    private async Task ResumeAsync(CatalogSection section, DateTimeOffset resumeAt)
    {
        if (!_resuming.Add(section))
        {
            return;
        }

        try
        {
            var wait = resumeAt - _time.GetUtcNow();
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, _time, _lifetime.Token);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            _resuming.Remove(section);
        }

        StartSync(section, force: false);
    }

    private async Task SyncAsync(CatalogSection section, bool force)
    {
        if (Section == section)
        {
            IsSyncing = true;
        }

        var lifetime = _lifetime.Token;
        var progress = new Progress<CatalogSyncProgress>(reported =>
        {
            if (reported.TreeChanged)
            {
                _ = AdoptSavedTreeAsync(section, lifetime);
            }
            else if (Section == reported.Section)
            {
                SyncProgress = reported;
            }
        });
        try
        {
            var outcome = await _sync.ExecuteAsync(section, force, progress, lifetime);
            if (Section == section)
            {
                LastSync = outcome;
            }

            if (outcome.State is { Stopped: CatalogSyncStop.Limited, ResumeAt: { } resumeAt })
            {
                _ = ResumeAsync(section, resumeAt);
            }

            await AdoptSavedTreeAsync(section, lifetime);

            if (section == CatalogSection.Collection && Section == section && IsActive && outcome.State.Complete && !IsScrolled
                && Phase == ExplorePhase.Ready && Results is { Coverage.State: not CoverageState.Complete })
            {
                Load();
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (Section == section)
            {
                IsSyncing = false;
                SyncProgress = null;
            }
        }
    }

    private async Task AdoptSavedTreeAsync(CatalogSection section, CancellationToken cancellationToken)
    {
        if (section != CatalogSection.Mod || _categories is null)
        {
            return;
        }

        try
        {
            var saved = await _categories.ExecuteAsync(CatalogSection.Mod, cancellationToken);
            AdoptModTree(saved.Tree, saved.Heroes);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Show(CatalogResults results, bool renew = false)
    {
        var generation = Interlocked.Read(ref _generation);
        var tree = results.Categories.Count > 0 ? results.Categories : Seen(results.Visible, _tree);
        if (!ReferenceEquals(_tree, tree))
        {
            _tree = tree;
            if (results.Page.Query.Section is CatalogSection.Mod or CatalogSection.Collection)
            {
                AdoptModTree(tree, results.Heroes);
            }
        }

        OfferFilters();
        if (!IsCurrent(generation))
        {
            return;
        }

        var concealAdult = results.Policy == AdultContentPolicy.Blur;
        _policyShown = _settings.Get(SettingsRegistry.AdultContent);
        var visible = results.Visible;
        var entered = new List<CatalogCard>();
        for (var index = 0; index < visible.Count; index++)
        {
            var item = visible[index];
            var concealed = concealAdult && item.Rating == ContentRating.Adult;
            if (!renew && index < Cards.Count && Cards[index].IsConcealed == concealed && Cards[index].Item.Equals(item))
            {
                continue;
            }

            var card = new CatalogCard(item, index, concealed, _thumbnails, results.Categories, _covers);
            entered.Add(card);
            if (index < Cards.Count)
            {
                Cards[index] = card;
            }
            else
            {
                Cards.Add(card);
            }
        }

        while (Cards.Count > visible.Count)
        {
            Cards.RemoveAt(Cards.Count - 1);
        }

        _sounds?.StopUnlessIn(Cards);
        MarkHeld(entered);
        _shown.Clear();
        _shown.UnionWith(visible.Select(item => item.Id));
        _bookmark = results.Bookmark;
        _hiddenAdult = results.HiddenAdult;
        _isEnd = results.Page.IsLastPage && (!results.IsLocal || results.Coverage.State == CoverageState.Complete);
        CanKeepLooking = false;
        MoreFailure = null;
        if (Results?.Page.Query != results.Page.Query)
        {
            Restarted?.Invoke();
        }

        ImagesNotice = Cards.Any(card => card.HasMedia) && _thumbnails?.Blocked() is { } blocked ? FailureTexts.Of(blocked) : null;
        ShowsImages = ImagesNotice is null && Cards.Any(card => card.HasMedia);
        CardsChanged();
        Failure = null;
        Results = results;
        Phase = ExplorePhase.Ready;
        if (LastOpened is not null && !Cards.Any(card => card.Item.Id == LastOpened.Item.Id))
        {
            LastOpened = null;
        }

        var freshness = results.Page.Freshness;
        (Notice, NoticeTone) = freshness switch
        {
            { Fallback: { } fallback } => (FallbackText(fallback, freshness.SavedAt), StatusTone.Warn),
            { Revalidating: true } => (Localized.Format(Strings.Explore_ShowingSavedWhileUpdating, Formats.Date(freshness.SavedAt), Formats.Time(freshness.SavedAt)), StatusTone.Info),
            _ => ((string?)null, StatusTone.Warn),
        };
        UpdateStatuses();
        _ = ShowFactsAsync([.. Cards], results.Categories, ++_factsGeneration);
    }

    private async Task ShowFactsAsync(IReadOnlyList<CatalogCard> added, IReadOnlyCollection<CatalogCategory> tree, long generation)
    {
        var cards = added.Where(card => card.ShowsFigures).ToList();
        if (_facts is null || cards.Count == 0)
        {
            return;
        }

        try
        {
            await Task.Delay(_factsDelay, _time, _lifetime.Token);
            if (generation != _factsGeneration)
            {
                return;
            }

            var found = await _facts.ExecuteAsync(cards[0].Item.Id.Section, [.. cards.Select(card => card.Item.Id.Id)], _lifetime.Token);
            if (generation != _factsGeneration)
            {
                return;
            }

            foreach (var card in cards.Where(card => Cards.Contains(card)))
            {
                if (found.TryGetValue(card.Item.Id.Id, out var facts))
                {
                    card.Apply(facts, tree);
                }
            }
        }
        catch (Exception exception) when (exception is CatalogUnavailableException or OperationCanceledException)
        {
        }
    }

    private static IReadOnlyList<CatalogCategory> Seen(IEnumerable<CatalogItem> items, IReadOnlyList<CatalogCategory> known)
    {
        var seen = items.Select(item => item.Root ?? item.Category)
            .OfType<CatalogCategory>()
            .Where(category => !known.Any(old => old.Id == category.Id))
            .DistinctBy(category => category.Id)
            .ToList();
        return seen.Count == 0 ? known : [.. known, .. seen];
    }

    private void Fail(CatalogFailure failure, bool showing)
    {
        if (failure.Kind is CatalogFailureKind.ConsentDenied)
        {
            Cards.Clear();
            Results = null;
            Notice = null;
            Failure = failure;
            Phase = ExplorePhase.Blocked;
            UpdateStatuses();
            return;
        }

        if (showing && Results is not null)
        {
            NoticeTone = StatusTone.Danger;
            Notice = Localized.Format(Strings.Explore_CouldNotCompleteTheSearch, FailureTexts.Catalog(failure));
            return;
        }

        if (Results is not null)
        {
            Forget();
        }

        Failure = failure;
        Phase = ExplorePhase.Failed;
    }

    private static string FallbackText(CatalogFailure failure, DateTimeOffset savedAt)
    {
        var saved = Localized.Format(Strings.Explore_ShowingWhatWasSavedOn, Formats.Date(savedAt), Formats.Time(savedAt));
        return failure.Kind switch
        {
            CatalogFailureKind.Offline => Localized.Format(Strings.Explore_NoConnectionToGameBanana, saved),
            CatalogFailureKind.Limited when failure.RetryAt is { } retryAt => Localized.Format(Strings.Explore_GameBananaAsksYouToWait, Formats.Time(retryAt), saved),
            _ => $"{FailureTexts.Catalog(failure)} {saved}",
        };
    }

    private void UpdateStatuses()
    {
        Statuses.Clear();
        SyncText = null;
        if (Phase == ExplorePhase.Blocked)
        {
            return;
        }

        var noun = Noun(Section, 2);
        SyncText = !IsSyncing ? null
            : SyncProgress is { Total: > 0 } progress ? Localized.Format(Strings.Explore_SyncingOf, Formats.Count(progress.Seen), Formats.Count(progress.Total), noun)
            : Strings.Explore_Syncing;

        var coverage = Results?.Coverage;
        var syncedAt = LastSync?.State.SyncedAt ?? coverage?.SyncedAt;
        if (syncedAt is { } at && _time.GetUtcNow() - at > StaleAfter)
        {
            Statuses.Add(new(StatusKind.Unchecked, Localized.Format(Strings.Explore_StaleCatalog, Formats.Date(at), Formats.Time(at))));
        }

        switch (LastSync?.State)
        {
            case { Stopped: CatalogSyncStop.Offline } when Results?.Page.Freshness.Fallback is not { Kind: CatalogFailureKind.Offline }:
                Statuses.Add(new(StatusKind.Offline, Strings.Explore_SyncOffline));
                break;
            case { Stopped: CatalogSyncStop.Limited, ResumeAt: { } resume } when resume > _time.GetUtcNow():
                Statuses.Add(new(StatusKind.ReviewRequired, Localized.Format(Strings.Explore_SyncLimited, Formats.Time(resume))));
                break;
            case { Stopped: CatalogSyncStop.WriteFailed }:
                Statuses.Add(new(StatusKind.Failed, Strings.Explore_SyncNotSaved));
                break;
            case { Stopped: CatalogSyncStop.InvalidResponse }:
                Statuses.Add(new(StatusKind.Failed, Strings.Explore_SyncInvalid));
                break;
        }

        if (Results?.Page.Freshness is { NotSaved: true })
        {
            Statuses.Add(new(StatusKind.Failed, Strings.Explore_ReceivedNotSaved));
        }
    }

    private void AdoptModTree(IReadOnlyList<CatalogCategory> tree, IReadOnlyList<CatalogCategory> heroes)
    {
        var sameHeroes = heroes.Count == 0 || heroes.SequenceEqual(_heroTree);
        var sameTree = ReferenceEquals(_modTree, tree) || tree.Count < _modTree.Count;
        if (sameHeroes && sameTree)
        {
            return;
        }

        _heroTree = sameHeroes ? _heroTree : heroes;
        _modTree = sameTree ? _modTree : tree;
        if (Section == CatalogSection.Mod && !sameTree)
        {
            _tree = tree;
        }

        OfferFilters();
    }

    private void OfferFilters()
    {
        static FilterChoice Choice(CatalogCategory category, string text) => new(category.Id.ToString(CultureInfo.InvariantCulture), text, category.Icon);

        Filters.Offer(
            Filters.ShowsHeroes ? [.. _heroTree.Select(hero => Choice(hero, hero.Name))] : [],
            [.. _tree.Where(category => category.ParentId is null).Select(root => Choice(root with { Icon = null }, CatalogCard.CategoryText(root)))]);
    }

    private CatalogCategory? SkinsRoot => _modTree.FirstOrDefault(category => CatalogTag.IsRoot(category, CatalogKind.Skin));

    private void CardsChanged()
    {
        OnPropertyChanged(nameof(HasCards));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(CanAskProvider));
        OnPropertyChanged(nameof(IsPlainEmpty));
        OnPropertyChanged(nameof(EmptyText));
    }
}
