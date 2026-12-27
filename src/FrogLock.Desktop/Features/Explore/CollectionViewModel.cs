using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Catalog;
using FrogLock.Core.Common;
using FrogLock.Core.Inspection.Media;
using FrogLock.Core.Operations;
using FrogLock.Core.Profiles;
using FrogLock.Core.Settings;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Features.ModFiles;
using FrogLock.Desktop.Features.Profiles;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Explore;

public sealed partial class CollectionViewModel(ProviderItemId collection, ReadCollectionItems read, GetCategories categories, GetCardFacts facts,
    CollectionInstalls installs, IProfileStore profiles, CurrentSettings settings, AppState state, InstallationState installations,
    INavigator navigator, Overlays overlays, OperationQueue queue, CatalogAccess access, DownloadRecommended download, RequestThumbnail? thumbnails = null,
    GetCollectionCover? covers = null, SoundPlayer? sounds = null) : ScreenViewModel
{
    private readonly ObservableCollection<CollectionTab> _tabs =
        [new(CollectionShow.All), new(CollectionShow.NotDownloaded), new(CollectionShow.InMyMods)];

    private readonly CollectionTab _unavailable = new(CollectionShow.Unavailable);
    private IReadOnlyList<CatalogItem> _wanted = [];
    private Profile? _profile;

    private readonly Dictionary<CatalogCard, CardState> _places = new(ReferenceEqualityComparer.Instance);
    private CatalogItem? _item;
    private bool _startWhenRead;
    private AdultContentPolicy _policy;
    private CancellationToken _loads;

    public ObservableCollection<CatalogCard> Cards { get; } = [];

    public ObservableCollection<CatalogCard> Shown { get; } = [];

    [ObservableProperty]
    public partial string Filter { get; set; } = "";

    public IReadOnlyList<CollectionTab> Tabs => _tabs;

    [ObservableProperty]
    public partial CollectionTab? SelectedTab { get; set; }

    [ObservableProperty]
    public partial CoverSource? Cover { get; private set; }

    [ObservableProperty]
    public partial string Initials { get; private set; } = "";

    [ObservableProperty]
    public partial string Name { get; private set; } = "";

    [ObservableProperty]
    public partial string Kicker { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    public partial bool IsReading { get; private set; } = true;

    [ObservableProperty]
    public partial string? ReadingText { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    public partial string? Failure { get; private set; }

    [ObservableProperty]
    public partial string ActionText { get; private set; } = Strings.Collection_Download;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    public partial bool HasPending { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    public partial string? ProgressText { get; private set; }

    [ObservableProperty]
    public partial string? StatusText { get; private set; }

    [ObservableProperty]
    public partial StatusKind StatusKind { get; private set; } = StatusKind.InProgress;

    [ObservableProperty]
    public partial CollectionTally Tally { get; private set; } = CollectionTally.Of([]);

    [ObservableProperty]
    public partial double ArrivedFraction { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<CollectionFigure> Figures { get; private set; } = [];

    [ObservableProperty]
    public partial string? CountText { get; private set; }

    [ObservableProperty]
    public partial string? InMyModsText { get; private set; }

    [ObservableProperty]
    public partial string OpenProfileText { get; private set; } = "";

    [ObservableProperty]
    public partial string Explanation { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<string> Notes { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageAddress))]
    public partial string? PageFailure { get; private set; }

    public string? PageAddress => PageFailure is null ? null : access.PageOf(collection)?.Address.AbsoluteUri;

    public Func<ProviderPage, Task<bool>>? OpenPage { get; set; }

    public bool IsEmpty => IsRead && _wanted.Count == 0;

    public bool ShowsReceipt => IsRead && _profile is not null && _wanted.Count > 0;

    public bool ShowsCounts => IsRead && _wanted.Count > 0 && !ShowsReceipt;

    public bool ShowsDownload => IsRead ? HasPending && (_profile is null || ProgressText is null) : _profile is null;

    public bool ShowsOrigin => !ShowsReceipt && access.PageOf(collection) is not null;

    public bool HasNoMatches => IsRead && _wanted.Count > 0 && Shown.Count == 0;

    private bool IsRead => !IsReading && Failure is null;

    public string? BlockedReason => installations.IsLoaded && installations.Selected is null ? Strings.Library_WithoutAnInstallationTheLibrary : null;

    internal Task Loading { get; private set; } = Task.CompletedTask;

    internal Task Starting { get; private set; } = Task.CompletedTask;

    private int Unsupported { get; set; }

    private int HiddenAdult { get; set; }

    public void Introduce(CatalogItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _item = item;
        Name = item.Name;
        Initials = Formats.Initials(item.Name);
        Kicker = item.Author is { } author ? Localized.Format(Strings.Collection_Kicker, author) : Strings.Explore_CollectionTag;
        ShowCover();
        ShowProgress(ReadOwn());
    }

    private void ShowCover()
    {
        var seen = _item is { } item && (item.Rating != ContentRating.Adult || settings.Get(SettingsRegistry.AdultContent) == AdultContentPolicy.Show);
        Cover = seen ? Cover ?? CatalogCard.CoverOf(_item!, thumbnails, covers) : null;
    }

    public void StartWhenRead()
    {
        _startWhenRead = true;
        StartIfAsked();
    }

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        state.PropertyChanged += OnStateChanged;
        installations.PropertyChanged += OnInstallationChanged;
        installs.Changed += OnInstallsChanged;
        queue.ProgressChanged += OnProgress;
        if (Failure is not null || settings.Get(SettingsRegistry.AdultContent) != _policy || IsReading)
        {
            Loading = LoadAsync(loads);
        }

        SelectedTab ??= _tabs[0];
        ShowCover();
        Update();
        CardStates.CatchUp(state);
    }

    protected override void OnDeactivated()
    {
        state.PropertyChanged -= OnStateChanged;
        installations.PropertyChanged -= OnInstallationChanged;
        installs.Changed -= OnInstallsChanged;
        queue.ProgressChanged -= OnProgress;
        sounds?.Stop();
        _startWhenRead = false;
    }

    [RelayCommand]
    private void Back() => navigator.Leave();

    [RelayCommand]
    private void Retry() => Loading = LoadAsync(CancellationToken.None);

    [RelayCommand]
    private void Open(CatalogCard card) => navigator.NavigateTo(new ModDetailRoute(card.Item.Id));

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task PlayAsync(CatalogCard card) => sounds?.ToggleAsync(card) ?? Task.CompletedTask;

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task DownloadOneAsync(CatalogCard card)
    {
        if (!await download.ExecuteAsync(card, _loads))
        {
            navigator.NavigateTo(new ModDetailRoute(card.Item.Id));
        }
    }

    [RelayCommand]
    private void ViewQueue() => navigator.NavigateTo(new ActivityRoute());

    [RelayCommand]
    private void OpenProfile()
    {
        if (_profile is { } profile)
        {
            navigator.NavigateTo(new ProfilesRoute());
            (navigator.Current as ProfilesViewModel)?.Reveal(profile.Id);
        }
    }

    [RelayCommand]
    private async Task OpenOriginAsync()
    {
        if (access.PageOf(collection) is { } page)
        {
            PageFailure = OpenPage is { } open && await open(page) ? null : Strings.ModDetail_TheBrowserDidNotOpen;
        }
    }

    partial void OnFilterChanged(string value) => Arrange();

    partial void OnSelectedTabChanged(CollectionTab? value) => Arrange();

    [RelayCommand(CanExecute = nameof(CanDownload))]
    private Task DownloadAsync() => Starting = StartAsync();

    private bool CanDownload() => IsRead && HasPending && ProgressText is null && installations.Selected is not null;

    private Task StartAsync()
    {
        if (_item is { } item)
        {
            overlays.Open(new CollectionDownloadRoute(item, Pending()));
        }

        return Task.CompletedTask;
    }

    private void StartIfAsked()
    {
        if (_startWhenRead && DownloadCommand.CanExecute(null))
        {
            _startWhenRead = false;
            DownloadCommand.Execute(null);
        }
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        IsReading = true;
        Failure = null;
        _policy = settings.Get(SettingsRegistry.AdultContent);
        ShowProgress(ReadOwn());
        try
        {
            var tree = (await categories.ExecuteAsync(CatalogSection.Mod, cancellationToken)).Tree;
            var progress = new Progress<CollectionContent>(content => Show(content, tree, ReadOwn()));
            var content = await read.ExecuteAsync(collection, ((IProgress<CollectionContent>)progress).Report, cancellationToken);
            var own = ReadOwn();
            Show(content, tree, own);
            IsReading = false;
            ReadingText = null;
            ShowProgress(own);
            StartIfAsked();
            await ShowFactsAsync(tree, cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
        catch (CatalogUnavailableException exception)
        {
            Failure = FailureTexts.Catalog(exception.Failure);
            IsReading = false;
            ReadingText = null;
            ShowProgress(ReadOwn());
        }
    }

    private void Show(CollectionContent content, IReadOnlyList<CatalogCategory> tree, OwnProfile own)
    {
        if (!content.IsComplete && (!IsReading || content.Items.Count < _wanted.Count + HiddenAdult))
        {
            return;
        }

        _wanted = _policy == AdultContentPolicy.Hide ? [.. content.Items.Where(item => item.Rating != ContentRating.Adult)] : content.Items;
        HiddenAdult = content.Items.Count - _wanted.Count;
        Unsupported = content.Unsupported;
        ReadingText = content.IsComplete ? null
            : Localized.Format(Strings.Collection_Reading, Formats.Count(content.Items.Count + content.Unsupported), Formats.Count(content.TotalCount));
        for (var index = 0; index < _wanted.Count; index++)
        {
            var item = _wanted[index];
            var concealed = _policy == AdultContentPolicy.Blur && item.Rating == ContentRating.Adult;
            if (index < Cards.Count && Cards[index].Item.Id == item.Id && Cards[index].IsConcealed == concealed)
            {
                continue;
            }

            var card = new CatalogCard(item, index, concealed, thumbnails, tree: tree);
            if (index < Cards.Count)
            {
                Cards[index] = card;
            }
            else
            {
                Cards.Add(card);
            }
        }

        while (Cards.Count > _wanted.Count)
        {
            Cards.RemoveAt(Cards.Count - 1);
        }

        Mark(own);
    }

    private async Task ShowFactsAsync(IReadOnlyList<CatalogCategory> tree, CancellationToken cancellationToken)
    {
        foreach (var section in Cards.Where(card => !card.IsConcealed).GroupBy(card => card.Item.Id.Section).ToList())
        {
            try
            {
                var found = await facts.ExecuteAsync(section.Key, [.. section.Select(card => card.Item.Id.Id)], cancellationToken);
                foreach (var card in section)
                {
                    if (found.TryGetValue(card.Item.Id.Id, out var known))
                    {
                        card.Apply(known, section.Key == CatalogSection.Mod ? tree : []);
                    }
                }
            }
            catch (CatalogUnavailableException)
            {
            }
        }
    }

    private void OnStateChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.Snapshot))
        {
            Update();
        }
    }

    private void OnInstallationChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(BlockedReason));
        DownloadCommand.NotifyCanExecuteChanged();
    }

    private void OnProgress(Guid operation, OperationProgress progress) =>
        Dispatcher.UIThread.Post(() => CardStates.Progress(Cards, state.Snapshot, operation, progress));

    private void OnInstallsChanged() => Dispatcher.UIThread.Post(Update);

    private void Update()
    {
        var own = ReadOwn();
        Mark(own);
        ShowProgress(own);
    }

    private void Mark(OwnProfile own)
    {
        CardStates.Mark(Cards, state.Snapshot, own.Entries, installs.HoldsOf(collection));
        download.Mark(Cards);
        Place(own);
        Arrange();
    }

    private void Place(OwnProfile own)
    {
        var snapshot = state.Snapshot;
        var review = snapshot.ReviewRequired.Select(entry => entry.Id).ToHashSet();
        var library = new Dictionary<ProviderItemId, CardState>();
        foreach (var entry in snapshot.Entries)
        {
            if (entry.Release?.Item is { } item)
            {
                var place = own.Entries.Contains(entry.Id) ? CardState.Active : review.Contains(entry.Id) ? CardState.NeedsReview : CardState.InLibrary;
                if (!library.TryGetValue(item, out var known) || Rank(place) > Rank(known))
                {
                    library[item] = place;
                }
            }
        }

        _places.Clear();
        foreach (var card in Cards)
        {
            _places[card] = library.GetValueOrDefault(card.Item.Id, card.State);
        }

        static int Rank(CardState place) => place switch
        {
            CardState.Active => 2,
            CardState.NeedsReview => 1,
            _ => 0,
        };
    }

    private CardState PlaceOf(CatalogCard card) => _places.GetValueOrDefault(card, card.State);

    private void Arrange()
    {
        var term = Filter.Trim();
        var matches = Cards.Where(card => (SelectedTab?.Has(PlaceOf(card)) ?? true) && (term.Length == 0 || Says(card.Name, term) || Says(card.Author, term))).ToHashSet();
        var at = 0;
        foreach (var card in Cards.Where(matches.Contains))
        {
            while (at < Shown.Count && !matches.Contains(Shown[at]))
            {
                Shown.RemoveAt(at);
            }

            if (at >= Shown.Count || Shown[at] != card)
            {
                Shown.Insert(at, card);
            }

            at++;
        }

        while (Shown.Count > at)
        {
            Shown.RemoveAt(Shown.Count - 1);
        }

        sounds?.StopUnlessIn(Shown);
        OnPropertyChanged(nameof(HasNoMatches));
    }

    private static bool Says(string text, string term) =>
        CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, term, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    private OwnProfile ReadOwn() =>
        profiles.OfCollection(collection) is { } profile
            ? new(profile, profiles.GlobalLayer().Entries.Concat(profiles.Draft(profile.Id).Entries).ToHashSet())
            : new(null, new HashSet<Guid>());

    private List<CatalogItem> Pending() =>
        [.. _wanted.Where((_, at) => _profile is null ? PlaceOf(Cards[at]) != CardState.Unavailable : PlaceOf(Cards[at]) is CardState.None or CardState.Failed)];

    private int Waiting()
    {
        var snapshot = state.Snapshot;
        var blocked = snapshot.Entries
            .Where(entry => snapshot.Facts.GetValueOrDefault(entry.Id)?.CannotChoose is ChoiceBlock.ReviewRequired or ChoiceBlock.WaitingForSelection)
            .Select(entry => entry.Release?.Item).OfType<ProviderItemId>().ToHashSet();
        return Cards.Count(card => PlaceOf(card) is CardState.InLibrary or CardState.NeedsReview or CardState.Active && blocked.Contains(card.Item.Id));
    }

    private void ShowProgress(OwnProfile own)
    {
        var profile = _profile = own.Profile;
        var starting = installs.IsStarting(collection);
        var onTheirWay = installs.OnTheirWay();
        var moving = starting || (profile is not null && onTheirWay.Count > 0 && profiles.AwaitedBy(profile.Id).Any(onTheirWay.Contains));
        var tally = CollectionTally.Of(Cards.Select(PlaceOf).Select((place, at) => place == CardState.None && onTheirWay.Contains(Cards[at].Item.Id) ? CardState.Queued : place));
        var total = tally.Total(starting);
        var pending = Pending().Count;
        var toDownload = profile is null
            ? _wanted.Where((_, at) => PlaceOf(Cards[at]) is not (CardState.Unavailable or CardState.InLibrary or CardState.Active or CardState.NeedsReview)).Count()
            : pending;
        Tally = IsRead ? tally : CollectionTally.Of([]);
        ArrivedFraction = IsRead && total > 0 ? (double)tally.Arrived / total : 0;
        HasPending = pending > 0;
        ProgressText = moving && IsRead ? Localized.Format(Strings.Collection_Downloading, tally.Arrived, total) : null;
        ActionText = !IsRead ? Strings.Collection_Download
            : profile is not null ? Localized.Format(Strings.Collection_DownloadRest, pending)
            : toDownload <= 1 ? Strings.Collection_Download
            : Localized.Format(Strings.Collection_DownloadAll, Formats.Count(toDownload));
        var waiting = profile is null ? 0 : Waiting();
        var isReady = ShowsReceipt && !moving && pending == 0 && tally is { Moving: 0, Active: > 0 } && tally.Active == tally.Wanted - tally.Unavailable
            && waiting == 0;
        StatusKind = isReady ? StatusKind.Prepared : StatusKind.InProgress;
        StatusText = ProgressText ?? (isReady ? Strings.Collection_Ready : null);
        Explanation = profile is null ? Localized.Format(Strings.Collection_Explains, Name)
            : IsRead ? Localized.Format(Strings.Collection_ActiveIn, tally.Active, _wanted.Count, profile.Name)
            : "";
        OpenProfileText = profile is null ? "" : Localized.Format(Strings.Collection_OpenProfile, profile.Name);
        CountText = _wanted.Count == 1 ? Strings.Explore_ItemCountOne : Localized.Format(Strings.Explore_ItemCount, Formats.Count(_wanted.Count));
        InMyModsText = Localized.Format(Strings.Collection_InMyModsCount, Formats.Count(tally.Arrived));
        ShowFigures(tally);
        ShowNotes(tally, waiting, Cards.Count(card => PlaceOf(card) == CardState.Paused), canAskAgain: !moving);
        ShowTabs();
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(ShowsReceipt));
        OnPropertyChanged(nameof(ShowsCounts));
        OnPropertyChanged(nameof(ShowsDownload));
        OnPropertyChanged(nameof(ShowsOrigin));
        OnPropertyChanged(nameof(HasNoMatches));
        DownloadCommand.NotifyCanExecuteChanged();
    }

    private void ShowFigures(CollectionTally tally)
    {
        var figures = new List<CollectionFigure>();
        if (ShowsReceipt)
        {
            figures.Add(new(Localized.Format(Strings.Collection_OfTotal, Formats.Count(tally.Asked), Formats.Count(tally.Wanted)), Strings.Collection_AddedToQueue));
            figures.Add(new(Formats.Count(tally.Active), Strings.Collection_InYourProfile));
            figures.Add(new(Formats.Count(tally.Moving), Strings.Collection_WaitingTurn));
            if (tally.Inactive > 0)
            {
                figures.Add(new(Formats.Count(tally.Inactive), Strings.Collection_NotActive));
            }

            if (tally.Failed > 0)
            {
                figures.Add(new(Formats.Count(tally.Failed), Strings.Collection_WithFailure, IsWarning: true));
            }

            figures.Add(new(Formats.Count(tally.Unavailable), tally.Unavailable == 1 ? Strings.Collection_CannotDownloadOne : Strings.Collection_CannotDownload,
                IsWarning: tally.Unavailable > 0));
        }

        if (!Figures.SequenceEqual(figures))
        {
            Figures = figures;
        }
    }

    private void ShowNotes(CollectionTally tally, int waiting, int paused, bool canAskAgain)
    {
        var notes = new List<string>();
        if (IsRead)
        {
            Note(waiting, Strings.Collection_NeedsReviewOne, Strings.Collection_NeedsReview);
            Note(canAskAgain ? tally.Failed : 0, Strings.Collection_FailedOne, Strings.Collection_Failed);
            Note(paused, Strings.Collection_PausedOne, Strings.Collection_Paused);
            Note(tally.Unavailable, Strings.Collection_NothingToInstallOne, Strings.Collection_NothingToInstall);
            Note(Unsupported, Strings.Collection_UnsupportedOne, Strings.Collection_Unsupported);
            Note(HiddenAdult, Strings.Collection_HiddenNsfwOne, Strings.Collection_HiddenNsfw);
        }

        if (!Notes.SequenceEqual(notes))
        {
            Notes = notes;
        }

        void Note(int count, string one, string many)
        {
            if (count > 0)
            {
                notes.Add(count == 1 ? one : Localized.Format(many, count));
            }
        }
    }

    private void ShowTabs()
    {
        var some = Cards.Any(card => PlaceOf(card) == CardState.Unavailable);
        if (some && !_tabs.Contains(_unavailable))
        {
            _tabs.Add(_unavailable);
        }
        else if (!some && _tabs.Contains(_unavailable))
        {
            if (SelectedTab == _unavailable)
            {
                SelectedTab = _tabs[0];
            }

            _tabs.Remove(_unavailable);
        }

        foreach (var tab in _tabs)
        {
            tab.Count = IsRead ? Cards.Count(card => tab.Has(PlaceOf(card))) : null;
        }
    }

    private sealed record OwnProfile(Profile? Profile, IReadOnlySet<Guid> Entries);
}
