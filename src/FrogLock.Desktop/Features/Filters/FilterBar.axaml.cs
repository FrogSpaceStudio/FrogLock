using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using FrogLock.Desktop.Shell;
using FrogLock.Desktop.Theme;

namespace FrogLock.Desktop.Features.Filters;

public sealed partial class FilterBar : UserControl
{
    public static readonly StyledProperty<bool> IsCompactProperty = AvaloniaProperty.Register<FilterBar, bool>(nameof(IsCompact));

    public static readonly StyledProperty<string?> NoHeroesTextProperty = AvaloniaProperty.Register<FilterBar, string?>(nameof(NoHeroesText));

    public static readonly StyledProperty<string?> SearchProperty =
        AvaloniaProperty.Register<FilterBar, string?>(nameof(Search), "", defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<string?> SearchPlaceholderProperty = AvaloniaProperty.Register<FilterBar, string?>(nameof(SearchPlaceholder));

    public static readonly StyledProperty<string?> SearchNameProperty = AvaloniaProperty.Register<FilterBar, string?>(nameof(SearchName));

    public static readonly StyledProperty<bool> ShowsSortProperty = AvaloniaProperty.Register<FilterBar, bool>(nameof(ShowsSort), true);

    public static readonly StyledProperty<bool> ShowsSearchProperty = AvaloniaProperty.Register<FilterBar, bool>(nameof(ShowsSearch), true);

    private const double SearchShare = 0.25;

    private FilterBarViewModel? _bar;

    public FilterBar()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_bar is not null)
            {
                _bar.PropertyChanged -= OnBarChanged;
            }

            _bar = DataContext as FilterBarViewModel;
            if (_bar is not null)
            {
                _bar.PropertyChanged += OnBarChanged;
            }
        };
        HeroList.AddHandler(KeyDownEvent, OnOptionKeyDown, RoutingStrategies.Tunnel);
        CategoryList.AddHandler(KeyDownEvent, OnOptionKeyDown, RoutingStrategies.Tunnel);
        HeroSearchBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && DataContext is FilterBarViewModel bar)
            {
                bar.PickFirstHeroCommand.Execute(null);
                e.Handled = true;
            }
        };
        CategorySearchBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && DataContext is FilterBarViewModel bar)
            {
                bar.PickFirstCategoryCommand.Execute(null);
                e.Handled = true;
            }
        };
    }

    public bool IsCompact
    {
        get => GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    public string? NoHeroesText
    {
        get => GetValue(NoHeroesTextProperty);
        set => SetValue(NoHeroesTextProperty, value);
    }

    public string? Search
    {
        get => GetValue(SearchProperty);
        set => SetValue(SearchProperty, value);
    }

    public string? SearchPlaceholder
    {
        get => GetValue(SearchPlaceholderProperty);
        set => SetValue(SearchPlaceholderProperty, value);
    }

    public string? SearchName
    {
        get => GetValue(SearchNameProperty);
        set => SetValue(SearchNameProperty, value);
    }

    public bool ShowsSort
    {
        get => GetValue(ShowsSortProperty);
        set => SetValue(ShowsSortProperty, value);
    }

    public bool ShowsSearch
    {
        get => GetValue(ShowsSearchProperty);
        set => SetValue(ShowsSearchProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ShowsSearchProperty && !ShowsSearch)
        {
            Bar.Classes.Add("searchless");
            Bar.Children.Remove(SearchBox);
        }

        if (change.Property == BoundsProperty && Bounds.Width > 0 && this.FindResource("SortTabsMinWidth") is double wanted)
        {
            var scale = this.FindResource("FontSizeLabel") is double size ? size / 13 : 1;
            IsCompact = Bounds.Width < wanted * scale;
            SearchBox.Width = WindowLayout.GetMode(this) is LayoutMode.Narrow or LayoutMode.Medium
                ? double.NaN
                : Math.Clamp(Bounds.Width * SearchShare, (double)this.FindResource("BarSearchMinWidth")!, (double)this.FindResource("BarSearchMaxWidth")!);
        }
    }

    private void OnBarChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FilterBarViewModel.ShowsHeroes) or nameof(FilterBarViewModel.ShowsCategories))
        {
            Motion.FadeIn(Menus);
            Motion.FadeIn(Order);
        }
    }

    private static void OnOptionKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not ListBox list || e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Up or Key.Down)
            || e.Source is not CheckBox { DataContext: FilterOption option } || list.ItemsSource is not IList<FilterOption> options)
        {
            return;
        }

        var index = options.IndexOf(option) + (e.Key == Key.Down ? 1 : -1);
        if (index >= 0 && index < options.Count)
        {
            list.ScrollIntoView(index);
            list.ContainerFromIndex(index)?.GetVisualDescendants().OfType<CheckBox>().FirstOrDefault()?.Focus(NavigationMethod.Directional);
        }

        e.Handled = true;
    }
}
