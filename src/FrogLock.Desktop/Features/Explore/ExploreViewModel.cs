using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Catalog;
using FrogLock.Core.Inspection.Media;
using FrogLock.Core.Settings;
using FrogLock.Desktop.Controls;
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

public enum ExplorePanel
{
    None,
    Categories,
    Author,
    Dates,

    Adult,
}

public sealed partial class FilterSectionOption(ExplorePanel panel, string text) : ObservableObject
{
    public ExplorePanel Panel { get; } = panel;

    [ObservableProperty]
    public partial string Text { get; set; } = text;
}

public sealed partial class ExploreViewModel : ScreenViewModel, IDisposable
{
    public static readonly TimeSpan SearchDelay = TimeSpan.FromMilliseconds(300);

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
    private readonly HashSet<long> _include = [];
    private readonly HashSet<long> _exclude = [];

    private readonly HashSet<long> _expanded = [];
    private readonly Dictionary<CatalogSection, Task> _syncs = [];
    private readonly HashSet<CatalogSection> _resuming = [];
    private readonly CancellationTokenSource _lifetime = new();
    private IReadOnlyList<CatalogCategory> _tree = [];
    private CancellationToken _loads;
    private CancellationTokenSource? _typing;
    private CancellationTokenSource? _inflight;
    private CatalogQuery? _requested;
    private (DateOnly? From, DateOnly? To)? _days;
    private HashSet<ProviderItemId> _held = [];
    private long _generation;
    private long _factsGeneration;

    private static readonly TimeSpan _factsDelay = TimeSpan.FromMilliseconds(300);
    private bool _applying;
    private double _cardPixels;
    private FilterSectionOption _filterSection;

    public ExploreViewModel(SearchCatalog search, ComplementSearch complement, SyncCatalog sync, CatalogAccess access, RecordConsent consent,
        UpdateSetting update, CurrentSettings settings, INavigator navigator, TimeProvider time, RequestThumbnail? thumbnails = null, AppState? library = null,
        GetCardFacts? facts = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        _thumbnails = thumbnails;
        _facts = facts;
        _library = library;
        if (library is not null)
        {
            _held = Held(library.Snapshot);
            library.PropertyChanged += OnLibraryChanged;
        }

        Cards.CollectionChanged += (_, change) =>
        {
            MarkHeld(change.NewItems?.OfType<CatalogCard>() ?? []);
            if (Selected is { } selected && !Cards.Contains(selected))
            {
                Selected = null;
            }
        };
        _search = search;
        _complement = complement;
        _sync = sync;
        _access = access;
        _consent = consent;
        _update = update;
        _navigator = navigator;
        _time = time;
        _applying = true;
        Adult = AdultOptions.First(option => option.Value == settings.Get(SettingsRegistry.AdultContent));
        Section = Sections[0];
        Sort = SortOptions[0];
        DateField = DateFields[1];
        DatePreset = DatePresets[0];
        Layout = Layouts[0];
        _applying = false;
        _filterSection = FilterSections[0];
        UpdateSectionTexts();
    }

    public static IReadOnlyList<LayoutOption> Layouts => [new(ExploreLayout.Cards, Strings.Explore_Cards), new(ExploreLayout.List, Strings.Explore_List)];

    public static IReadOnlyList<SectionOption> Sections => [new(CatalogSection.Mod, Strings.Explore_Mods), new(CatalogSection.Sound, Strings.Explore_Sounds)];

    public static IReadOnlyList<AdultOption> AdultOptions =>
        [new(AdultContentPolicy.Hide, Strings.Common_Hide), new(AdultContentPolicy.Blur, Strings.Common_Blur), new(AdultContentPolicy.Show, Strings.Common_Show)];

    public static IReadOnlyList<DateFieldOption> DateFields =>
        [new(CatalogDateField.Added, Strings.Explore_Published), new(CatalogDateField.Updated, Strings.Explore_UpdatedField)];

    public static IReadOnlyList<DatePresetOption> DatePresets =>
    [
        new(DatePresetKind.Any, Strings.Explore_AnyDate),
        new(DatePresetKind.Day, Strings.Explore_Last24Hours),
        new(DatePresetKind.Week, Strings.Explore_Last7Days),
        new(DatePresetKind.TwoWeeks, Strings.Explore_Last14Days),
        new(DatePresetKind.FourWeeks, Strings.Explore_Last28Days),
        new(DatePresetKind.Year, Strings.Explore_ThisYear),
        new(DatePresetKind.Between, Strings.Explore_BetweenDates),
    ];

    public static IReadOnlyList<int> SkeletonCards { get; } = [.. Enumerable.Range(0, 8)];

    public ObservableCollection<SortOption> SortOptions { get; } = [.. Sorts(withText: false)];

    public ObservableCollection<CategoryRow> CategoryRows { get; } = [];

    public ObservableCollection<ExploreChip> Chips { get; } = [];

    public ObservableCollection<CatalogCard> Cards { get; } = [];

    public ObservableCollection<CardRow> Rows { get; } = [];

    public ObservableCollection<ExploreStatus> Statuses { get; } = [];

    public IReadOnlyList<FilterSectionOption> FilterSections { get; } =
    [
        new(ExplorePanel.Categories, Strings.Explore_CategoriesAndHeroes),
        new(ExplorePanel.Author, Strings.Explore_Author),
        new(ExplorePanel.Dates, Strings.Explore_Date),
        new(ExplorePanel.Adult, Strings.Explore_AdultContent),
    ];

    public FilterSectionOption FilterSection
    {
        get => _filterSection;
        set
        {
            if (value is not null && SetProperty(ref _filterSection, value) && IsPanelOpen)
            {
                OpenPanel = value.Panel;
            }
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MetricHeader))]
    public partial SectionOption Section { get; set; }

    public string MetricHeader => Section?.Value == CatalogSection.Sound ? Strings.Explore_ViewsHeader : Strings.Explore_LikesHeader;

    [ObservableProperty]
    public partial string? SyncText { get; private set; }

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    [ObservableProperty]
    public partial SortOption Sort { get; set; }

    [ObservableProperty]
    public partial AdultOption Adult { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCategoriesOpen), nameof(IsAuthorOpen), nameof(IsDatesOpen), nameof(IsAdultOpen), nameof(IsPanelOpen))]
    public partial ExplorePanel OpenPanel { get; set; }

    [ObservableProperty]
    public partial string CategorySearch { get; set; } = "";

    [ObservableProperty]
    public partial string AuthorDraft { get; set; } = "";

    [ObservableProperty]
    public partial DateFieldOption DateField { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBetweenDates))]
    public partial DatePresetOption DatePreset { get; set; }

    [ObservableProperty]
    public partial string DateFromDraft { get; set; } = "";

    [ObservableProperty]
    public partial string DateToDraft { get; set; } = "";

    [ObservableProperty]
    public partial string? DateError { get; private set; }

    public static string DatesHelpText => Localized.Format(Strings.Explore_DateEdgesHelp, Strings.Explore_DateFormatHint);

    public bool IsBetweenDates => DatePreset?.Value == DatePresetKind.Between;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBlocked), nameof(IsLoading), nameof(IsFailed), nameof(HasCards), nameof(IsEmpty), nameof(CanSearch),
        nameof(HasFooter), nameof(EmptyText), nameof(CanAskProvider),
        nameof(IsPlainEmpty))]
    [NotifyCanExecuteChangedFor(nameof(NextPageCommand), nameof(PreviousPageCommand), nameof(RefreshCommand))]
    public partial ExplorePhase Phase { get; private set; } = ExplorePhase.Loading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FailureText))]
    public partial CatalogFailure? Failure { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageText), nameof(TotalText), nameof(SavedText), nameof(HiddenText), nameof(HasCards), nameof(IsEmpty),
        nameof(EmptyText), nameof(CanAskProvider), nameof(IsPlainEmpty), nameof(CorrectionText))]
    [NotifyCanExecuteChangedFor(nameof(NextPageCommand), nameof(PreviousPageCommand))]
    public partial CatalogResults? Results { get; private set; }

    [ObservableProperty]
    public partial string? Notice { get; private set; }

    [ObservableProperty]
    public partial StatusTone NoticeTone { get; private set; } = StatusTone.Warn;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ImagesAllowText))]
    public partial string? ImagesNotice { get; private set; }

    [ObservableProperty]
    public partial bool ShowsImages { get; private set; }

    [ObservableProperty]
    public partial bool HasLibraryCards { get; private set; }

    public string? ImagesAllowText => ImagesNotice is not null && !_settings.Allows(DataFlow.GameBananaImages) ? Strings.Explore_AllowImages : null;

    [ObservableProperty]
    public partial bool IsUpdating { get; private set; }

    [ObservableProperty]
    public partial bool IsSkeletonVisible { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    public partial bool IsSyncing { get; private set; }

    [ObservableProperty]
    public partial CatalogSyncOutcome? LastSync { get; private set; }

    [ObservableProperty]
    public partial CatalogSyncProgress? SyncProgress { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsList))]
    public partial LayoutOption Layout { get; set; }

    public bool IsList => Layout?.Value == ExploreLayout.List;

    [ObservableProperty]
    public partial CatalogCard? Selected { get; set; }

    [ObservableProperty]
    public partial int Columns { get; set; } = 4;

    public double CardPixels { get; set; } = 220;

    public double ScrollOffset { get; set; }

    public CatalogCard? LastOpened { get; private set; }

    public int LastOpenedIndex { get; private set; } = -1;

    public bool IsSample => _access.IsSample;

    public bool IsBlocked => Phase == ExplorePhase.Blocked;

    public bool IsLoading => Phase == ExplorePhase.Loading;

    public bool IsFailed => Phase == ExplorePhase.Failed;

    public bool HasCards => Phase == ExplorePhase.Ready && Cards.Count > 0;

    public bool IsEmpty => Phase == ExplorePhase.Ready && Cards.Count == 0;

    public bool HasFooter => Phase == ExplorePhase.Ready;

    public bool CanSearch => Phase != ExplorePhase.Blocked;

    public bool IsPanelOpen => OpenPanel != ExplorePanel.None;

    public bool IsCategoriesOpen => OpenPanel == ExplorePanel.Categories;

    public bool IsAuthorOpen => OpenPanel == ExplorePanel.Author;

    public bool IsDatesOpen => OpenPanel == ExplorePanel.Dates;

    public bool IsAdultOpen => OpenPanel == ExplorePanel.Adult;

    public string FiltersButtonText => Counted(Strings.Common_Filters, Chips.Count);

    public string FiltersButtonName => Counted(Strings.Explore_FiltersNamed, Chips.Count);

    private bool IsAdultChanged => Adult is { } adult && adult.Value != SettingsRegistry.AdultContent.Default;

    private static AdultOption DefaultAdult => AdultOptions.First(option => option.Value == SettingsRegistry.AdultContent.Default);

    public bool AreLocalFiltersPaused => Sort.Value == CatalogSort.MostDownloaded && !AllFilters(DateTimeOffset.UnixEpoch).IsRemote;

    public bool HasChips => Chips.Count > 0;

    public string? FailureText => Failure is { } failure ? FailureTexts.Catalog(failure) : null;

    public string? FiguresText => IsSample ? null : Localized.Format(Strings.Explore_FiguresFrom, "GameBanana");

    public string? PageText => Results?.Page is { } page
        ? Localized.Format(Strings.Explore_PageOf, page.Query.Page, page.PageCount)
        : null;

    public string? TotalText => Results is { Page: { } page } results
        ? results is { IsLocal: true, Coverage.State: not CoverageState.Complete }
            ? Localized.Format(Strings.Explore_AmongSaved, Formats.Count(page.TotalCount), Noun(page.Query.Section, page.TotalCount))
            : IsSample ? Localized.Format(Strings.Explore_Count, Formats.Count(page.TotalCount), Noun(page.Query.Section, page.TotalCount))
            : Localized.Format(Strings.Explore_In, Formats.Count(page.TotalCount), Noun(page.Query.Section, page.TotalCount), "GameBanana")
        : null;

    public string? SavedText => Results is { Page.Freshness: { Fallback: null, Revalidating: false } freshness } results
        ? Localized.Format(results.IsLocal ? Strings.Explore_CatalogFrom : Strings.Explore_RetrievedAt, Formats.Time(freshness.SavedAt))
        : null;

    public string? HiddenText => Results is { HiddenAdult: > 0 } results
        ? Localized.Format(Strings.Explore_DueToAdultContent, results.HiddenAdult, (results.HiddenAdult == 1 ? Strings.Explore_Hidden : Strings.Explore_Hidden2))
        : null;

    public string? CorrectionText => Results is { Corrections.Count: > 0 } results
        ? Localized.Format(Strings.Explore_NoMatchesForSimilarTo,
            string.Join(", ", results.Corrections.Select(correction => Localized.Format(Strings.Common_Quoted, correction.Typed))),
            string.Join(", ", results.Corrections.Select(correction => Localized.Format(Strings.Common_Quoted, correction.Suggested))))
        : null;

    public string EmptyText => Results is { IsLocal: true, Coverage: { State: CoverageState.Partial } coverage }
        ? Localized.Format(Strings.Explore_NothingMatchesAmongSaved, Formats.Count(coverage.Saved), Noun(Section.Value, coverage.Saved))
        : Section.Value == CatalogSection.Sound ? Strings.Explore_NoSoundMatches : Strings.Explore_NoModMatchesTheSearch;

    public bool CanAskProvider => IsEmpty && Results is { IsLocal: true, Coverage.State: CoverageState.Partial } && Search.Length > 0;

    public string ClearText => (Search.Length > 0, HasChips) switch
    {
        (true, true) => Strings.Explore_ClearSearchAndFilters,
        (true, false) => Strings.Explore_ClearSearch,
        _ => Strings.Common_ClearFilters,
    };

    public bool IsPlainEmpty => IsEmpty && !CanAskProvider;

    public string ZoneText => Localized.Format(Strings.Explore_LocalZone, _time.GetUtcNow().ToLocalTime().ToString("zzz", CultureInfo.InvariantCulture));

    internal Task Loading { get; private set; } = Task.CompletedTask;

    internal Task Syncing => _syncs.GetValueOrDefault(Section.Value) ?? Task.CompletedTask;

    private string AppliedAuthor { get; set; } = "";

    private int ShownPage => Results?.Page.Query.Page ?? 1;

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
    }

    protected override void OnActivated(CancellationToken loads)
    {
        _loads = loads;
        if (_settings.Get(SettingsRegistry.AdultContent) is var policy && Adult.Value != policy)
        {
            _applying = true;
            Adult = AdultOptions.First(option => option.Value == policy);
            _applying = false;
            UpdateChips();
            if (_requested is not null)
            {
                Load(_requested.Page);
                StartSync(force: false);
                return;
            }
        }

        if (Results is null || Phase != ExplorePhase.Ready)
        {
            Load(_requested?.Page ?? 1);
        }

        StartSync(force: false);
    }

    protected override void OnDeactivated()
    {
        _typing?.Cancel();
        _inflight?.Cancel();
        Interlocked.Increment(ref _generation);
        IsUpdating = false;
        IsSkeletonVisible = false;
    }

    [RelayCommand]
    private void Open(CatalogCard card)
    {
        LastOpened = card;
        LastOpenedIndex = card.Index;
        _navigator.NavigateTo(new ModDetailRoute(card.Item.Id));
    }

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private void NextPage() => Load(ShownPage + 1);

    private bool CanGoNext() => Phase == ExplorePhase.Ready && Results is { Page.IsLastPage: false };

    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    private void PreviousPage() => Load(ShownPage - 1);

    private bool CanGoPrevious() => Phase == ExplorePhase.Ready && ShownPage > 1;

    [RelayCommand]
    private void Retry() => Load(_requested?.Page ?? 1);

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private async Task RefreshAsync()
    {
        StartSync(force: true);
        await Syncing;
        Load(ShownPage);
        await Loading;
    }

    private bool CanRefresh() => Phase != ExplorePhase.Blocked && !IsSyncing;

    [RelayCommand]
    private void AskProvider()
    {
        if (_requested is { } query)
        {
            var generation = Interlocked.Increment(ref _generation);
            var inflight = Restart(ref _inflight);
            Loading = ComplementAsync(query, generation, inflight);
        }
    }

    [RelayCommand]
    private async Task AllowAsync(CancellationToken cancellationToken)
    {
        await _consent.ExecuteAsync(DataFlow.GameBananaCatalog, true, cancellationToken);
        Load(1);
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
    private void ToggleFilters() => OpenPanel = IsPanelOpen ? ExplorePanel.None : FilterSection.Panel;

    [RelayCommand]
    private void TogglePanel(ExplorePanel panel) => OpenPanel = OpenPanel == panel ? ExplorePanel.None : panel;

    partial void OnOpenPanelChanged(ExplorePanel value)
    {
        if (value == ExplorePanel.None)
        {
            return;
        }

        FilterSection = FilterSections.First(option => option.Panel == value);
        if (value == ExplorePanel.Author)
        {
            AuthorDraft = AppliedAuthor;
        }
    }

    [RelayCommand]
    private void Include(CategoryRow row) => Toggle(row, _include, _exclude);

    [RelayCommand]
    private void Exclude(CategoryRow row) => Toggle(row, _exclude, _include);

    [RelayCommand]
    private void Fold(CategoryRow row)
    {
        if (!_expanded.Remove(row.Category.Id))
        {
            _expanded.Add(row.Category.Id);
        }

        RefreshCategoryRows();
    }

    [RelayCommand]
    private void ApplyAuthor()
    {
        AppliedAuthor = ProviderText.Line(AuthorDraft);
        OpenPanel = ExplorePanel.None;
        FiltersChanged();
    }

    [RelayCommand]
    private void ApplyDates()
    {
        var from = Day(DateFromDraft);
        var to = Day(DateToDraft);
        DateError = (from, to) switch
        {
            (null, _) => Localized.Format(Strings.Explore_DateNotRecognized, DateFromDraft.Trim(), Strings.Explore_DateFormatHint),
            (_, null) => Localized.Format(Strings.Explore_DateNotRecognized, DateToDraft.Trim(), Strings.Explore_DateFormatHint),
            ({ Day: null }, { Day: null }) => Strings.Explore_DateNeedsOneSide,
            ({ Day: { } first }, { Day: { } last }) when first > last => Strings.Explore_DateFromAfterTo,
            _ => null,
        };
        if (DateError is not null)
        {
            return;
        }

        _days = (from!.Day, to!.Day);
        _applying = true;
        DatePreset = DatePresets.Single(option => option.Value == DatePresetKind.Between);
        _applying = false;
        OpenPanel = ExplorePanel.None;
        FiltersChanged();
    }

    private static TypedDay? Day(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return new(null);
        }

        return DateOnly.TryParseExact(trimmed, [Strings.Format_DateInput, "yyyy-MM-dd"], CultureInfo.CurrentCulture, DateTimeStyles.None, out var day)
            ? new(day)
            : null;
    }

    [RelayCommand]
    private void RemoveChip(ExploreChip chip)
    {
        if (chip.Kind == ExploreChipKind.Adult)
        {
            Adult = DefaultAdult;
            return;
        }

        switch (chip.Kind)
        {
            case ExploreChipKind.Include:
                _include.Remove(chip.CategoryId);
                break;
            case ExploreChipKind.Exclude:
                _exclude.Remove(chip.CategoryId);
                break;
            case ExploreChipKind.Author:
                AppliedAuthor = "";
                AuthorDraft = "";
                break;
            case ExploreChipKind.Dates:
                _applying = true;
                DatePreset = DatePresets[0];
                ForgetDays();
                _applying = false;
                break;
        }

        RefreshCategoryRows();
        FiltersChanged();
    }

    [RelayCommand]
    private void ClearFilters()
    {
        var resetAdult = IsAdultChanged;
        _applying = true;
        _typing?.Cancel();
        Search = "";
        Adult = DefaultAdult;
        _include.Clear();
        _exclude.Clear();
        AppliedAuthor = "";
        AuthorDraft = "";
        DatePreset = DatePresets[0];
        ForgetDays();
        ReplaceSorts(withText: false);
        _applying = false;
        RefreshCategoryRows();
        UpdateChips();
        if (resetAdult)
        {
            Loading = SaveAdultThenReloadAsync(Adult.Value, page: 1);
        }
        else
        {
            Load(1);
        }
    }

    partial void OnSearchChanged(string value)
    {
        OnPropertyChanged(nameof(ClearText));
        if (_applying)
        {
            return;
        }

        ReplaceSorts(withText: value.Trim().Length > 0);
        var typing = Restart(ref _typing);
        var generation = Interlocked.Increment(ref _generation);
        Loading = TypeAsync(generation, typing);
    }

    partial void OnSortChanged(SortOption value)
    {
        OnPropertyChanged(nameof(AreLocalFiltersPaused));
        if (value is not null)
        {
            LoadUnlessApplying(1);
        }
    }

    partial void OnSectionChanged(SectionOption value)
    {
        if (_applying || value is null)
        {
            return;
        }

        _include.Clear();
        _exclude.Clear();
        _tree = [];
        LastSync = null;
        RefreshCategoryRows();
        UpdateChips();
        Load(1);
        StartSync(force: false);
    }

    partial void OnCategorySearchChanged(string value) => RefreshCategoryRows();

    partial void OnDateFieldChanged(DateFieldOption value)
    {
        if (!_applying && value is not null && DatePreset.Value != DatePresetKind.Any)
        {
            FiltersChanged();
        }
    }

    partial void OnDatePresetChanged(DatePresetOption value)
    {
        if (!_applying && value is not null)
        {
            DateError = null;
            FiltersChanged();
        }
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

    private void MarkHeld(IEnumerable<CatalogCard> cards)
    {
        foreach (var card in cards)
        {
            card.IsInLibrary = _held.Contains(card.Item.Id);
        }
    }

    private void ForgetDays()
    {
        _days = null;
        DateFromDraft = "";
        DateToDraft = "";
        DateError = null;
    }

    partial void OnAdultChanged(AdultOption value)
    {
        if (_applying || value is null)
        {
            return;
        }

        UpdateChips();
        Loading = SaveAdultThenReloadAsync(value.Value);
    }

    partial void OnColumnsChanged(int value) => Arrange();

    partial void OnLastSyncChanged(CatalogSyncOutcome? value) => UpdateStatuses();

    partial void OnSyncProgressChanged(CatalogSyncProgress? value) => UpdateStatuses();

    partial void OnIsSyncingChanged(bool value) => UpdateStatuses();

    private static IEnumerable<SortOption> Sorts(bool withText) =>
        (withText ? new[] { new SortOption(CatalogSort.Relevance, Strings.Explore_Relevance) } : [])
            .Concat([new(CatalogSort.Newest, Strings.Explore_Recent), new(CatalogSort.Updated, Strings.Explore_RecentlyUpdated),
                new(CatalogSort.MostDownloaded, Strings.Explore_MostDownloaded)]);

    private static string Noun(CatalogSection section, long count) => (section, count == 1) switch
    {
        (CatalogSection.Sound, true) => Strings.Explore_Sound,
        (CatalogSection.Sound, false) => Strings.Explore_SoundsLower,
        (_, true) => Strings.Common_Mod,
        _ => Strings.Common_Mods,
    };

    private void ReplaceSorts(bool withText)
    {
        if (withText == SortOptions.Any(option => option.Value == CatalogSort.Relevance))
        {
            return;
        }

        var chosen = Sort.Value;
        var applying = _applying;
        _applying = true;
        SortOptions.Clear();
        foreach (var option in Sorts(withText))
        {
            SortOptions.Add(option);
        }

        Sort = SortOptions.First(option => option.Value == (withText && chosen == CatalogSort.Newest ? CatalogSort.Relevance
            : !withText && chosen == CatalogSort.Relevance ? CatalogSort.Newest
            : chosen));
        _applying = applying;
    }

    private void Toggle(CategoryRow row, HashSet<long> into, HashSet<long> other)
    {
        if (!into.Remove(row.Category.Id))
        {
            into.Add(row.Category.Id);
            other.Remove(row.Category.Id);
        }

        RefreshCategoryRows();
        FiltersChanged();
    }

    private void FiltersChanged()
    {
        UpdateChips();
        OnPropertyChanged(nameof(AreLocalFiltersPaused));
        LoadUnlessApplying(1);
    }

    private void LoadUnlessApplying(int page)
    {
        if (!_applying)
        {
            Load(page);
        }
    }

    private CatalogFilters AllFilters(DateTimeOffset now) => new(_include, _exclude, AppliedAuthor, DateRange(now));

    private CatalogFilters Filters(DateTimeOffset now)
    {
        var all = AllFilters(now);
        return Sort.Value == CatalogSort.MostDownloaded && !all.IsRemote
            ? new CatalogFilters(_include.Count == 1 ? _include : null)
            : all;
    }

    private CatalogDateFilter? DateRange(DateTimeOffset now)
    {
        if (DatePreset.Value == DatePresetKind.Between)
        {
            return _days is (var first, var last) ? CatalogDateFilter.Days(DateField.Value, first, last, TimeZoneInfo.Local) : null;
        }

        var year = new DateTime(now.ToLocalTime().Year, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
        DateTimeOffset? from = DatePreset.Value switch
        {
            DatePresetKind.Day => now.AddHours(-24),
            DatePresetKind.Week => now.AddDays(-7),
            DatePresetKind.TwoWeeks => now.AddDays(-14),
            DatePresetKind.FourWeeks => now.AddDays(-28),
            DatePresetKind.Year => new DateTimeOffset(year, TimeZoneInfo.Local.GetUtcOffset(year)).ToUniversalTime(),
            _ => null,
        };
        return from is null ? null : new CatalogDateFilter(DateField.Value, from, null);
    }

    private CatalogQuery Query(int page) => new(Section.Value, Search, Sort.Value, Math.Max(page, 1), Filters(_time.GetUtcNow()));

    private async Task TypeAsync(long generation, CancellationToken typing)
    {
        var query = Query(1);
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
    }

    private async Task SaveAdultThenReloadAsync(AdultContentPolicy policy, int? page = null)
    {
        await _update.ExecuteAsync(SettingsRegistry.AdultContent, policy, _loads);
        if ((page ?? _requested?.Page) is { } reload)
        {
            Load(reload);
            await Loading;
        }
    }

    private void Load(int page)
    {
        var generation = Interlocked.Increment(ref _generation);
        _typing?.Cancel();
        var inflight = Restart(ref _inflight);
        _requested = Query(page);
        Loading = LoadAsync(_requested, generation, network: true, inflight);
    }

    private CancellationToken Restart(ref CancellationTokenSource? source)
    {
        source?.Cancel();
        source?.Dispose();
        source = CancellationTokenSource.CreateLinkedTokenSource(_loads);
        return source.Token;
    }

    private bool IsCurrent(long generation) => Interlocked.Read(ref _generation) == generation;

    private async Task<CatalogResults?> LoadAsync(CatalogQuery query, long generation, bool network, CancellationToken cancellationToken)
    {
        var showing = Phase == ExplorePhase.Ready && Results is not null;
        if (showing)
        {
            IsUpdating = network;
        }
        else if (network)
        {
            Phase = ExplorePhase.Loading;
            _ = RevealSkeletonAsync(cancellationToken);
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
            Fail(exception.Failure, query, showing);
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

    private async Task RevealSkeletonAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(SkeletonDelay, _time, cancellationToken);
            IsSkeletonVisible = Phase == ExplorePhase.Loading;
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void StartSync(bool force) => StartSync(Section.Value, force);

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
        if (Section.Value == section)
        {
            IsSyncing = true;
        }

        var progress = new Progress<CatalogSyncProgress>(reported =>
        {
            if (Section.Value == reported.Section)
            {
                SyncProgress = reported;
            }
        });
        try
        {
            var outcome = await _sync.ExecuteAsync(section, force, progress, _lifetime.Token);
            if (Section.Value == section)
            {
                LastSync = outcome;
            }

            if (outcome.State is { Stopped: CatalogSyncStop.Limited, ResumeAt: { } resumeAt })
            {
                _ = ResumeAsync(section, resumeAt);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (Section.Value == section)
            {
                IsSyncing = false;
                SyncProgress = null;
            }
        }
    }

    private void Show(CatalogResults results, bool renew = false)
    {
        var concealAdult = results.Policy == AdultContentPolicy.Blur;
        renew |= _cardPixels != CardPixels;
        _cardPixels = CardPixels;
        var visible = results.Visible;
        for (var index = 0; index < visible.Count; index++)
        {
            var item = visible[index];
            var concealed = concealAdult && item.Rating == ContentRating.Adult;
            if (!renew && index < Cards.Count && Cards[index].IsConcealed == concealed && Cards[index].Item.Equals(item))
            {
                continue;
            }

            var card = new CatalogCard(item, index, concealed, _thumbnails, CardPixels, results.Categories);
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

        ImagesNotice = Cards.Any(card => card.Thumbnail is not null) && _thumbnails?.Blocked() is { } blocked ? FailureTexts.Of(blocked) : null;
        ShowsImages = ImagesNotice is null && Cards.Any(card => card.Thumbnail is not null);
        HasLibraryCards = Cards.Any(card => card.IsInLibrary);
        var tree = results.Categories.Count > 0 ? results.Categories : Seen(results.Visible, _tree);
        if (!ReferenceEquals(_tree, tree))
        {
            _tree = tree;
            RefreshCategoryRows();
            UpdateChips();
        }

        Arrange();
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
        _ = ShowFactsAsync(results.Categories);
    }

    private async Task ShowFactsAsync(IReadOnlyCollection<CatalogCategory> tree)
    {
        var cards = Cards.Where(card => !card.IsConcealed).ToList();
        if (_facts is null || cards.Count == 0)
        {
            return;
        }

        var generation = ++_factsGeneration;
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
        var seen = items.SelectMany(item => new[] { item.Root, item.Category is { } leaf && item.Root is { } root ? leaf with { ParentId = root.Id } : item.Category })
            .OfType<CatalogCategory>()
            .Where(category => !known.Any(old => old.Id == category.Id))
            .DistinctBy(category => category.Id)
            .ToList();
        return seen.Count == 0 ? known : [.. known, .. seen];
    }

    private void Fail(CatalogFailure failure, CatalogQuery query, bool showing)
    {
        if (failure.Kind is CatalogFailureKind.ConsentDenied)
        {
            Cards.Clear();
            Rows.Clear();
            Results = null;
            Notice = null;
            Failure = failure;
            Phase = ExplorePhase.Blocked;
            UpdateStatuses();
            return;
        }

        if (showing && Results is { } shown)
        {
            NoticeTone = StatusTone.Danger;
            Notice = shown.Page.Query.WithPage(query.Page) == query && query.Page != shown.Page.Query.Page
                ? Localized.Format(Strings.Explore_CouldNotLoadPageYou, query.Page, FailureTexts.Catalog(failure), shown.Page.Query.Page)
                : Localized.Format(Strings.Explore_CouldNotCompleteTheSearch, FailureTexts.Catalog(failure));
            return;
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

        var noun = Section.Value == CatalogSection.Sound ? Strings.Explore_SoundsLower : Strings.Common_Mods;
        SyncText = !IsSyncing ? null
            : SyncProgress is { Total: > 0 } progress ? Localized.Format(Strings.Explore_SyncingOf, Formats.Count(progress.Seen), Formats.Count(progress.Total), noun)
            : Strings.Explore_Syncing;

        var coverage = Results?.Coverage;
        if (coverage is { State: CoverageState.Partial })
        {
            Statuses.Add(new(StatusKind.Prepared, coverage.ProviderTotal is { } total
                ? Localized.Format(Strings.Explore_PartialCoverageOf, Formats.Count(coverage.Saved), Formats.Count(total), noun)
                : Localized.Format(Strings.Explore_PartialCoverage, Formats.Count(coverage.Saved), noun)));
        }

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

        if (!IsSyncing && LastSync is { Result: CatalogSyncResult.NeedsFullPass } needs)
        {
            Statuses.Add(new(StatusKind.Prepared, (needs.State.ProviderTotal ?? coverage?.ProviderTotal) is { } total
                ? Localized.Format(Strings.Explore_FullPassOnRequestPages, Formats.Count((total + SyncCatalog.PerPage - 1) / SyncCatalog.PerPage))
                : Strings.Explore_FullPassOnRequest));
        }
    }

    private void RefreshCategoryRows()
    {
        CategoryRows.Clear();
        var children = _tree.ToLookup(category => category.ParentId ?? 0);
        var known = _tree.Select(category => category.Id).ToHashSet();
        var filter = CategorySearch.Trim();
        var compare = CultureInfo.CurrentCulture.CompareInfo;
        void Add(CatalogCategory category, int depth, string path)
        {
            var named = path.Length == 0 ? category.Name : $"{path} › {category.Name}";
            var folds = filter.Length == 0 && depth < 8 && children[category.Id].Any();
            if (filter.Length == 0 || compare.IndexOf(category.Name, filter, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0)
            {
                CategoryRows.Add(new CategoryRow(category, filter.Length == 0 ? depth : 0, filter.Length == 0 ? category.Name : named,
                    _include.Contains(category.Id), _exclude.Contains(category.Id), folds, _expanded.Contains(category.Id)));
            }

            if (depth < 8 && (filter.Length > 0 || _expanded.Contains(category.Id)))
            {
                foreach (var child in children[category.Id].OrderBy(child => child.Name, StringComparer.CurrentCulture))
                {
                    Add(child, depth + 1, named);
                }
            }
        }

        foreach (var root in _tree.Where(category => category.ParentId is not { } parent || !known.Contains(parent)).OrderBy(root => root.Name, StringComparer.CurrentCulture))
        {
            Add(root, 0, "");
        }
    }

    private void UpdateChips()
    {
        Chips.Clear();
        string Name(long id) => _tree.FirstOrDefault(category => category.Id == id)?.Name ?? id.ToString(CultureInfo.CurrentCulture);
        foreach (var id in _include)
        {
            Chips.Add(new ExploreChip(ExploreChipKind.Include, Localized.Format(Strings.Explore_IncludesChip, Name(id)), id));
        }

        foreach (var id in _exclude)
        {
            Chips.Add(new ExploreChip(ExploreChipKind.Exclude, Localized.Format(Strings.Explore_ExcludesChip, Name(id)), id));
        }

        if (AppliedAuthor.Length > 0)
        {
            Chips.Add(new ExploreChip(ExploreChipKind.Author, Localized.Format(Strings.Explore_AuthorChip, AppliedAuthor), 0));
        }

        if (DateRange(_time.GetUtcNow()) is { } range)
        {
            var added = range.Field == CatalogDateField.Added;
            var text = (range.From, range.To) switch
            {
                ({ } from, { } to) => Localized.Format(added ? Strings.Explore_PublishedBetweenChip : Strings.Explore_UpdatedBetweenChip,
                    Formats.DateTimeWithZone(from), Formats.DateTimeWithZone(to)),
                (null, { } to) => Localized.Format(added ? Strings.Explore_PublishedBeforeChip : Strings.Explore_UpdatedBeforeChip, Formats.DateTimeWithZone(to)),
                ({ } from, null) => Localized.Format(added ? Strings.Explore_PublishedSinceChip : Strings.Explore_UpdatedSinceChip, Formats.DateTimeWithZone(from)),
                _ => null,
            };
            if (text is not null)
            {
                Chips.Add(new ExploreChip(ExploreChipKind.Dates, text, 0));
            }
        }

        if (IsAdultChanged)
        {
            Chips.Add(new ExploreChip(ExploreChipKind.Adult,
                Adult.Value == AdultContentPolicy.Blur ? Strings.Explore_AdultBlurredChip : Strings.Explore_AdultShownChip, 0));
        }

        OnPropertyChanged(nameof(HasChips));
        OnPropertyChanged(nameof(ClearText));
        OnPropertyChanged(nameof(FiltersButtonText));
        OnPropertyChanged(nameof(FiltersButtonName));
        UpdateSectionTexts();
    }

    private void UpdateSectionTexts()
    {
        foreach (var option in FilterSections)
        {
            option.Text = option.Panel switch
            {
                ExplorePanel.Categories => Counted(Strings.Explore_CategoriesAndHeroes, _include.Count + _exclude.Count),
                ExplorePanel.Author => Counted(Strings.Explore_Author, AppliedAuthor.Length > 0 ? 1 : 0),
                ExplorePanel.Dates => Counted(Strings.Explore_Date, DateRange(_time.GetUtcNow()) is null ? 0 : 1),
                _ => Counted(Strings.Explore_AdultContent, IsAdultChanged ? 1 : 0),
            };
        }
    }

    private static string Counted(string text, int count) => count == 0 ? text : Localized.Format(Strings.Explore_WithCount, text, count);

    private void Arrange()
    {
        var columns = Math.Max(Columns, 1);
        var count = 0;
        foreach (var cards in Cards.Chunk(columns))
        {
            if (count < Rows.Count && Rows[count].Cards.SequenceEqual(cards))
            {
                count++;
                continue;
            }

            if (count < Rows.Count)
            {
                Rows[count] = new CardRow(cards);
            }
            else
            {
                Rows.Add(new CardRow(cards));
            }

            count++;
        }

        while (Rows.Count > count)
        {
            Rows.RemoveAt(Rows.Count - 1);
        }

        OnPropertyChanged(nameof(HasCards));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(CanAskProvider));
        OnPropertyChanged(nameof(IsPlainEmpty));
        OnPropertyChanged(nameof(EmptyText));
    }

    private sealed record TypedDay(DateOnly? Day);
}
