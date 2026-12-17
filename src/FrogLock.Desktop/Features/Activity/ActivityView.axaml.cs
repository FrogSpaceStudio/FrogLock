using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FrogLock.Desktop.Controls;

namespace FrogLock.Desktop.Features.Activity;

public sealed partial class ActivityView : UserControl
{
    private ActivityViewModel? _activity;

    private bool _focusInside;

    public ActivityView()
    {
        InitializeComponent();
        foreach (var list in (DenseList[])[InProgressList, AttentionList])
        {
            list.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
            list.AddHandler(GotFocusEvent, OnListGotFocus, RoutingStrategies.Bubble, handledEventsToo: true);
        }

        AddHandler(GotFocusEvent, (_, _) => _focusInside = true, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(LostFocusEvent, (_, _) => Dispatcher.UIThread.Post(ReturnFocus, DispatcherPriority.Loaded), RoutingStrategies.Bubble, handledEventsToo: true);
        DataContextChanged += (_, _) =>
        {
            if (_activity is not null)
            {
                _activity.InProgress.CollectionChanged -= OnRowsChanged;
                _activity.Attention.CollectionChanged -= OnRowsChanged;
            }

            _activity = DataContext as ActivityViewModel;
            if (_activity is not null)
            {
                _activity.InProgress.CollectionChanged += OnRowsChanged;
                _activity.Attention.CollectionChanged += OnRowsChanged;
            }
        };
    }

    private static void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Tab)
        {
            return;
        }

        if (e.KeyModifiers == KeyModifiers.None && e.Source is ListBoxItem row
            && row.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => button.IsEffectivelyVisible && button.IsEffectivelyEnabled) is { } action)
        {
            action.Focus(NavigationMethod.Tab);
            e.Handled = true;
        }
        else if (e.KeyModifiers == KeyModifiers.Shift && e.Source is Button button && button.FindAncestorOfType<ListBoxItem>() is { } owner)
        {
            owner.Focus(NavigationMethod.Tab);
            e.Handled = true;
        }
    }

    private static void OnListGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (sender is DenseList list && e.Source is Button button && button.FindAncestorOfType<ListBoxItem>() is { DataContext: ActivityRow row })
        {
            list.SelectedItem = row;
        }
    }

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        Dispatcher.UIThread.Post(ReturnFocus, DispatcherPriority.Loaded);

    private void ReturnFocus()
    {
        if (!this.IsAttachedToVisualTree())
        {
            return;
        }

        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Visual { IsEffectivelyVisible: true } focused && focused.IsAttachedToVisualTree())
        {
            _focusInside = focused == this || this.IsVisualAncestorOf(focused);
            return;
        }

        if (!_focusInside)
        {
            return;
        }

        var list = InProgressList.IsEffectivelyVisible ? InProgressList : AttentionList.IsEffectivelyVisible ? AttentionList : null;
        var target = list is null ? null
            : list.SelectedItem is { } selected && list.ContainerFromItem(selected) is { } chosen ? chosen
            : list.ContainerFromIndex(0);
        (target ?? Views.ContainerFromIndex(Math.Max(0, Views.SelectedIndex)))?.Focus(NavigationMethod.Tab);
    }
}
