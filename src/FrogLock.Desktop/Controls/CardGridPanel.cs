using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace FrogLock.Desktop.Controls;

public sealed class CardGridPanel : VirtualizingPanel
{
    public static readonly StyledProperty<double> ItemMinWidthProperty =
        AvaloniaProperty.Register<CardGridPanel, double>(nameof(ItemMinWidth), 1);

    public static readonly StyledProperty<double> ItemHeightProperty =
        AvaloniaProperty.Register<CardGridPanel, double>(nameof(ItemHeight), 1);

    public static readonly StyledProperty<double> MediaRatioProperty =
        AvaloniaProperty.Register<CardGridPanel, double>(nameof(MediaRatio));

    public static readonly StyledProperty<int> MaxColumnsProperty =
        AvaloniaProperty.Register<CardGridPanel, int>(nameof(MaxColumns), int.MaxValue);

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<CardGridPanel, double>(nameof(Spacing));

    public static readonly StyledProperty<double> FootRoomProperty =
        AvaloniaProperty.Register<CardGridPanel, double>(nameof(FootRoom));

    public static readonly StyledProperty<bool> HoldsViewProperty =
        AvaloniaProperty.Register<CardGridPanel, bool>(nameof(HoldsView));

    private readonly Dictionary<int, Control> _realized = [];

    private readonly Dictionary<Control, int> _indexOf = [];

    private readonly Dictionary<Control, object?> _itemOf = [];

    private readonly Dictionary<Control, object> _recycleKeyOf = [];

    private readonly Dictionary<object, Stack<Control>> _recycled = [];

    private Rect _viewport;

    private int _columns = 1;

    private double _itemWidth;

    private double _itemHeight;

    private int _scrollToIndex = -1;

    static CardGridPanel()
    {
        AffectsMeasure<CardGridPanel>(ItemMinWidthProperty, ItemHeightProperty, SpacingProperty, MediaRatioProperty, MaxColumnsProperty, FootRoomProperty);
    }

    public CardGridPanel()
    {
        EffectiveViewportChanged += OnEffectiveViewportChanged;
        AddHandler(RequestBringIntoViewEvent, OnRequestBringIntoView);
    }

    public double ItemMinWidth
    {
        get => GetValue(ItemMinWidthProperty);
        set => SetValue(ItemMinWidthProperty, value);
    }

    public double ItemHeight
    {
        get => GetValue(ItemHeightProperty);
        set => SetValue(ItemHeightProperty, value);
    }

    public double MediaRatio
    {
        get => GetValue(MediaRatioProperty);
        set => SetValue(MediaRatioProperty, value);
    }

    public int MaxColumns
    {
        get => GetValue(MaxColumnsProperty);
        set => SetValue(MaxColumnsProperty, value);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public double FootRoom
    {
        get => GetValue(FootRoomProperty);
        set => SetValue(FootRoomProperty, value);
    }

    public bool HoldsView
    {
        get => GetValue(HoldsViewProperty);
        set => SetValue(HoldsViewProperty, value);
    }

    public int Columns => _columns;

    private double RowStep => _itemHeight + Spacing;

    protected override Size MeasureOverride(Size availableSize)
    {
        var items = Items;
        var spacing = Spacing;
        var minWidth = Math.Max(ItemMinWidth, 1);
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : minWidth;
        _columns = Math.Clamp((int)((width + spacing) / (minWidth + spacing)), 1, Math.Max(MaxColumns, 1));
        _itemWidth = Math.Max(0, (width - (spacing * (_columns - 1))) / _columns);
        _itemHeight = ItemHeight + (MediaRatio > 0 ? _itemWidth / MediaRatio : 0);
        var rows = (items.Count + _columns - 1) / _columns;

        var (first, last) = VisibleRange(items.Count);
        foreach (var (index, container) in _realized.ToList())
        {
            if ((index < first || index > last) && index != _scrollToIndex && !container.IsKeyboardFocusWithin)
            {
                Recycle(container);
            }
        }

        for (var index = first; index <= last; index++)
        {
            if (!_realized.ContainsKey(index))
            {
                Realize(items, index);
            }
        }

        var size = new Size(_itemWidth, _itemHeight);
        foreach (var container in _realized.Values)
        {
            container.Measure(size);
        }

        return new Size(width, rows == 0 ? 0 : (rows * _itemHeight) + ((rows - 1) * spacing) + FootRoom);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var (index, container) in _realized)
        {
            container.Arrange(SlotOf(index));
        }

        return finalSize;
    }

    protected override Control? ScrollIntoView(int index)
    {
        var items = Items;
        if (index < 0 || index >= items.Count)
        {
            return null;
        }

        var slot = SlotOf(index);
        _scrollToIndex = index;
        try
        {
            var container = ContainerFromIndex(index) ?? Realize(items, index);
            container.Measure(slot.Size);
            container.Arrange(slot);

            if (!new Rect(Bounds.Size).Contains(slot))
            {
                UpdateLayout();
            }

            container.BringIntoView();
            if (!_viewport.Contains(slot))
            {
                UpdateLayout();
            }

            return container;
        }
        finally
        {
            _scrollToIndex = -1;
        }
    }

    protected override Control? ContainerFromIndex(int index) => _realized.GetValueOrDefault(index);

    protected override int IndexFromContainer(Control container) => _indexOf.GetValueOrDefault(container, -1);

    protected override IEnumerable<Control>? GetRealizedContainers() => _realized.OrderBy(pair => pair.Key).Select(pair => pair.Value).ToList();

    protected override IInputElement? GetControl(NavigationDirection direction, IInputElement? from, bool wrap)
    {
        var count = Items.Count;
        var fromIndex = from is Control control ? IndexFromContainer(control) : -1;
        if (count == 0 || (fromIndex < 0 && direction is not (NavigationDirection.First or NavigationDirection.Last)))
        {
            return null;
        }

        var page = Math.Max(1, (int)(_viewport.Height / Math.Max(RowStep, 1))) * _columns;
        var lastRow = (count - 1) / _columns;
        int? to = direction switch
        {
            NavigationDirection.First => 0,
            NavigationDirection.Last => count - 1,
            NavigationDirection.Left => fromIndex - 1,
            NavigationDirection.Right => fromIndex + 1,
            NavigationDirection.Up => fromIndex - _columns,
            NavigationDirection.Down when fromIndex / _columns < lastRow => Math.Min(fromIndex + _columns, count - 1),
            NavigationDirection.PageUp => Math.Max(fromIndex - page, fromIndex % _columns),
            NavigationDirection.PageDown => Math.Min(fromIndex + page, count - 1),
            _ => null,
        };

        if (to is not { } target)
        {
            return null;
        }

        if (target < 0 || target >= count)
        {
            if (!wrap)
            {
                return null;
            }

            target = ((target % count) + count) % count;
        }

        return target == fromIndex ? from : ScrollIntoView(target);
    }

    protected override void OnItemsChanged(IReadOnlyList<object?> items, NotifyCollectionChangedEventArgs e)
    {
        base.OnItemsChanged(items, e);
        var moved = new List<(Control Container, int From, int To)>();
        var claimed = new HashSet<int>();
        foreach (var (index, container) in _realized.ToList())
        {
            var now = IndexOf(items, _itemOf.GetValueOrDefault(container), index);
            if (now < 0 || !claimed.Add(now))
            {
                Recycle(container);
            }
            else
            {
                moved.Add((container, index, now));
            }
        }

        _realized.Clear();
        foreach (var (container, from, to) in moved)
        {
            _realized[to] = container;
            _indexOf[container] = to;
        }

        foreach (var (container, from, to) in moved.Where(change => change.From != change.To))
        {
            ItemContainerGenerator?.ItemContainerIndexChanged(container, from, to);
        }

        InvalidateMeasure();
    }

    private static int IndexOf(IReadOnlyList<object?> items, object? item, int hint)
    {
        if (item is null)
        {
            return -1;
        }

        if (hint < items.Count && ReferenceEquals(items[hint], item))
        {
            return hint;
        }

        for (var index = 0; index < items.Count; index++)
        {
            if (ReferenceEquals(items[index], item))
            {
                return index;
            }
        }

        return -1;
    }

    private Rect SlotOf(int index)
    {
        var columns = Math.Max(_columns, 1);
        var row = index / columns;
        var column = index % columns;
        return new Rect(column * (_itemWidth + Spacing), row * RowStep, _itemWidth, _itemHeight);
    }

    private (int First, int Last) VisibleRange(int count)
    {
        if (count == 0)
        {
            return (0, -1);
        }

        var viewport = _viewport;
        if (viewport.Width <= 0 && viewport.Height <= 0)
        {
            var height = TopLevel.GetTopLevel(this)?.ClientSize.Height ?? 0;
            viewport = new Rect(0, 0, 0, height > 0 ? height : _itemHeight * 4);
        }

        var step = Math.Max(RowStep, 1);
        var firstRow = Math.Max(0, (int)(viewport.Top / step));
        var lastRow = Math.Max(firstRow, (int)(Math.Max(viewport.Bottom - 1, 0) / step));
        var first = Math.Min(firstRow * _columns, count - 1);
        var last = Math.Min(((lastRow + 1) * _columns) - 1, count - 1);
        return (first, last);
    }

    private Control Realize(IReadOnlyList<object?> items, int index)
    {
        var generator = ItemContainerGenerator ?? throw new InvalidOperationException(nameof(ItemContainerGenerator));
        var item = items[index];
        Control container;
        if (!generator.NeedsContainer(item, index, out var recycleKey))
        {
            container = (Control)item!;
            generator.PrepareItemContainer(container, item, index);
            AddInternalChild(container);
            generator.ItemContainerPrepared(container, item, index);
        }
        else if (recycleKey is not null && _recycled.TryGetValue(recycleKey, out var pool) && pool.TryPop(out var reused))
        {
            container = reused;
            generator.PrepareItemContainer(container, item, index);
            container.SetCurrentValue(IsVisibleProperty, true);
            generator.ItemContainerPrepared(container, item, index);
        }
        else
        {
            container = generator.CreateContainer(item, index, recycleKey);
            if (recycleKey is not null)
            {
                _recycleKeyOf[container] = recycleKey;
            }

            generator.PrepareItemContainer(container, item, index);
            AddInternalChild(container);
            generator.ItemContainerPrepared(container, item, index);
        }

        _realized[index] = container;
        _indexOf[container] = index;
        _itemOf[container] = item;
        return container;
    }

    private void Recycle(Control container)
    {
        if (_indexOf.Remove(container, out var index) && _realized.TryGetValue(index, out var at) && ReferenceEquals(at, container))
        {
            _realized.Remove(index);
        }

        _itemOf.Remove(container, out var item);
        if (ReferenceEquals(item, container) || !_recycleKeyOf.TryGetValue(container, out var recycleKey))
        {
            ItemContainerGenerator?.ClearItemContainer(container);
            RemoveInternalChild(container);
            return;
        }

        ItemContainerGenerator?.ClearItemContainer(container);
        container.SetCurrentValue(IsVisibleProperty, false);
        if (!_recycled.TryGetValue(recycleKey, out var pool))
        {
            pool = new Stack<Control>();
            _recycled[recycleKey] = pool;
        }

        pool.Push(container);
    }

    private void OnRequestBringIntoView(object? sender, RequestBringIntoViewEventArgs e)
    {
        if (HoldsView)
        {
            e.Handled = true;
        }
        else if (FootRoom > 0)
        {
            e.TargetRect = e.TargetRect.WithHeight(e.TargetRect.Height + FootRoom);
        }
    }

    private void OnEffectiveViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
    {
        if (e.EffectiveViewport == _viewport)
        {
            return;
        }

        var before = VisibleRange(Items.Count);
        _viewport = e.EffectiveViewport;
        if (VisibleRange(Items.Count) != before || _realized.Count == 0)
        {
            InvalidateMeasure();
        }
    }
}
