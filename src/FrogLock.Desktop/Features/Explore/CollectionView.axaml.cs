using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Features.Explore;

public sealed partial class CollectionView : UserControl
{
    private CollectionViewModel? _collection;

    public CollectionView()
    {
        InitializeComponent();
        Header.SizeChanged += (_, _) => Fit();
        Actions.AddHandler(LostFocusEvent, OnActionLostFocus, RoutingStrategies.Bubble, handledEventsToo: true);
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
        var scale = this.FindResource("FontSizeLabel") is double size ? size / 13 : 1;
        Head.Classes.Set("stacked", Header.Bounds.Width < (double)this.FindResource("CollectionSideFrom")! * scale);
    }

    private void OnActionLostFocus(object? sender, RoutedEventArgs e)
    {
        if (e.Source is Button button)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!(button.IsEffectivelyVisible && button.IsEffectivelyEnabled) && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is null)
                {
                    FocusOrder.FocusNear(button);
                }
            }, DispatcherPriority.Loaded);
        }
    }
}
