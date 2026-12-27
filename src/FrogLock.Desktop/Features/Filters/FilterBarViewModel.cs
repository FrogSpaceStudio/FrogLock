using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrogLock.Core.Inspection.Media;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Localization;

namespace FrogLock.Desktop.Features.Filters;

public enum BarSort
{
    Relevance,

    Default,
    Trending,

    Newest,
    MostDownloaded,

    Name,

    Updated,
}

public enum NsfwFilter
{
    Show,
    Hide,
    Only,
}

public enum BarDate
{
    Any,
    Day,
    Week,
    TwoWeeks,
    FourWeeks,

    Year,
}

public sealed record SortOption(BarSort Value, string Text);

public sealed record SizeOption(int? Min, int? Max, string Text);

public sealed record DateOption(BarDate Value, string Text);

public sealed record MatchOption(bool Excludes, string Text);

public sealed record FilterChoice(string Key, string Text, Uri? Icon = null);

public sealed partial class FilterOption(FilterChoice choice, bool selected, ThumbnailSource? icon) : ObservableObject
{
    public string Key => choice.Key;

    public string Text => choice.Text;

    public ThumbnailSource? Icon => icon;

    [ObservableProperty]
    public partial bool IsSelected { get; set; } = selected;
}

public sealed record FilterChip(string Text, ThumbnailSource? Icon, Action Remove)
{
    public string RemoveName => Localized.Format(Strings.Filters_RemoveChip, Text);
}

public sealed partial class FilterBarViewModel : ObservableObject
{
    private readonly NsfwFilter _defaultNsfw;
    private readonly TimeProvider _time;
    private readonly RequestThumbnail? _thumbnails;
    private readonly List<string> _heroes = [];
    private readonly List<string> _categories = [];
    private List<FilterChoice> _heroChoices = [];
    private List<FilterChoice> _categoryChoices = [];
    private bool _quiet;

    public FilterBarViewModel(NsfwFilter defaultNsfw, TimeProvider time, RequestThumbnail? thumbnails = null, IReadOnlyList<SortOption>? sorts = null)
    {
        SortOptions = [.. sorts ?? SortsFor(local: true)];
        _defaultNsfw = defaultNsfw;
        _time = time;
        _thumbnails = thumbnails;
        _quiet = true;
        Match = MatchOptions[0];
        Nsfw = defaultNsfw;
        Updated = DateOptions[0];
        Added = DateOptions[0];
        Size = SizeOptions[0];
        Sort = SortOptions[0];
        _quiet = false;
    }

    public static IReadOnlyList<MatchOption> MatchOptions => [new(false, Strings.Filters_Include), new(true, Strings.Filters_Exclude)];

    public static IReadOnlyList<DateOption> DateOptions =>
    [
        new(BarDate.Any, Strings.Filters_AnyTime),
        new(BarDate.Day, Strings.Filters_LastDay),
        new(BarDate.Week, Strings.Filters_LastWeek),
        new(BarDate.TwoWeeks, Strings.Filters_LastTwoWeeks),
        new(BarDate.FourWeeks, Strings.Filters_LastFourWeeks),
        new(BarDate.Year, Strings.Filters_ThisYear),
    ];

    public static IReadOnlyList<SizeOption> SizeOptions =>
    [
        new(null, null, Strings.Filters_AnySize),
        Between(10, 24),
        Between(25, 49),
        Between(50, 99),
        new(100, null, Localized.Format(Strings.Filters_SizeFrom, 100)),
    ];

    private static SizeOption Between(int min, int max) => new(min, max, Localized.Format(Strings.Filters_SizeBetween, min, max));

    public event Action? Changed;

    public event Action? SortChanged;

    public ObservableCollection<SortOption> SortOptions { get; }

    private static IReadOnlyList<SortOption> SortsFor(bool local) =>
    [
        new(BarSort.Default, local ? Strings.Explore_Recommended : Strings.Filters_Default),
        new(BarSort.Trending, Strings.Explore_Trending),
        new(BarSort.Newest, Strings.Explore_Newest),
        new(BarSort.MostDownloaded, Strings.Explore_MostDownloaded),
    ];

    public ObservableCollection<FilterOption> Heroes { get; } = [];

    public ObservableCollection<FilterOption> Categories { get; } = [];

    public ObservableCollection<FilterChip> Chips { get; } = [];

    [ObservableProperty]
    public partial bool ShowsHeroes { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowsSizes { get; set; }

    [ObservableProperty]
    public partial bool ShowsCategories { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowsFilters { get; set; } = true;

    [ObservableProperty]
    public partial string HeroSearch { get; set; } = "";

    [ObservableProperty]
    public partial string CategorySearch { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MatchHint))]
    public partial MatchOption Match { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HidesNsfw), nameof(OnlyNsfw))]
    public partial NsfwFilter Nsfw { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdatedName))]
    public partial DateOption Updated { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AddedName))]
    public partial DateOption Added { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeName), nameof(HasSize))]
    public partial SizeOption Size { get; set; }

    [ObservableProperty]
    public partial bool HideOutdated { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SortText))]
    public partial SortOption Sort { get; set; }

    public DateTimeOffset? AddedSince { get; private set; }

    public DateTimeOffset? UpdatedSince { get; private set; }

    public bool HidesNsfw
    {
        get => Nsfw == NsfwFilter.Hide;
        set => Nsfw = value ? NsfwFilter.Hide : Nsfw == NsfwFilter.Hide ? NsfwFilter.Show : Nsfw;
    }

    public bool OnlyNsfw
    {
        get => Nsfw == NsfwFilter.Only;
        set => Nsfw = value ? NsfwFilter.Only : Nsfw == NsfwFilter.Only ? NsfwFilter.Show : Nsfw;
    }

    public string MatchHint => Match?.Excludes == true ? Strings.Filters_ExcludeHint : Strings.Filters_IncludeHint;

    public string SortText => Localized.Format(Strings.Filters_SortBy, Sort?.Text ?? "");

    public IReadOnlyCollection<string> ChosenHeroes => _heroes;

    public IReadOnlyCollection<string> ChosenCategories => _categories;

    public string HeroesText => Summary(_heroes, _heroChoices, Strings.Filters_AllHeroes);

    public ThumbnailSource? HeroesIcon => _heroes.Count == 1 ? Icon(_heroChoices.Find(choice => choice.Key == _heroes[0])) : null;

    public string CategoriesText => Summary(_categories, _categoryChoices, Strings.Filters_AllCategories);

    public string HeroesName => Localized.Format(Strings.Filters_Named, Strings.Filters_Heroes, HeroesText);

    public string CategoriesName => Localized.Format(Strings.Filters_Named, Strings.Filters_Categories, CategoriesText);

    public string UpdatedName => Localized.Format(Strings.Filters_Named, Strings.Filters_Updated, Updated?.Text ?? "");

    public string AddedName => Localized.Format(Strings.Filters_Named, Strings.Filters_Added, Added?.Text ?? "");

    public string SizeName => Localized.Format(Strings.Filters_Named, Strings.Filters_Size, Size?.Text ?? "");

    public bool HasSize => Size is { Min: not null } or { Max: not null };

    public bool HasHeroes => _heroes.Count > 0;

    public bool HasCategories => _categories.Count > 0;

    public bool HasFilters => _heroes.Count > 0 || _categories.Count > 0 || HasSize || HasPanelFilters;

    public bool HasPanelFilters => Match?.Excludes == true || Nsfw != _defaultNsfw || HideOutdated || AddedSince is not null || UpdatedSince is not null;

    public bool HasNoHeroMatch => Heroes.Count == 0 && _heroChoices.Count > 0;

    public bool HasNoHeroes => _heroChoices.Count == 0;

    public bool HasNoCategoryMatch => Categories.Count == 0 && _categoryChoices.Count > 0;

    public bool HasNoCategories => _categoryChoices.Count == 0;

    public void Offer(IReadOnlyList<FilterChoice> heroes, IReadOnlyList<FilterChoice> categories)
    {
        var sortedHeroes = Sorted(heroes);
        var sortedCategories = Sorted(categories);
        if (_heroChoices.SequenceEqual(sortedHeroes) && _categoryChoices.SequenceEqual(sortedCategories))
        {
            return;
        }

        (_heroChoices, _categoryChoices) = (sortedHeroes, sortedCategories);
        ShowHeroes();
        ShowCategories();
        Announce();
        if (_wantedHero is { } wanted)
        {
            ShowOnlyHero(wanted, Nsfw);
        }
    }

    private string? _wantedHero;

    public void ShowOnlyHero(string hero, NsfwFilter nsfw)
    {
        Reset();
        Quietly(() =>
        {
            Nsfw = nsfw;
            Announce();
        });
        if (_heroChoices.Find(choice => HeroName.Same(choice.Text, hero)) is { } found)
        {
            Toggle(found.Key, _heroes);
        }
        else
        {
            _wantedHero = _heroChoices.Count == 0 ? hero : null;
            Changed?.Invoke();
        }
    }

    public void OfferRelevance(bool offered)
    {
        if (offered == (SortOptions[0].Value == BarSort.Relevance))
        {
            return;
        }

        Quietly(() =>
        {
            var chosen = Sort.Value;
            if (offered)
            {
                SortOptions.Insert(0, new(BarSort.Relevance, Strings.Explore_Relevance));
            }
            else
            {
                SortOptions.RemoveAt(0);
            }

            Sort = SortOptions.First(option => option.Value == (offered && chosen == BarSort.Default ? BarSort.Relevance
                : !offered && chosen == BarSort.Relevance ? BarSort.Default
                : chosen));
        });
    }

    public void OfferLocalSorts(bool offered, bool relevance) => Quietly(() =>
    {
        var chosen = Sort.Value;
        List<SortOption> wanted = [.. SortsFor(offered).Where(option => offered || option.Value is BarSort.Default or BarSort.Newest)];
        if (offered && relevance)
        {
            wanted.Insert(0, new(BarSort.Relevance, Strings.Explore_Relevance));
        }

        if (SortOptions.SequenceEqual(wanted))
        {
            return;
        }

        SortOptions.Clear();
        foreach (var option in wanted)
        {
            SortOptions.Add(option);
        }

        Sort = wanted.FirstOrDefault(option => option.Value == chosen) ?? wanted[0];
    });

    public void ShowNsfw(NsfwFilter value) => Quietly(() => Nsfw = value);

    public void Reset() => Quietly(() =>
    {
        _wantedHero = null;
        _heroes.Clear();
        _categories.Clear();
        HeroSearch = "";
        CategorySearch = "";
        Size = SizeOptions[0];
        ResetPanel();
        ShowHeroes();
        ShowCategories();
        Announce();
    });

    [RelayCommand]
    private void ToggleHero(FilterOption option) => Toggle(option.Key, _heroes);

    [RelayCommand]
    private void ToggleCategory(FilterOption option) => Toggle(option.Key, _categories);

    [RelayCommand]
    private void PickFirstHero()
    {
        if (Heroes.FirstOrDefault() is { } first)
        {
            if (!first.IsSelected)
            {
                ToggleHero(first);
            }

            HeroSearch = "";
        }
    }

    [RelayCommand]
    private void PickFirstCategory()
    {
        if (Categories.FirstOrDefault() is { } first)
        {
            if (!first.IsSelected)
            {
                ToggleCategory(first);
            }

            CategorySearch = "";
        }
    }

    [RelayCommand]
    private static void RemoveChip(FilterChip chip) => chip.Remove();

    [RelayCommand]
    private void Clear()
    {
        Reset();
        Changed?.Invoke();
    }

    [RelayCommand]
    private void ClearPanel()
    {
        Quietly(ResetPanel);
        Announce();
        Changed?.Invoke();
    }

    private void ResetPanel()
    {
        Match = MatchOptions[0];
        Nsfw = _defaultNsfw;
        Updated = DateOptions[0];
        Added = DateOptions[0];
        HideOutdated = false;
    }

    partial void OnHeroSearchChanged(string value) => ShowHeroes();

    partial void OnCategorySearchChanged(string value) => ShowCategories();

    partial void OnMatchChanged(MatchOption value) => Filtered(value is not null);

    partial void OnNsfwChanged(NsfwFilter value) => Filtered(true);

    partial void OnUpdatedChanged(DateOption value)
    {
        UpdatedSince = value is null ? UpdatedSince : Since(value.Value);
        Filtered(value is not null);
    }

    partial void OnAddedChanged(DateOption value)
    {
        AddedSince = value is null ? AddedSince : Since(value.Value);
        Filtered(value is not null);
    }

    partial void OnSizeChanged(SizeOption value) => Filtered(value is not null);

    partial void OnHideOutdatedChanged(bool value) => Filtered(true);

    partial void OnSortChanged(SortOption value)
    {
        if (!_quiet && value is not null)
        {
            SortChanged?.Invoke();
        }
    }

    private DateTimeOffset? Since(BarDate date)
    {
        var now = _time.GetUtcNow();
        return date switch
        {
            BarDate.Day => now.AddDays(-1),
            BarDate.Week => now.AddDays(-7),
            BarDate.TwoWeeks => now.AddDays(-14),
            BarDate.FourWeeks => now.AddDays(-28),
            BarDate.Year => new DateTimeOffset(_time.GetLocalNow().Year, 1, 1, 0, 0, 0, _time.GetLocalNow().Offset),
            _ => null,
        };
    }

    private static string Summary(List<string> chosen, List<FilterChoice> choices, string none) => chosen.Count switch
    {
        0 => none,
        1 when choices.Find(choice => choice.Key == chosen[0]) is { } one => one.Text,
        var count => Localized.Format(Strings.Filters_SelectedCount, count.ToString(CultureInfo.CurrentCulture)),
    };

    private ThumbnailSource? Icon(FilterChoice? choice) =>
        choice?.Icon is { } icon && _thumbnails is not null ? new ThumbnailSource(_thumbnails, icon, ThumbnailSpec.Icon) : null;

    private static List<FilterChoice> Sorted(IEnumerable<FilterChoice> choices) => [.. choices.OrderBy(choice => choice.Text, StringComparer.CurrentCulture)];

    private void Fill(ObservableCollection<FilterOption> shown, List<FilterChoice> choices, List<string> chosen)
    {
        if (shown.Count == choices.Count && shown.Select(option => (option.Key, option.Text, option.Icon is not null))
            .SequenceEqual(choices.Select(choice => (choice.Key, choice.Text, choice.Icon is not null && _thumbnails is not null))))
        {
            foreach (var option in shown)
            {
                option.IsSelected = chosen.Contains(option.Key);
            }

            return;
        }

        shown.Clear();
        foreach (var choice in choices)
        {
            shown.Add(new FilterOption(choice, chosen.Contains(choice.Key), Icon(choice)));
        }
    }

    private void Toggle(string key, List<string> chosen)
    {
        if (!chosen.Remove(key))
        {
            chosen.Add(key);
        }

        ShowHeroes();
        ShowCategories();
        Filtered(true);
    }

    private void Filtered(bool valid)
    {
        if (!valid || _quiet)
        {
            return;
        }

        Announce();
        Changed?.Invoke();
    }

    private void Announce()
    {
        foreach (var name in new[] { nameof(HeroesText), nameof(HeroesIcon), nameof(HeroesName), nameof(CategoriesText), nameof(CategoriesName), nameof(HasHeroes), nameof(HasCategories), nameof(HasFilters), nameof(HasPanelFilters) })
        {
            OnPropertyChanged(name);
        }

        ShowChips();
    }

    private void ShowChips()
    {
        Chips.Clear();
        foreach (var (keys, choices) in new[] { (_heroes, _heroChoices), (_categories, _categoryChoices) })
        {
            foreach (var choice in keys.Select(key => choices.Find(choice => choice.Key == key)).OfType<FilterChoice>().ToList())
            {
                Chips.Add(new FilterChip(Match.Excludes ? Localized.Format(Strings.Filters_ExcludedChip, choice.Text) : choice.Text, Icon(choice), () => Toggle(choice.Key, keys)));
            }
        }

        Add(HasSize, Size.Text, () => Size = SizeOptions[0]);
        Add(Updated.Value != BarDate.Any, Localized.Format(Strings.Filters_Named, Strings.Filters_Updated, Updated.Text), () => Updated = DateOptions[0]);
        Add(Added.Value != BarDate.Any, Localized.Format(Strings.Filters_Named, Strings.Filters_Added, Added.Text), () => Added = DateOptions[0]);
        Add(Nsfw != _defaultNsfw && Nsfw == NsfwFilter.Hide, Strings.Filters_HideNsfw, () => Nsfw = _defaultNsfw);
        Add(Nsfw == NsfwFilter.Only, Strings.Filters_OnlyNsfw, () => Nsfw = _defaultNsfw);
        Add(HideOutdated, Strings.Filters_HideOutdated, () => HideOutdated = false);

        void Add(bool active, string text, Action remove)
        {
            if (active)
            {
                Chips.Add(new FilterChip(text, null, remove));
            }
        }
    }

    private void ShowHeroes()
    {
        Fill(Heroes, Matching(_heroChoices, HeroSearch), _heroes);
        OnPropertyChanged(nameof(HasNoHeroMatch));
        OnPropertyChanged(nameof(HasNoHeroes));
    }

    private void ShowCategories()
    {
        Fill(Categories, Matching(_categoryChoices, CategorySearch), _categories);
        OnPropertyChanged(nameof(HasNoCategoryMatch));
        OnPropertyChanged(nameof(HasNoCategories));
    }

    private static List<FilterChoice> Matching(List<FilterChoice> choices, string search)
    {
        var typed = search.Trim();
        return typed.Length == 0 ? choices : [.. choices.Where(choice => HeroName.Matches(choice.Text, typed))];
    }

    private void Quietly(Action change)
    {
        var quiet = _quiet;
        _quiet = true;
        try
        {
            change();
        }
        finally
        {
            _quiet = quiet;
        }
    }
}
