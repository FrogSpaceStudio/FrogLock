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
using FrogLock.Desktop.Features.Library;
using FrogLock.Desktop.Features.ModFiles;
using FrogLock.Desktop.Features.PlanReview;
using FrogLock.Desktop.Features.Profiles;
using FrogLock.Desktop.Features.Stats;
using FrogLock.Desktop.Localization;
using FrogLock.Desktop.Navigation;
using FrogLock.Desktop.Shell;
using Microsoft.Extensions.Logging;

namespace FrogLock.Desktop.Features.Explore;

public sealed partial class CollectionViewModel(ProviderItemId collection, ReadCollectionItems read, GetCategories categories, GetCardFacts facts,
    CollectionInstalls installs, IProfileStore profiles, CurrentSettings settings, AppState state, InstallationState installations,
    INavigator navigator, Overlays overlays, OperationQueue queue, CatalogAccess access, DownloadRecommended download, ChooseProfile choose, ApplyChosen apply,
    SwitchMod switchMod, TimeProvider time, ILogger<CollectionViewModel> logger,
    RequestThumbnail? thumbnails = null, GetCollectionCover? covers = null, SoundPlayer? sounds = null) : ScreenViewModel
{
    private readonly ObservableCollection<CollectionTab> _tabs =
        [new(CollectionShow.All), new(CollectionShow.NotDownloaded), new(CollectionShow.InMyMods)];

    private readonly CollectionTab _unavailable = new(CollectionShow.Unavailable);
    private IReadOnlyList<CatalogItem> _wanted = [];
    private Profile? _profile;

    private readonly Dictionary<CatalogCard, CardState> _places = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<Guid, (bool On, int Press)> _asked = [];
    private int _presses;
    private CatalogItem? _item;
    private AdultContentPolicy _policy;
    private CancellationToken _loads;

    private CollectionPlan? _plan;
    private DateTimeOffset _planAt;

    private bool _planFailed;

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
    public partial RichText? ByLine { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    public partial bool IsReading { get; private set; } = true;

    [ObservableProperty]
    public partial string? ReadingText { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    public partial string? Failure { get; private set; }

    [ObservableProperty]
    public partial string? PressNotice { get; private set; }

    [ObservableProperty]
    public partial string ActionText { get; private set; } = Strings.Collection_Download;

    [ObservableProperty]
    public partial string? ActionNote { get; private set; }

    [ObservableProperty]
    public partial string? SizeText { get; private set; }

    [ObservableProperty]
    public partial bool IsSizing { get; private set; }

    [ObservableProperty]
    public partial bool IsPreparing { get; private set; }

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

    public string OpenProfileText { get; } = Strings.Collection_OpenProfile;

    public string? ProfileText => _profile is { } profile ? Localized.Format(Strings.Library_InProfile, profile.Name) : null;

    public string InUseText => $"{Strings.Profiles_InUse}. {ProfileText}";

    [ObservableProperty]
    public partial string Explanation { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShownNotes), nameof(FoldsNotes), nameof(NotesToggleText))]
    public partial IReadOnlyList<string> Notes { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShownNotes), nameof(NotesToggleText))]
    public partial bool IsNotesOpen { get; set; }

    public bool FoldsNotes => Notes.Count > 3;

    public IReadOnlyList<string> ShownNotes => FoldsNotes && !IsNotesOpen ? [.. Notes.Take(2)] : Notes;

    public string NotesToggleText => IsNotesOpen ? Strings.Config_SeeFewer : Localized.Format(Strings.Collection_MoreNotes, Formats.Count(Notes.Count - 2));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageAddress))]
    public partial string? PageFailure { get; private set; }

    public string? PageAddress => PageFailure is null ? null : access.PageOf(collection)?.Address.AbsoluteUri;

    public Func<ProviderPage, Task<bool>>? OpenPage { get; set; }

    public bool IsEmpty => IsRead && _wanted.Count == 0;

    public bool ShowsReceipt => IsRead && _profile is not null && _wanted.Count > 0;

    public bool ShowsExplanation => IsRead && _profile is null && _wanted.Count > 0 && !IsSizing;

    public double ScrollOffset { get; set; }

    public (CatalogCard Card, int At)? LastOpened { get; set; }

    public bool ShowsDownload => IsRead ? HasPending && (_profile is null || (IsInUse && !ShowsBar)) : _profile is null;

    public bool IsInUse => _profile is { } profile && state.Snapshot.Chosen?.Id == profile.Id;

    public bool ShowsUse => IsRead && _profile is not null && !IsInUse && !ShowsBar;

    public bool ShowsRestBelow => ShowsUse && HasPending;

    public bool ShowsInUse => IsRead && IsInUse && !HasPending && !ShowsBar;

    public bool ShowsBar => ProgressText is not null;

    public bool ShowsOrigin => access.PageOf(collection) is not null;

    public bool HasNoMatches => IsRead && _wanted.Count > 0 && Shown.Count == 0;

    private bool IsRead => !IsReading && Failure is null;

    public string? BlockedReason => installations.IsLoaded && installations.Selected is null ? Strings.Library_WithoutAnInstallationTheLibrary : null;

    internal Task Loading { get; private set; } = Task.CompletedTask;

    internal Task Sizing { get; private set; } = Task.CompletedTask;

    internal TimeSpan PlanFresh { get; set; } = TimeSpan.FromMinutes(10);

    internal Task Starting { get; private set; } = Task.CompletedTask;

    internal Task Switching { get; private set; } = Task.CompletedTask;

    private int Unsupported { get; set; }

    private int HiddenAdult { get; set; }

    public void Introduce(CatalogItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _item = item;
        Name = item.Name;
        Initials = Formats.Initials(item.Name);
        ByLine = item.Author is { } author ? RichText.Format(Strings.Collection_By, author) : null;
        ShowCover();
        ShowProgress(ReadOwn());
    }

    private void ShowCover()
    {
        var seen = _item is { } item && (item.Rating != ContentRating.Adult || settings.Get(SettingsRegistry.AdultContent) == AdultContentPolicy.Show);
        Cover = seen ? Cover ?? CatalogCard.CoverOf(_item!, thumbnails, covers) : null;
    }

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        PressNotice = null;
        state.PropertyChanged += OnStateChanged;
        installations.PropertyChanged += OnInstallationChanged;
        installs.Changed += OnInstallsChanged;
        queue.ProgressChanged += OnProgress;
        foreach (var card in Cards)
        {
            Listen(card);
        }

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
        foreach (var card in Cards)
        {
            card.Switched -= OnSwitched;
        }

        sounds?.Stop();
        IsSizing = false;
    }

    [RelayCommand]
    private void Back() => navigator.Leave();

    [RelayCommand]
    private void Retry() => Loading = LoadAsync(_loads);

    [RelayCommand]
    private void Open(CatalogCard card)
    {
        LastOpened = (card, Shown.IndexOf(card));
        navigator.NavigateTo(new ModDetailRoute(card.Item.Id));
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task PlayAsync(CatalogCard card) => sounds?.ToggleAsync(card) ?? Task.CompletedTask;

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task DownloadOneAsync(CatalogCard card)
    {
        var isAsked = _profile is not null && _item is { } item ? await AddAsync(item, card) : await download.ExecuteAsync(card, _loads);
        if (!isAsked)
        {
            Open(card);
            return;
        }

        PressNotice = null;
    }

    private async Task<bool> AddAsync(CatalogItem item, CatalogCard card)
    {
        if (card.IsAsked)
        {
            return true;
        }

        var visit = _loads;
        card.IsAsked = true;
        try
        {
            return await installs.AddAsync(item, card.Item, visit) is null;
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            AddFailedLog(logger, exception, card.Item.Id);
            return visit.IsCancellationRequested;
        }
        finally
        {
            card.IsAsked = false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo pedir {Item} para el perfil de su modpack")]
    private static partial void AddFailedLog(ILogger logger, Exception exception, ProviderItemId item);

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
    private async Task UseAsync()
    {
        if (_profile is not { } profile)
        {
            return;
        }

        bool applying;
        try
        {
            await choose.ExecuteAsync(profile.Id, CancellationToken.None);
            applying = await apply.RequestAsync();
        }
        catch (ProfileNotFoundException exception)
        {
            PressNotice = FailureTexts.Of(exception);
            Update();
            return;
        }

        PressNotice = null;
        state.Refresh();
        await state.Refreshing;
        if (!applying)
        {
            overlays.Open(installations.NeedsWritePermission ? new WritePermissionRoute() : new PlanReviewRoute());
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

    private bool CanDownload() => IsRead && HasPending && ProgressText is null && installations.Selected is not null
        && (_profile is not null || _plan is not null || _planFailed);

    private async Task StartAsync()
    {
        if (_item is not { } item)
        {
            return;
        }

        try
        {
            var plan = _profile is null && _plan is { } read && IsReusable(read) ? read : await PrepareAsync();
            PressNotice = await installs.ExecuteAsync(item, plan, new Dictionary<ProviderItemId, DownloadableFile>(), CancellationToken.None);
        }
        catch (CatalogUnavailableException exception)
        {
            PressNotice = FailureTexts.Of(exception);
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            StartFailedLog(logger, exception, collection);
            PressNotice = FailureTexts.Of(exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo poner a descargar el modpack {Collection}")]
    private static partial void StartFailedLog(ILogger logger, Exception exception, ProviderItemId collection);

    private bool IsReusable(CollectionPlan plan) =>
        time.GetUtcNow() - _planAt < PlanFresh && !plan.Mods.Any(mod => mod.State == CollectionModState.Unreadable);

    private async Task<CollectionPlan> PrepareAsync()
    {
        var isWhole = _profile is null;
        IsPreparing = true;
        ShowProgress(ReadOwn());
        try
        {
            var plan = await installs.PlanAsync(Pending(), CancellationToken.None);
            if (isWhole)
            {
                Keep(plan);
            }

            return plan;
        }
        finally
        {
            IsPreparing = false;
            _planFailed |= isWhole && _plan is null;
            ShowProgress(ReadOwn());
        }
    }

    private void Size()
    {
        if (IsActive && IsRead && _profile is null && _wanted.Count > 0 && _plan is null && !_planFailed && !IsSizing && !IsPreparing)
        {
            Sizing = SizeAsync(_loads);
        }
    }

    private async Task SizeAsync(CancellationToken cancellationToken)
    {
        IsSizing = true;
        CollectionPlan? plan = null;
        try
        {
            ShowProgress(ReadOwn());
            plan = await installs.PlanAsync(Pending(), cancellationToken);
        }
        catch (Exception exception) when (exception is OperationCanceledException or CatalogUnavailableException)
        {
        }
#pragma warning disable CA1031
        catch (Exception exception)
#pragma warning restore CA1031
        {
            SizeFailedLog(logger, exception, collection);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        Keep(plan);
        IsSizing = false;
        ShowProgress(ReadOwn());
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se pudo calcular cuánto ocupa el modpack {Collection}")]
    private static partial void SizeFailedLog(ILogger logger, Exception exception, ProviderItemId collection);

    private void Keep(CollectionPlan? plan) => (_plan, _planAt, _planFailed) = (plan, time.GetUtcNow(), plan is null);

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        IsReading = true;
        Failure = null;
        _policy = settings.Get(SettingsRegistry.AdultContent);
        (_plan, _planFailed) = (null, false);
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
            Size();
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
            Listen(card);
            if (index < Cards.Count)
            {
                Cards[index].Switched -= OnSwitched;
                Cards[index] = card;
            }
            else
            {
                Cards.Add(card);
            }
        }

        while (Cards.Count > _wanted.Count)
        {
            Cards[^1].Switched -= OnSwitched;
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
        if (_plan is { } plan && IsOutdated(plan))
        {
            _plan = null;
        }

        ShowProgress(own);
        Size();
    }

    private void Mark(OwnProfile own)
    {
        CardStates.Mark(Cards, state.Snapshot, own.Entries, installs.HoldsOf(collection));
        download.Mark(Cards);
        ShowSwitches(own);
        Place(own);
        Arrange();
    }

    private void ShowSwitches(OwnProfile own)
    {
        var snapshot = state.Snapshot;
        var entries = snapshot.Entries.ToLookup(entry => entry.Release?.Item);
        foreach (var card in Cards)
        {
            if (own.Profile is { } profile && card.State is CardState.InLibrary or CardState.Active
                && entries[card.Item.Id].FirstOrDefault() is { } entry && !own.Global.Contains(entry.Id))
            {
                var on = _asked.TryGetValue(entry.Id, out var asked) ? asked.On : own.Draft.Contains(entry.Id);
                card.ShowSwitch(on, on || snapshot.Facts.GetValueOrDefault(entry.Id)?.CannotChoose is null, profile.Name);
            }
            else
            {
                card.ShowSwitch(null, can: false, profile: null);
            }
        }
    }

    private void Listen(CatalogCard card)
    {
        card.Switched -= OnSwitched;
        card.Switched += OnSwitched;
    }

    private void OnSwitched(CatalogCard card, bool on) => Switching = SwitchAsync(card, on);

    private async Task SwitchAsync(CatalogCard card, bool on)
    {
        if (_profile is not { } profile || state.Snapshot.Entries.FirstOrDefault(entry => entry.Release?.Item == card.Item.Id) is not { } entry)
        {
            card.Revert(!on);
            return;
        }

        var press = ++_presses;
        _asked[entry.Id] = (on, press);
        var result = await switchMod.ExecuteAsync(entry.Id, on, profile.Id);
        PressNotice = result.Notice;
        if (_asked[entry.Id].Press != press)
        {
            return;
        }

        _asked.Remove(entry.Id);
        if (!result.IsSaved && card.ShowsSwitch)
        {
            card.Revert(!on);
        }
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

    private bool IsOwned(CatalogCard card) => PlaceOf(card) is CardState.InLibrary or CardState.Active or CardState.NeedsReview;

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
            ? new(profile, profiles.Draft(profile.Id).Entries.ToHashSet(), profiles.GlobalLayer().Entries.ToHashSet())
            : new(null, new HashSet<Guid>(), new HashSet<Guid>());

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
        Tally = IsRead ? tally : CollectionTally.Of([]);
        ArrivedFraction = IsRead && total > 0 ? (double)tally.Arrived / total : 0;
        HasPending = pending > 0;
        ProgressText = moving && IsRead ? Localized.Format(Strings.Collection_Downloading, tally.Arrived, total) : null;
        ActionText = IsPreparing ? Strings.Activity_Preparing
            : IsRead && profile is not null ? Localized.Format(Strings.Collection_DownloadRest, pending)
            : Strings.Collection_Download;
        var plan = IsRead && profile is null ? LeftOf(_plan) : null;
        SizeText = plan is null || (!plan.ToDownload.Any() && plan.Mods.Any(mod => mod.State == CollectionModState.Unreadable)) ? null : Formats.Size(plan.Bytes());
        var activeIn = IsRead && profile is not null ? Localized.Format(Strings.Collection_ActiveIn, tally.Active, _wanted.Count, profile.Name) : null;
        ActionNote = !IsRead || ShowsBar ? null
            : profile is null ? NoteOf(plan, tally.Arrived)
            : IsInUse ? activeIn
            : state.Snapshot.Chosen is { } chosen ? Localized.Format(Strings.Collection_NowUsing, chosen.Name)
            : null;
        var waiting = profile is null ? 0 : Waiting();
        var isReady = ShowsReceipt && !moving && pending == 0 && tally is { Moving: 0, Active: > 0 } && tally.Active == tally.Wanted - tally.Unavailable
            && waiting == 0;
        StatusKind = isReady ? StatusKind.Prepared : StatusKind.InProgress;
        StatusText = ProgressText ?? (isReady ? Strings.Collection_Ready : null);
        Explanation = profile is null ? Localized.Format(Strings.Collection_Explains, Name) : activeIn ?? "";
        ShowFigures(tally);
        ShowNotes(tally, waiting, Cards.Count(card => PlaceOf(card) == CardState.Paused), canAskAgain: !moving, plan);
        ShowTabs();
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(ShowsReceipt));
        OnPropertyChanged(nameof(ShowsExplanation));
        OnPropertyChanged(nameof(ShowsDownload));
        OnPropertyChanged(nameof(IsInUse));
        OnPropertyChanged(nameof(ShowsUse));
        OnPropertyChanged(nameof(ShowsRestBelow));
        OnPropertyChanged(nameof(ShowsInUse));
        OnPropertyChanged(nameof(ShowsBar));
        OnPropertyChanged(nameof(ProfileText));
        OnPropertyChanged(nameof(InUseText));
        OnPropertyChanged(nameof(ShowsOrigin));
        OnPropertyChanged(nameof(HasNoMatches));
        DownloadCommand.NotifyCanExecuteChanged();
    }

    private bool IsOutdated(CollectionPlan plan)
    {
        var missing = Cards.Where(card => !IsOwned(card)).Select(card => card.Item.Id).ToHashSet();
        return plan.Mods.Any(mod => mod.State == CollectionModState.InLibrary && missing.Contains(mod.Item.Id));
    }

    private CollectionPlan? LeftOf(CollectionPlan? plan)
    {
        if (plan is null)
        {
            return null;
        }

        var owned = Cards.Where(IsOwned).Select(card => card.Item.Id).ToHashSet();
        return new CollectionPlan([.. plan.Mods.Select(mod => owned.Contains(mod.Item.Id) ? mod with { State = CollectionModState.InLibrary } : mod)]);
    }

    private string? NoteOf(CollectionPlan? plan, int owned)
    {
        if (IsSizing)
        {
            return Strings.Collection_Sizing;
        }

        if (plan is null && !_planFailed)
        {
            return null;
        }

        var toDownload = plan?.ToDownload.Count() ?? Cards.Count(card => !IsOwned(card) && PlaceOf(card) != CardState.Unavailable);
        if (toDownload == 0 && owned > 1 && owned == _wanted.Count)
        {
            return Localized.Format(Strings.Collection_NothingToDownload, Formats.Count(owned));
        }

        var lines = new List<string>();
        if (toDownload > 0)
        {
            var mods = ProfileTexts.Mods(toDownload);
            lines.Add(plan is null ? Localized.Format(Strings.Collection_ToDownloadUnsized, mods) : Localized.Format(Strings.Collection_ToDownload, mods, Formats.Size(plan.Bytes())));
        }

        if (owned > 0)
        {
            lines.Add(owned == 1 ? Strings.Collection_YoursJoinOne : Localized.Format(Strings.Collection_YoursJoin, Formats.Count(owned)));
        }

        return lines.Count == 0 ? null : string.Join(' ', lines);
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
        else if (IsRead && _wanted.Count > 0)
        {
            figures.Add(new(Formats.Count(_wanted.Count), Strings.Explore_SectionMods));
            if ((IsSizing ? Strings.Collection_FigureSizing : SizeText) is { } size)
            {
                figures.Add(new(size, Strings.Collection_FigureToDownload));
            }

            figures.Add(new(Formats.Count(tally.Arrived), Strings.Collection_FigureYours));
            if (_item?.Metrics.Likes is > 0 and var likes)
            {
                figures.Add(new(Formats.Count(likes), Strings.ModDetail_LikesLabel));
            }
        }

        if (!Figures.SequenceEqual(figures))
        {
            Figures = figures;
        }
    }

    private void ShowNotes(CollectionTally tally, int waiting, int paused, bool canAskAgain, CollectionPlan? plan)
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
            if (plan is not null)
            {
                var unasked = Cards.Where(card => PlaceOf(card) is not (CardState.Failed or CardState.Unavailable)).Select(card => card.Item.Id).ToHashSet();
                Say(plan.StaleCount, Strings.CollectionDownload_Stale);
                Say(plan.Mods.Count(mod => mod.State == CollectionModState.NothingToOpen && unasked.Contains(mod.Item.Id)), Strings.CollectionDownload_CannotOpen);
                Say(plan.Mods.Count(mod => mod.State == CollectionModState.Unreadable && unasked.Contains(mod.Item.Id)), Strings.CollectionDownload_Unreadable);
            }
            else if (_planFailed && _profile is null)
            {
                notes.Add(Strings.Collection_SizeUnknown);
            }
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

        void Say(int count, string text)
        {
            if (count > 0)
            {
                notes.Add(Localized.Format(text, Formats.Count(count)));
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

    private sealed record OwnProfile(Profile? Profile, IReadOnlySet<Guid> Draft, IReadOnlySet<Guid> Global)
    {
        public HashSet<Guid> Entries { get; } = [.. Draft, .. Global];
    }
}
