using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FrogLock.Desktop.Controls;
using FrogLock.Desktop.Theme;

namespace FrogLock.Desktop.Features.Library;

internal sealed class LoadOrderMotion
{
    private const double DragThreshold = 4;

    private static readonly TimeSpan _hold = TimeSpan.FromMilliseconds(300);

    private readonly DenseList _list;

    private readonly Control _copy;
    private readonly Func<LibraryViewModel?> _library;
    private readonly DispatcherTimer _holding;
    private readonly DispatcherTimer _scrolling;

    private (LibraryRow Row, IPointer Pointer, Point At, double Grab)? _press;
    private LibraryRow? _lifted;
    private bool _dropping;

    private bool _gap;
    private int _from;
    private int _to;

    private int _last;
    private double _rowHeight;

    private Point _pointer;

    private Dictionary<LibraryRow, double>? _before;
    private (LibraryRow Row, int Index, bool Visible)? _focused;

    private LibraryRow? _selected;

    public LoadOrderMotion(DenseList list, Control copy, Func<LibraryViewModel?> library)
    {
        _list = list;
        _copy = copy;
        _library = library;
        _holding = new DispatcherTimer(_hold, DispatcherPriority.Input, (_, _) => Lift());
        _holding.Stop();
        _scrolling = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Input, (_, _) => ScrollAtTheEdge());
        _scrolling.Stop();
        list.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
        list.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel);
        list.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel);
        list.PointerCaptureLost += (_, _) => Cancel();
        list.ContainerPrepared += (_, e) => Motion.Place(e.Container, Shift(e.Index));
        copy.DataContext = null;
        list.ContainerClearing += (_, e) => Motion.Place(e.Container, 0);
    }

    public LibraryQuery? Query { get; set; }

    public bool IsDragging => _lifted is not null && !_dropping;

    private ScrollViewer? Scroll => _list.Scroll as ScrollViewer;

    private double Offset => Scroll?.Offset.Y ?? 0;

    public void Cancel()
    {
        _holding.Stop();
        _press = null;
        if (IsDragging)
        {
            _to = _from;
            ShowGap();
            _ = SettleAsync(null);
        }
    }

    public void Remember()
    {
        var library = _library();
        _before = null;
        if (library is null || Query != library.Query || !_list.IsEffectivelyVisible)
        {
            return;
        }

        if (IsDragging)
        {
            _press = null;
            Release();
        }

        _selected = library.SelectedRow;
        var offset = Offset;
        var height = RowHeight();
        _before = [];
        for (var index = 0; index < library.Rows.Count; index++)
        {
            _before[library.Rows[index]] = _list.ContainerFromIndex(index) is { } container
                ? container.Bounds.Y + Motion.Shift(container) - offset
                : (index * height) - offset;
        }

        _focused = _list.GetRealizedContainers().FirstOrDefault(container => container.IsKeyboardFocusWithin) is { DataContext: LibraryRow row } focused
            ? (row, library.Rows.IndexOf(row), focused.Classes.Contains(":focus-visible"))
            : null;
    }

    public void Slide()
    {
        _gap = false;
        if (_before is not { } before)
        {
            foreach (var container in _list.GetRealizedContainers())
            {
                Motion.Place(container, 0);
            }

            return;
        }

        _before = null;
        _list.UpdateLayout();
        var offset = Offset;
        var viewport = _list.Bounds.Height;
        var moving = new List<(Control Container, double By)>();
        foreach (var container in _list.GetRealizedContainers())
        {
            var by = container.DataContext is LibraryRow row && before.TryGetValue(row, out var was)
                ? Math.Clamp(was, -container.Bounds.Height, viewport) - (container.Bounds.Y - offset)
                : 0;
            Motion.Place(container, Math.Abs(by) < 0.5 ? 0 : by);
            if (Math.Abs(by) >= 0.5)
            {
                moving.Add((container, by));
            }
        }

        if (moving.Count > 0)
        {
            var mover = moving.OrderByDescending(found => Math.Abs(found.By)).ThenByDescending(found => found.Container.DataContext == _selected).First().Container;
            mover.Classes.Set("moving", true);
            DispatcherTimer.RunOnce(() => mover.Classes.Set("moving", false), Motion.MoveTime(_list));
            foreach (var (container, _) in moving)
            {
                Motion.SlideTo(container, 0);
            }
        }

        KeepFocus();
    }

    private void KeepFocus()
    {
        if (_focused is not var (row, index, visible) || _library() is not { Rows.Count: > 0 } library)
        {
            return;
        }

        _focused = null;
        var container = _list.ContainerFromItem(row) ?? _list.ContainerFromIndex(Math.Clamp(index, 0, library.Rows.Count - 1));
        if (container is { IsKeyboardFocusWithin: false })
        {
            container.Focus(visible ? NavigationMethod.Directional : NavigationMethod.Unspecified);
        }
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_lifted is not null || !e.GetCurrentPoint(_list).Properties.IsLeftButtonPressed || e.Source is not Visual source
            || source.FindAncestorOfType<Button>(includeSelf: true) is not null
            || source.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { DataContext: LibraryRow { CanReorder: true } row } item)
        {
            return;
        }

        var grip = source.FindAncestorOfType<Border>(includeSelf: true)?.Classes.Contains("grip") == true;
        if (e.Pointer.Type == PointerType.Touch && !grip)
        {
            return;
        }

        _press = (row, e.Pointer, e.GetPosition(_list), e.GetPosition(item).Y);
        _pointer = _press.Value.At;
        _holding.Start();
        if (grip)
        {
            _library()!.SelectedRow = row;
            e.Pointer.Capture(_list);
            e.Handled = true;
        }
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_press is not { } press)
        {
            return;
        }

        _pointer = e.GetPosition(_list);
        if (_lifted is null && Math.Abs(_pointer.Y - press.At.Y) >= DragThreshold)
        {
            Lift();
        }

        if (IsDragging)
        {
            Follow();
            e.Handled = true;
        }
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        _holding.Stop();
        _press = null;
        if (IsDragging)
        {
            e.Handled = true;
            _ = SettleAsync(_to == _from ? null : _library()?.Rows[_to]);
            e.Pointer.Capture(null);
        }
    }

    private void Lift()
    {
        _holding.Stop();
        if (_press is not { } press || _library() is not { } library || !press.Row.CanReorder
            || library.Rows.IndexOf(press.Row) is not (>= 0 and var index) || _list.ContainerFromIndex(index) is not { } container)
        {
            return;
        }

        _from = _to = index;
        _last = index;
        while (_last + 1 < library.Rows.Count && library.Rows[_last + 1].CanReorder)
        {
            _last++;
        }

        _rowHeight = container.Bounds.Height;
        _lifted = press.Row;
        _gap = true;
        library.SelectedRow = press.Row;
        container.Focus(NavigationMethod.Pointer);
        _copy.DataContext = press.Row;
        _copy.Width = container.Bounds.Width;
        _copy.Height = _rowHeight;
        _copy.IsVisible = true;
        press.Row.IsDragged = true;
        press.Pointer.Capture(_list);
        _scrolling.Start();
        Follow();
    }

    private void Follow()
    {
        if (_press is not { } press)
        {
            return;
        }

        var offset = Offset;
        var lowest = Math.Max(0, Math.Min(_list.Bounds.Height - _rowHeight, (_last * _rowHeight) - offset));
        var top = Math.Clamp(_pointer.Y - press.Grab, 0, lowest);
        Motion.Place(_copy, top);
        var to = Math.Clamp((int)Math.Round((top + offset) / _rowHeight), 0, _last);
        if (to != _to)
        {
            _to = to;
            ShowGap();
        }
    }

    private void ShowGap()
    {
        if (_library() is not { } library || _lifted is null || _to >= library.Rows.Count)
        {
            return;
        }

        foreach (var container in _list.GetRealizedContainers())
        {
            Motion.SlideTo(container, Shift(_list.IndexFromContainer(container)));
        }

        for (var index = 0; index <= _last && index < library.Rows.Count; index++)
        {
            var row = library.Rows[index];
            row.ShownNumber = index == _from ? library.Rows[_to].LoadNumber : row.LoadNumber + Math.Sign(Shift(index));
        }
    }

    private double Shift(int index) =>
        !_gap ? 0
        : index == _from ? (_to - _from) * _rowHeight
        : index > _from && index <= _to ? -_rowHeight
        : index < _from && index >= _to ? _rowHeight
        : 0;

    private void ScrollAtTheEdge()
    {
        if (!IsDragging || Scroll is not { } scroll)
        {
            return;
        }

        var beyond = _pointer.Y < _rowHeight ? _pointer.Y - _rowHeight : Math.Max(0, _pointer.Y - (_list.Bounds.Height - _rowHeight));
        var step = Math.Clamp(beyond / _rowHeight, -1, 1) * _rowHeight / 4;
        var end = Math.Max(scroll.Offset.Y, ((_last + 1) * _rowHeight) - scroll.Viewport.Height);
        var next = Math.Clamp(scroll.Offset.Y + step, 0, Math.Max(0, Math.Min(end, scroll.Extent.Height - scroll.Viewport.Height)));
        if (next != scroll.Offset.Y)
        {
            scroll.Offset = scroll.Offset.WithY(next);
            Follow();
        }
    }

    private async Task SettleAsync(LibraryRow? target)
    {
        var lifted = _lifted!;
        _dropping = true;
        _scrolling.Stop();
        try
        {
            Motion.SlideTo(_copy, (_to * _rowHeight) - Offset);
            var moving = target is not null && _library() is { } library ? library.DropAsync(lifted, target) : Task.CompletedTask;
            if (Motion.MoveTime(_list) is { Ticks: > 0 } time)
            {
                await Task.Delay(time);
            }

            _copy.IsVisible = false;
            lifted.IsDragged = false;
            await moving;
        }
        finally
        {
            Release();
        }
    }

    private void Release()
    {
        _scrolling.Stop();
        _copy.IsVisible = false;
        _copy.DataContext = null;
        _dropping = false;
        if (_lifted is { } lifted)
        {
            lifted.IsDragged = false;
            _lifted = null;
        }

        foreach (var row in _library()?.Rows ?? [])
        {
            row.ShownNumber = null;
        }

        if (_gap)
        {
            _gap = false;
            foreach (var container in _list.GetRealizedContainers())
            {
                Motion.SlideTo(container, 0);
            }
        }
    }

    private double RowHeight() => _list.FindResource("LibraryListRowHeight") is double height ? height : 0;
}

public static class LoadOrderLook
{
    public static FuncValueConverter<bool, Thickness, Thickness> GapAbove { get; } = new((starts, gap) => starts ? gap : default);

    public static FuncValueConverter<bool, double> HoleOpacity { get; } = new(dragged => dragged ? 0 : 1);
}
