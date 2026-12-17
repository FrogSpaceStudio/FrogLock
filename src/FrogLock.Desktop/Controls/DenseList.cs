using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Reactive;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace FrogLock.Desktop.Controls;

public class DenseList : ListBox
{
    public static readonly StyledProperty<object?> HeaderProperty =
        AvaloniaProperty.Register<DenseList, object?>(nameof(Header));

    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    private IDisposable? _rowHeight;

    protected override Type StyleKeyOverride => typeof(DenseList);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _rowHeight = this.GetResourceObservable("RowHeightComfortable")
            .Subscribe(new AnonymousObserver<object?>(_ => Dispatcher.UIThread.Post(Remeasure, DispatcherPriority.Background)));
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _rowHeight?.Dispose();
        _rowHeight = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void Remeasure()
    {
        foreach (var layoutable in this.GetVisualDescendants().OfType<Layoutable>())
        {
            layoutable.InvalidateMeasure();
        }
    }

    protected override void PrepareContainerForItemOverride(Control container, object? item, int index)
    {
        if (container is ContentControl row && item is not Control && ItemTemplate is { } template && row.Content is not Control)
        {
            row.SetValue(ContentControl.ContentTemplateProperty, null, BindingPriority.Style);
            row.SetValue(ContentControl.ContentProperty, template.Build(item), BindingPriority.Style);
        }

        base.PrepareContainerForItemOverride(container, item, index);
    }
}
