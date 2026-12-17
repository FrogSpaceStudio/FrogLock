using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace FrogLock.Desktop.Features.Order;

public sealed partial class OrderView : UserControl
{
    private const double DragThreshold = 4;

    private OrderViewModel? _order;
    private OrderRow? _dragged;
    private OrderItem? _target;
    private Point _start;
    private bool _dragging;

    private bool _refocus;

    public OrderView()
    {
        InitializeComponent();
        RowsList.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
        RowsList.AddHandler(PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
        RowsList.AddHandler(PointerMovedEvent, OnPointerMoved, RoutingStrategies.Tunnel);
        RowsList.AddHandler(PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Tunnel);
        RowsList.AddHandler(PointerCaptureLostEvent, (_, _) => EndDrag(), RoutingStrategies.Bubble);
        PositionBox.AddHandler(KeyDownEvent, OnPositionKeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        if (_order is not null)
        {
            _order.Moved -= OnMoved;
        }

        _order = DataContext as OrderViewModel;
        if (_order is not null)
        {
            _order.Moved += OnMoved;
        }

        base.OnDataContextChanged(e);
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (_order is not { } order)
        {
            return;
        }

        switch (e.Key, e.KeyModifiers)
        {
            case (Key.Up, KeyModifiers.Alt):
                _refocus = order.MoveUpCommand.CanExecute(null);
                order.MoveUpCommand.Execute(null);
                e.Handled = true;
                break;
            case (Key.Down, KeyModifiers.Alt):
                _refocus = order.MoveDownCommand.CanExecute(null);
                order.MoveDownCommand.Execute(null);
                e.Handled = true;
                break;
            case (Key.Escape, _) when _dragging:
                RowsList.Focus();
                EndDrag();
                e.Handled = true;
                break;
        }
    }

    private void OnPositionKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _order is { } order)
        {
            order.MoveToPositionCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnMoved(OrderRow row)
    {
        var refocus = _refocus;
        _refocus = false;
        Dispatcher.UIThread.Post(() =>
        {
            RowsList.ScrollIntoView(row);
            if (refocus && RowsList.ContainerFromItem(row) is { } container)
            {
                container.Focus(NavigationMethod.Directional);
            }
        }, DispatcherPriority.Loaded);
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_order is null || !e.GetCurrentPoint(RowsList).Properties.IsLeftButtonPressed
            || (e.Source as Visual)?.FindAncestorOfType<Border>(includeSelf: true) is not { } grip || !grip.Classes.Contains("grip")
            || grip.DataContext is not OrderRow row)
        {
            return;
        }

        _order.SelectedItem = row;
        _dragged = row;
        _start = e.GetPosition(RowsList);
        e.Pointer.Capture(RowsList);
        e.Handled = true;
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragged is null)
        {
            return;
        }

        var point = e.GetPosition(RowsList);
        if (!_dragging && Math.Abs(point.Y - _start.Y) < DragThreshold)
        {
            return;
        }

        _dragging = true;
        Show(TargetAt(e));
    }

    private async void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragged is not { } dragged)
        {
            return;
        }

        var target = _dragging ? _target : null;
        e.Pointer.Capture(null);
        EndDrag();
        if (target is not null && _order is { } order)
        {
            _refocus = true;
            await order.DropAsync(dragged, target);
        }
    }

    private OrderItem? TargetAt(PointerEventArgs e)
    {
        if (RowsList.ItemsPanelRoot is not { } panel || RowsList.GetRealizedContainers().FirstOrDefault() is not { Bounds.Height: > 0 } realized
            || _order?.Items is not { Count: > 0 } items)
        {
            return null;
        }

        var index = (int)Math.Floor(e.GetPosition(panel).Y / realized.Bounds.Height);
        return items[Math.Clamp(index, 0, items.Count - 1)];
    }

    private void Show(OrderItem? target)
    {
        if (ReferenceEquals(target, _target))
        {
            return;
        }

        if (_target is not null)
        {
            _target.IsDropTarget = false;
        }

        _target = target;
        if (_target is not null)
        {
            _target.IsDropTarget = true;
        }
    }

    private void EndDrag()
    {
        Show(null);
        _dragged = null;
        _dragging = false;
    }
}
