using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace FrogLock.Desktop.Features.Explore;

public sealed partial class ExploreView : UserControl
{
    private const int ExcludeColumn = 3;

    private ExploreViewModel? _explore;
    private bool _focusFirstOnResults;

    private long? _categoryFocusId;
    private CategorySlot _categoryFocusSlot = CategorySlot.Include;
    private bool _categoryByKeyboard;

    private bool _panelByKeyboard;

    private bool _keyInsidePanel;

    public ExploreView()
    {
        InitializeComponent();
        CardList.AddHandler(KeyDownEvent, OnGridKeyDown, RoutingStrategies.Tunnel);
        ResultList.AddHandler(KeyDownEvent, OnGridKeyDown, RoutingStrategies.Tunnel);
        CategoryList.AddHandler(KeyDownEvent, OnCategoryKeyDown, RoutingStrategies.Tunnel);
        CategoryList.AddHandler(GotFocusEvent, OnCategoryGotFocus);
        CategoryList.AddHandler(Button.ClickEvent, OnCategoryClick);
        foreach (var list in new ListBox[] { CardList, ResultList, CategoryList })
        {
            list.LayoutUpdated += (_, _) =>
            {
                if (KeyboardNavigation.GetTabOnceActiveElement(list) is Visual active
                    && (TopLevel.GetTopLevel(active) is null || !active.IsEffectivelyVisible))
                {
                    KeyboardNavigation.SetTabOnceActiveElement(list, null);
                }
            };
        }

        FiltersButton.AddHandler(KeyDownEvent, (_, e) => _panelByKeyboard = e.Key is Key.Enter or Key.Space, RoutingStrategies.Tunnel);
        FiltersButton.AddHandler(PointerPressedEvent, (_, _) => _panelByKeyboard = false, RoutingStrategies.Tunnel);
        FilterPanel.AddHandler(KeyDownEvent, (_, _) => _keyInsidePanel = true, RoutingStrategies.Tunnel);
        FilterPanel.AddHandler(PointerPressedEvent, (_, _) => _keyInsidePanel = false, RoutingStrategies.Tunnel);

        CardList.AddHandler(GotFocusEvent, (_, e) =>
        {
            if (_explore is { } explore && e.Source is Button { DataContext: CatalogCard card })
            {
                explore.Selected = card;
            }
        });
        ResultsArea.PropertyChanged += (_, change) =>
        {
            if (change.Property == BoundsProperty)
            {
                FitColumns();
            }
        };
        DataContextChanged += (_, _) =>
        {
            if (_explore is not null)
            {
                _explore.PropertyChanged -= OnExploreChanged;
            }

            _explore = DataContext as ExploreViewModel;
            if (_explore is not null)
            {
                _explore.PropertyChanged += OnExploreChanged;
                FitColumns();
            }
        };
        AttachedToVisualTree += (_, _) =>
        {
            if (_explore is { } explore && TopLevel.GetTopLevel(this) is { } top)
            {
                explore.CardPixels = (double)this.FindResource("ExploreCardWidth")! * top.RenderScaling;
            }

            Dispatcher.UIThread.Post(() =>
            {
                if (_explore is not { } explore)
                {
                    return;
                }

                if (Results.Scroll is ScrollViewer scroll && explore.ScrollOffset > 0)
                {
                    scroll.Offset = scroll.Offset.WithY(explore.ScrollOffset);
                }

                if (explore.LastOpened is { } opened)
                {
                    FocusCard(opened.Index);
                }
                else if (explore.LastOpenedIndex >= 0 && explore.Cards.Count > 0)
                {
                    FocusCard(Math.Min(explore.LastOpenedIndex, explore.Cards.Count - 1));
                }
            }, DispatcherPriority.Loaded);
        };
        DetachedFromVisualTree += (_, _) =>
        {
            if (_explore is { } explore && Results.Scroll is ScrollViewer scroll)
            {
                explore.ScrollOffset = scroll.Offset.Y;
            }
        };
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _explore is { IsPanelOpen: true } explore)
        {
            explore.OpenPanel = ExplorePanel.None;
            FiltersButton.Focus(NavigationMethod.Tab);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && e.Source == AuthorBox && _explore is { } author)
        {
            author.ApplyAuthorCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && (e.Source == DateFromBox || e.Source == DateToBox) && _explore is { } dates)
        {
            dates.ApplyDatesCommand.Execute(null);
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    private ListBox Results => _explore?.IsList == true ? ResultList : CardList;

    internal bool FocusCard(int index)
    {
        if (_explore is not { } explore || index < 0 || index >= explore.Cards.Count)
        {
            return false;
        }

        if (explore.IsList)
        {
            ResultList.ScrollIntoView(index);
            ResultList.SelectedIndex = index;
            return ResultList.ContainerFromIndex(index)?.Focus(NavigationMethod.Directional) ?? false;
        }

        var card = explore.Cards[index];
        var row = index / Math.Max(explore.Columns, 1);
        CardList.ScrollIntoView(row);
        var button = CardList.ContainerFromIndex(row)?.GetVisualDescendants().OfType<Button>().FirstOrDefault(candidate => candidate.DataContext == card);
        return button?.Focus(NavigationMethod.Directional) ?? false;
    }

    private void OnGridKeyDown(object? sender, KeyEventArgs e)
    {
        if (_explore is not { } explore || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.PageDown or Key.PageUp:
                var command = e.Key == Key.PageDown ? explore.NextPageCommand : explore.PreviousPageCommand;
                if (command.CanExecute(null))
                {
                    _focusFirstOnResults = true;
                    command.Execute(null);
                }

                e.Handled = true;
                break;
            case Key.Enter when sender == ResultList && e.Source is Visual row
                && row.GetSelfAndVisualAncestors().OfType<ListBoxItem>().FirstOrDefault()?.DataContext is CatalogCard chosen:
                explore.OpenCommand.Execute(chosen);
                e.Handled = true;
                break;
            case Key.Left or Key.Right or Key.Up or Key.Down when e.Source is Visual source
                && source.GetSelfAndVisualAncestors().OfType<Button>().FirstOrDefault()?.DataContext is CatalogCard card:
                var step = e.Key switch
                {
                    Key.Left => -1,
                    Key.Right => 1,
                    Key.Up => -explore.Columns,
                    _ => explore.Columns,
                };
                FocusCard(card.Index + step);
                e.Handled = true;
                break;
        }
    }

    private enum CategorySlot
    {
        Fold,
        Include,
        Exclude,
    }

    private static CategorySlot? SlotOf(object? source) => source switch
    {
        CheckBox box => Grid.GetColumn(box) == ExcludeColumn ? CategorySlot.Exclude : CategorySlot.Include,
        Button button when button.Classes.Contains("fold") => CategorySlot.Fold,
        _ => null,
    };

    private void OnCategoryGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (e.Source is not Control { DataContext: CategoryRow row } control || SlotOf(control) is not { } slot)
        {
            return;
        }

        if (e.NavigationMethod == NavigationMethod.Tab)
        {
            var index = IndexOfCategory(_categoryFocusId);
            if (FocusCategory(Math.Max(index, 0), index >= 0 ? _categoryFocusSlot : CategorySlot.Include))
            {
                return;
            }
        }

        _categoryFocusId = row.Category.Id;
        _categoryFocusSlot = slot;
    }

    private void OnCategoryKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || e.Source is not Control { DataContext: CategoryRow row } control || SlotOf(control) is not { } slot
            || _explore is not { } explore)
        {
            return;
        }

        var index = explore.CategoryRows.IndexOf(row);
        switch (e.Key)
        {
            case Key.Up or Key.Down:
                FocusCategory(index + (e.Key == Key.Down ? 1 : -1), slot);
                e.Handled = true;
                break;
            case Key.Left or Key.Right:
                var first = row.HasChildren ? CategorySlot.Fold : CategorySlot.Include;
                FocusCategory(index, (CategorySlot)Math.Clamp((int)slot + (e.Key == Key.Right ? 1 : -1), (int)first, (int)CategorySlot.Exclude));
                e.Handled = true;
                break;
            case Key.Space or Key.Enter:
                _categoryByKeyboard = true;
                break;
        }
    }

    private void OnCategoryClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not Control { DataContext: CategoryRow row } control || SlotOf(control) is not { } slot)
        {
            return;
        }

        var id = row.Category.Id;
        var method = _categoryByKeyboard ? NavigationMethod.Directional : NavigationMethod.Pointer;
        _categoryByKeyboard = false;
        Dispatcher.UIThread.Post(() => FocusCategory(IndexOfCategory(id), slot, method), DispatcherPriority.Loaded);
    }

    private int IndexOfCategory(long? id) =>
        id is { } wanted && _explore is { } explore ? explore.CategoryRows.ToList().FindIndex(row => row.Category.Id == wanted) : -1;

    private bool FocusCategory(int index, CategorySlot slot, NavigationMethod method = NavigationMethod.Directional)
    {
        if (_explore is not { } explore || index < 0 || index >= explore.CategoryRows.Count)
        {
            return false;
        }

        var wanted = slot == CategorySlot.Fold && !explore.CategoryRows[index].HasChildren ? CategorySlot.Include : slot;
        CategoryList.ScrollIntoView(index);
        var target = CategoryList.ContainerFromIndex(index)?.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(candidate => SlotOf(candidate) == wanted);
        return target?.Focus(method) ?? false;
    }

    private void OnExploreChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExploreViewModel.OpenPanel))
        {
            var byKeyboard = _panelByKeyboard;
            _panelByKeyboard = false;
            if (_explore is { IsPanelOpen: true })
            {
                if (byKeyboard)
                {
                    Dispatcher.UIThread.Post(FocusFilterSection, DispatcherPriority.Loaded);
                }
            }
            else if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Visual focused && FilterPanel.IsVisualAncestorOf(focused))
            {
                FiltersButton.Focus(_keyInsidePanel ? NavigationMethod.Tab : NavigationMethod.Pointer);
            }

            return;
        }

        if (e.PropertyName == nameof(ExploreViewModel.Results) && _focusFirstOnResults)
        {
            _focusFirstOnResults = false;
            Dispatcher.UIThread.Post(() => FocusCard(0), DispatcherPriority.Loaded);
        }
        else if (e.PropertyName == nameof(ExploreViewModel.Layout) && _explore?.Selected is { } selected)
        {
            Dispatcher.UIThread.Post(() =>
            {
                var index = _explore.Cards.IndexOf(selected);
                if (index < 0)
                {
                    return;
                }

                if (_explore.IsList)
                {
                    ResultList.ScrollIntoView(index);
                }
                else
                {
                    CardList.ScrollIntoView(index / Math.Max(_explore.Columns, 1));
                }
            }, DispatcherPriority.Loaded);
        }
    }

    private void FocusFilterSection()
    {
        if (_explore is { IsPanelOpen: true } explore)
        {
            FilterSectionsList.ContainerFromItem(explore.FilterSection)?.Focus(NavigationMethod.Tab);
        }
    }

    private void FitColumns()
    {
        if (_explore is null || ResultsArea.Bounds.Width <= 0)
        {
            return;
        }

        var card = (double)this.FindResource("ExploreCardWidth")!;
        var gap = (double)this.FindResource("Space4")!;
        var room = this.FindResource("CardGridRoom") is Thickness margin ? margin.Left + margin.Right : 0;
        _explore.Columns = Math.Max(1, (int)((ResultsArea.Bounds.Width - room + gap) / (card + gap)));
    }
}
