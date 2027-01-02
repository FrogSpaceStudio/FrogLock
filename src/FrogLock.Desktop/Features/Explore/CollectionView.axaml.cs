using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Explore;

public sealed partial class CollectionView : UserControl
{
    private CollectionViewModel? _collection;

    private (Button Action, IInputElement Holder)? _lent;

    public CollectionView()
    {
        InitializeComponent();
        Header.SizeChanged += (_, _) => Fit();
        Center.SizeChanged += (_, _) => Fit();
        Figures.PropertyChanged += (_, e) =>
        {
            if (e.Property == ItemsControl.ItemsSourceProperty)
            {
                Dispatcher.UIThread.Post(Fit, DispatcherPriority.Loaded);
            }
        };
        Actions.AddHandler(LostFocusEvent, OnActionLostFocus, RoutingStrategies.Bubble, handledEventsToo: true);
        foreach (var button in Actions.Children.OfType<Button>())
        {
            button.PropertyChanged += OnActionChanged;
        }

        AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(Restore, DispatcherPriority.Loaded);
        DetachedFromVisualTree += (_, _) =>
        {
            if (_collection is { } collection)
            {
                collection.ScrollOffset = PageScroll.Offset.Y;
            }
        };
        Results.EmptiedWithFocus += (_, _) =>
        {
            if (ShowTabs.SelectedItem is { } tab && ShowTabs.ContainerFromItem(tab) is { } item)
            {
                item.Focus(NavigationMethod.Tab);
            }
        };
        DataContextChanged += (_, _) =>
        {
            if (_collection is not null)
            {
                _collection.OpenPage = null;
            }

            _collection = DataContext as CollectionViewModel;
            if (_collection is not null)
            {
                _collection.OpenPage = page => BrowserLink.OpenAsync(this, page);
            }
        };
    }

    private void Fit()
    {
        if (!this.IsAttachedToVisualTree())
        {
            return;
        }

        var scale = this.FindResource("FontSizeLabel") is double size ? size / 13 : 1;
        Head.Classes.Set("stacked", Header.Bounds.Width < (double)this.FindResource("CollectionSideFrom")! * scale);
        var room = Center.Bounds.Width;
        var wraps = room < (double)this.FindResource("ModpackFiguresRowFrom")! * scale || RowWidth() > room;
        Figures.Classes.Set("pairs", wraps && Figures.ItemCount <= 4);
        Figures.Classes.Set("threes", wraps && Figures.ItemCount > 4);
    }

    private double RowWidth()
    {
        var gap = (Thickness)this.FindResource("StatsFlushFigurePadding")!;
        var width = 0d;
        foreach (var figure in Figures.GetRealizedContainers().Select(container => container.FindDescendantOfType<Border>()?.Child).OfType<Control>())
        {
            figure.Measure(Size.Infinity);
            width += figure.DesiredSize.Width + gap.Left + gap.Right;
            figure.InvalidateMeasure();
            gap = (Thickness)this.FindResource("StatsFigurePadding")! + (Thickness)this.FindResource("HairlineLeft")!;
        }

        return width;
    }

    private void Restore()
    {
        if (_collection is not { } collection)
        {
            return;
        }

        PageScroll.Offset = PageScroll.Offset.WithY(collection.ScrollOffset);
        if (collection.LastOpened is { } opened)
        {
            collection.LastOpened = null;
            PageScroll.UpdateLayout();
            var now = collection.Shown.IndexOf(opened.Card);
            Results.FocusCard(now >= 0 ? now : Math.Min(opened.At, collection.Shown.Count - 1));
            PageScroll.Offset = PageScroll.Offset.WithY(collection.ScrollOffset);
        }
    }

    private void OnActionLostFocus(object? sender, RoutedEventArgs e)
    {
        if (e.Source is Button button)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!(button.IsEffectivelyVisible && button.IsEffectivelyEnabled) && Focused is null)
                {
                    FocusOrder.FocusNear(button);
                    if (button.IsVisible && Focused is { } holder)
                    {
                        Lend(button, holder);
                    }
                }
            }, DispatcherPriority.Loaded);
        }
    }

    private void Lend(Button action, IInputElement holder)
    {
        _lent = (action, holder);
        holder.LostFocus += OnHolderLostFocus;
    }

    private void OnHolderLostFocus(object? sender, RoutedEventArgs e) => TakeBack();

    private (Button Action, IInputElement Holder)? TakeBack()
    {
        var lent = _lent;
        if (lent is { } taken)
        {
            taken.Holder.LostFocus -= OnHolderLostFocus;
            _lent = null;
        }

        return lent;
    }

    private void OnActionChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (_lent?.Action != sender || !(e.Property == IsVisibleProperty || e.Property == IsEffectivelyEnabledProperty))
        {
            return;
        }

        var action = (Button)sender!;
        if (action.IsVisible)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_lent?.Action == action && action.IsVisible && action.IsEffectivelyEnabled)
                {
                    TakeBack();
                }
            }, DispatcherPriority.Background);
        }
        else if (TakeBack() is { } lent)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (Focused == lent.Holder)
                {
                    FocusOrder.FocusNear(lent.Action);
                }
            }, DispatcherPriority.Loaded);
        }
    }

    private IInputElement? Focused => TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
}
