using System.ComponentModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Inspection.Media;
using FrogLock.Core.Operations;
using FrogLock.Core.Settings;
using FrogLock.Core.Stats;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.Explore;
using FrogLock.Desktop.Features.Filters;
using FrogLock.Desktop.Features.ModFiles;
using FrogLock.Desktop.Features.Settings;
using FrogLock.Desktop.Features.Stats;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Features.Home;

public sealed partial class HomeTrend(CatalogCard card, ThumbnailSource? banner) : ObservableObject
{
    public CatalogCard Card { get; } = card;

    [ObservableProperty]
    public partial ThumbnailSource? Banner { get; private set; } = banner;

    [ObservableProperty]
    public partial ThumbnailSource? Original { get; private set; }

    internal Uri? OriginalImage { get; } = card.Item.Image is { } original && original != banner?.Image ? original : null;

    internal void ShowOriginal(RequestThumbnail thumbnails) =>
        Original = new ThumbnailSource(thumbnails, OriginalImage!, ThumbnailSpec.Hero) { OnDiskOnly = true };

    internal void ForgetOriginal() => Original = null;

    internal void AskImagesAgain()
    {
        Banner = Banner is { } known ? new(known.Request, known.Image, known.Spec) : null;
        ForgetOriginal();
        Card.AskHeroIconAgain();
    }
}

public sealed partial class HomeViewModel(HomeStatus status, GetTrends trends, SyncCatalog sync, GetCategories categories, GetCardFacts cardFacts,
    GetHeroRoster roster, CatalogAccess access, CurrentSettings settings, AppState library, OperationQueue queue, Overlays overlays, INavigator navigator,
    DownloadRecommended download, RequestThumbnail thumbnails, StatsImages portraitImages, IsolationState isolation, AppUpdateState appUpdate, TimeProvider time,
    ILogger<HomeViewModel> logger) : ScreenViewModel
{
    private readonly RecentFailures _failures = new(time);
    private CancellationToken _loads;

    private CancellationTokenSource? _reading;

    private CancellationTokenSource? _watching;

    private bool _isolated;

    private IReadOnlyList<CatalogCategory> _tree = [];
    private IReadOnlyList<CatalogCategory> _heroes = [];

    private Dictionary<string, HeroInfo> _portraits = [];
    private List<HeroTile> _tiles = [];

    public HomeStatus Status { get; } = status;

    public Carousel Carousel { get; } = new();

    public HeroPages Heroes { get; } = new();

    public Overlays Overlays => overlays;

    public string VersionText => Localized.Format(Strings.Settings_FrogLock, appUpdate.Installed.Text);

    [ObservableProperty]
    public partial IReadOnlyList<HomeTrend> Trends { get; private set; } = [];

    [ObservableProperty]
    public partial HomeTrend? Current { get; private set; }

    [ObservableProperty]
    public partial bool IsWaiting { get; private set; }

    [ObservableProperty]
    public partial bool IsWaitingForHeroes { get; private set; }

    [ObservableProperty]
    public partial bool IsBlocked { get; private set; }

    [ObservableProperty]
    public partial string? FailureText { get; private set; }

    [ObservableProperty]
    public partial string? HeroesFailureText { get; private set; }

    internal Task Refreshing { get; private set; } = Task.CompletedTask;

    internal Task ReadingOriginals { get; private set; } = Task.CompletedTask;

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        Carousel.IsAutomatic = settings.Get(SettingsRegistry.Motion) != MotionPreference.Reduced;
        Carousel.PropertyChanged += OnCarouselChanged;
        library.PropertyChanged += OnLibraryChanged;
        queue.ProgressChanged += OnProgress;
        _isolated = isolation.IsAvailable;
        isolation.PropertyChanged += OnIsolationChanged;
        Mark(Trends);
        CardStates.CatchUp(library);
        foreach (var trend in Trends)
        {
            trend.ForgetOriginal();
        }

        Refresh();
        ReadOriginals();
    }

    protected override void OnDeactivated()
    {
        Carousel.PropertyChanged -= OnCarouselChanged;
        library.PropertyChanged -= OnLibraryChanged;
        queue.ProgressChanged -= OnProgress;
        isolation.PropertyChanged -= OnIsolationChanged;
    }

    internal override void ReturnToStart()
    {
        Carousel.Restart();
        Heroes.ReturnToStart();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task DownloadAsync()
    {
        if (Current?.Card is { } card && !await download.ExecuteAsync(card, _loads))
        {
            navigator.NavigateTo(new ModDetailRoute(card.Item.Id));
        }
    }

    [RelayCommand]
    private void OpenPage()
    {
        if (Current is { } trend)
        {
            navigator.NavigateTo(new ModDetailRoute(trend.Card.Item.Id));
        }
    }

    [RelayCommand]
    private void SeeAll() => OpenExplore.AtTrending(navigator);

    [RelayCommand]
    private void OpenHero(HeroTile hero) => OpenExplore.AtHero(navigator, hero.Name);

    [RelayCommand]
    private void OpenPrivacy() => OpenSettings.At(navigator, SettingsSection.Privacy);

    [RelayCommand]
    private void OpenUpdates() => OpenSettings.Version(navigator);

    [RelayCommand]
    private Task RetryAsync()
    {
        _failures.Forget();
        Refresh();
        return Refreshing;
    }

    private void Refresh()
    {
        IsBlocked = access.Blocked() is not null;
        if (IsBlocked)
        {
            Forget();
            return;
        }

        if (_failures.MayAsk(HomeReading.Trends))
        {
            FailureText = null;
        }

        IsWaiting = Trends.Count == 0 && FailureText is null;
        var asksHeroes = _failures.MayAsk(HomeReading.Heroes);
        if (asksHeroes)
        {
            HeroesFailureText = null;
        }

        IsWaitingForHeroes = _heroes.Count == 0 && asksHeroes;
        var reading = NextReading();
        var saved = ShowPortraitsAsync(network: false, reading);
        var heroes = ObserveAsync(ReadHeroesAsync(saved, reading), HomeReading.Heroes, reading);
        Refreshing = Task.WhenAll(heroes, ObserveAsync(ReadTrendsAsync(heroes, reading), HomeReading.Trends, reading),
            ObserveAsync(ReadPortraitsAsync(saved, reading), HomeReading.Portraits, reading));
    }

    private CancellationToken NextReading()
    {
        _reading?.Cancel();
        _reading?.Dispose();
        _reading = CancellationTokenSource.CreateLinkedTokenSource(_loads);
        return _reading.Token;
    }

    private void Forget()
    {
        _failures.Forget();
        FailureText = null;
        HeroesFailureText = null;
        IsWaiting = false;
        IsWaitingForHeroes = false;
        Trends = [];
        Carousel.Show(0, 0);
        Current = null;
        _heroes = [];
        OfferHeroes();
    }

    private async Task ReadTrendsAsync(Task heroes, CancellationToken loads)
    {
        try
        {
            if (await trends.ExecuteAsync(network: false, loads) is { } saved)
            {
                Show(saved, loads);
            }

            if (!_failures.MayAsk(HomeReading.Trends))
            {
                return;
            }

            var fresh = await trends.ExecuteAsync(network: true, loads);
            Show(fresh!, loads);
            IsWaiting = false;
            if (fresh!.Freshness.Fallback is { } failure)
            {
                _failures.Add(HomeReading.Trends, failure.RetryAt);
                return;
            }

            await NameHeroesAsync(heroes, loads);
        }
        catch (Exception exception) when (exception is not OperationCanceledException && !loads.IsCancellationRequested)
        {
            _failures.Add(HomeReading.Trends, (exception as CatalogUnavailableException)?.Failure.RetryAt);
            if (Trends.Count == 0)
            {
                FailureText = FailureTexts.Of(exception);
            }

            if (exception is not CatalogUnavailableException)
            {
                throw;
            }
        }
        finally
        {
            if (!loads.IsCancellationRequested)
            {
                IsWaiting = false;
            }
        }
    }

    private async Task NameHeroesAsync(Task heroes, CancellationToken loads)
    {
        if (_heroes.Count == 0)
        {
            await heroes;
            loads.ThrowIfCancellationRequested();
        }

        List<CatalogCard> cards = [.. Trends.Select(trend => trend.Card)];
        if (!cards.Exists(card => card.LacksHero) || !_failures.MayAsk(HomeReading.HeroNames))
        {
            return;
        }

        IReadOnlyDictionary<long, CardFacts> found;
        try
        {
            found = await cardFacts.ExecuteAsync(CatalogSection.Mod, [.. cards.Select(card => card.Item.Id.Id)], loads);
        }
        catch (CatalogUnavailableException exception) when (!loads.IsCancellationRequested)
        {
            _failures.Add(HomeReading.HeroNames, exception.Failure.RetryAt);
            return;
        }

        loads.ThrowIfCancellationRequested();
        foreach (var card in cards)
        {
            if (found.TryGetValue(card.Item.Id.Id, out var facts))
            {
                card.Apply(facts, _tree);
            }
        }
    }

    private async Task ReadHeroesAsync(Task portraits, CancellationToken loads)
    {
        try
        {
            await portraits.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
            await ShowHeroesAsync(loads);
            if (_heroes.Count > 0 || !_failures.MayAsk(HomeReading.Heroes))
            {
                return;
            }

            var read = await sync.ReadHeroesAsync(loads);
            await ShowHeroesAsync(loads);
            if (_heroes.Count == 0)
            {
                _failures.Add(HomeReading.Heroes, read.State.ResumeAt);
                HeroesFailureText = WhyNoHeroes(read);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException && !loads.IsCancellationRequested && _heroes.Count == 0)
        {
            HeroesFailureText = FailureTexts.Of(exception);
            throw;
        }
        finally
        {
            if (!loads.IsCancellationRequested)
            {
                IsWaitingForHeroes = false;
            }
        }
    }

    private static string? WhyNoHeroes(CatalogSyncOutcome read) => (read.Result, read.State.Stopped) switch
    {
        (CatalogSyncResult.Waiting, _) or (CatalogSyncResult.Stopped, CatalogSyncStop.Limited) =>
            FailureTexts.Catalog(new CatalogFailure(CatalogFailureKind.Limited, RetryAt: read.State.ResumeAt)),
        (CatalogSyncResult.Stopped, CatalogSyncStop.Offline) => FailureTexts.Catalog(new CatalogFailure(CatalogFailureKind.Offline)),
        (CatalogSyncResult.Stopped, CatalogSyncStop.WriteFailed) => Strings.Explore_SyncNotSaved,
        (CatalogSyncResult.Stopped, _) => FailureTexts.Catalog(new CatalogFailure(CatalogFailureKind.InvalidResponse)),
        _ => null,
    };

    private async Task ShowHeroesAsync(CancellationToken loads)
    {
        var saved = await categories.ExecuteAsync(CatalogSection.Mod, loads);
        loads.ThrowIfCancellationRequested();
        Learn(saved.Tree);
        _heroes = saved.Heroes;
        if (_heroes.Count > 0)
        {
            (IsWaitingForHeroes, HeroesFailureText) = (false, null);
        }

        OfferHeroes();
    }

    private async Task ReadPortraitsAsync(Task saved, CancellationToken loads)
    {
        await saved;
        if (_failures.MayAsk(HomeReading.Portraits) && await ShowPortraitsAsync(network: true, loads) is { IsFallback: true })
        {
            _failures.Add(HomeReading.Portraits);
        }
    }

    private async Task<HeroRosterReading> ShowPortraitsAsync(bool network, CancellationToken loads)
    {
        var read = await Task.Run(() => roster.ExecuteAsync(network, loads), loads);
        loads.ThrowIfCancellationRequested();
        _portraits = [];
        foreach (var hero in read.Heroes.Where(hero => hero.Portrait is not null))
        {
            _portraits.TryAdd(HeroName.Key(hero.Name), hero);
        }

        OfferHeroes();
        return read;
    }

    private void Show(Trends found, CancellationToken loads)
    {
        loads.ThrowIfCancellationRequested();
        Learn(found.Tree);
        List<HomeTrend> shown = [.. found.Items.Select(TrendOf)];
        if (shown.Count > 0)
        {
            (IsWaiting, FailureText) = (false, null);
        }

        if (shown.SequenceEqual(Trends))
        {
            return;
        }

        Mark(shown);
        var watched = Current?.Card.Item.Id;
        var at = shown.FindIndex(trend => trend.Card.Item.Id == watched);
        Trends = shown;
        Carousel.Show(shown.Count, Math.Max(0, at), keepsLine: at >= 0);
        if (at < 0)
        {
            Carousel.Restart();
        }

        Current = shown.ElementAtOrDefault(Carousel.Index);
    }

    private HomeTrend TrendOf(CatalogItem item, int index) =>
        Trends.FirstOrDefault(trend => trend.Card.Item with { Metrics = item.Metrics } == item)
        ?? new HomeTrend(new CatalogCard(item, index, concealed: false, thumbnails, _tree),
            item.QuickImage is { } image ? new ThumbnailSource(thumbnails, image, ThumbnailSpec.Hero) : null);

    private void Learn(IReadOnlyList<CatalogCategory> tree)
    {
        if (tree.Count >= _tree.Count)
        {
            _tree = tree;
        }

        foreach (var trend in Trends)
        {
            trend.Card.Learn(_tree);
        }
    }

    private void OfferHeroes()
    {
        _tiles = [.. _heroes.Select(TileOf)];
        Heroes.Offer(_tiles);
    }

    private HeroTile TileOf(CatalogCategory hero)
    {
        var portrait = _portraits.GetValueOrDefault(HeroName.Key(hero.Name)) is { } known ? portraitImages.Portrait(known) : null;
        var image = portrait ?? (hero.Icon is { } head ? new ThumbnailSource(thumbnails, head, ThumbnailSpec.Card) : null);
        return _tiles.Find(tile => tile.Name == hero.Name && tile.IsPortrait == portrait is not null && tile.Image?.Image == image?.Image)
            ?? new HeroTile(hero.Name, image, portrait is not null);
    }

    private void Mark(IEnumerable<HomeTrend> marked)
    {
        List<CatalogCard> cards = [.. marked.Select(trend => trend.Card)];
        CardStates.MarkChosen(cards, library.Snapshot);
        download.Mark(cards);
    }

    private void OnCarouselChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Carousel.Index))
        {
            Current = Trends.ElementAtOrDefault(Carousel.Index);
        }
    }

    private void OnLibraryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.Snapshot))
        {
            Mark(Trends);
        }
    }

    private void OnIsolationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(IsolationState.IsAvailable) || isolation.IsAvailable == _isolated)
        {
            return;
        }

        _isolated = isolation.IsAvailable;
        if (!_isolated)
        {
            return;
        }

        foreach (var trend in Trends)
        {
            trend.AskImagesAgain();
        }

        foreach (var tile in _tiles)
        {
            tile.AskImageAgain();
        }

        ReadOriginals();
    }

    private void OnProgress(Guid operation, OperationProgress progress) =>
        Dispatcher.UIThread.Post(() => CardStates.Progress(Trends.Select(trend => trend.Card), library.Snapshot, operation, progress));

    partial void OnCurrentChanged(HomeTrend? oldValue, HomeTrend? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.Card.PropertyChanged -= OnCurrentCardChanged;
        }

        if (newValue is not null)
        {
            newValue.Card.PropertyChanged += OnCurrentCardChanged;
        }

        HoldWhileItArrives();
        _watching?.Cancel();
        ReadOriginals();
    }

    private void ReadOriginals()
    {
        if (ReadingOriginals.IsCompleted)
        {
            ReadingOriginals = ObserveAsync(ReadOriginalsAsync(), HomeReading.Originals, _loads);
        }
    }

    private async Task ReadOriginalsAsync()
    {
        while (!_loads.IsCancellationRequested && Current is { Original: null, OriginalImage: { } image } watched && _failures.MayAsk(image)
            && thumbnails.Blocked() is null)
        {
            using var watching = CancellationTokenSource.CreateLinkedTokenSource(_loads);
            _watching = watching;
            try
            {
                if (await Task.Run(() => thumbnails.ExecuteAsync(image, ThumbnailSpec.Hero, watching.Token, place: long.MaxValue), watching.Token) is null)
                {
                    _failures.Add(image);
                }
                else
                {
                    watched.ShowOriginal(thumbnails);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
                _failures.Add(image);
                throw;
            }
            finally
            {
                _watching = null;
            }
        }
    }

    private void OnCurrentCardChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CatalogCard.State) or nameof(CatalogCard.IsAsked))
        {
            HoldWhileItArrives();
        }
    }

    private void HoldWhileItArrives() => Carousel.Hold(CarouselHold.Download,
        Current?.Card is { IsAsked: true } or { State: CardState.Queued or CardState.Downloading or CardState.Waiting or CardState.Checking });

    private async Task ObserveAsync(Task reading, HomeReading what, CancellationToken loads)
    {
        try
        {
            await reading;
        }
        catch (OperationCanceledException)
        {
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            ReadFailedLog(logger, exception, what);
            if (!loads.IsCancellationRequested)
            {
                _failures.Add(what);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Inicio no pudo leer: {What}")]
    private static partial void ReadFailedLog(ILogger logger, Exception exception, HomeReading what);
}
