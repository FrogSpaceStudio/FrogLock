using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FrogLock.Desktop.Navigation;

namespace FrogLock.Desktop.Shell;

[PseudoClasses(":fills-window", ":on-veil")]
public sealed class OverlayHost : TemplatedControl
{
    public static readonly StyledProperty<object?> ContentProperty =
        AvaloniaProperty.Register<OverlayHost, object?>(nameof(Content));

    private IInputElement? _returnFocus;

    public OverlayHost()
    {
        IsVisible = false;
        AddHandler(LostFocusEvent, (_, _) => Dispatcher.UIThread.Post(KeepFocusInside, DispatcherPriority.Loaded), Avalonia.Interactivity.RoutingStrategies.Bubble,
            handledEventsToo: true);
    }

    public object? Content
    {
        get => GetValue(ContentProperty);
        private set => SetValue(ContentProperty, value);
    }

    public bool IsOpen => Content is not null;

    public event EventHandler? Closed;

    public void Open(object content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (IsOpen)
        {
            throw new InvalidOperationException("Ya hay un superpuesto abierto: solo se admite uno a la vez.");
        }

        _returnFocus = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        PseudoClasses.Set(":fills-window", content is ScreenViewModel { FillsWindow: true });
        PseudoClasses.Set(":on-veil", content is ScreenViewModel { SitsOnVeil: true });
        Content = content;
        IsVisible = true;
        Dispatcher.UIThread.Post(() => FocusOrder.FocusFirst(this), DispatcherPriority.Loaded);
    }

    public void Close()
    {
        if (!IsOpen)
        {
            return;
        }

        Content = null;
        IsVisible = false;
        if (_returnFocus is { } opener && !opener.Focus(NavigationMethod.Tab) && opener is Visual gone)
        {
            FocusOrder.FocusNear(gone);
        }

        _returnFocus = null;
        Closed?.Invoke(this, EventArgs.Empty);
    }

    private void KeepFocusInside()
    {
        if (IsOpen && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is null)
        {
            FocusOrder.FocusFirst(this);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && IsOpen)
        {
            Close();
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }
}

internal static class FocusOrder
{
    public static bool FocusFirst(Visual region) => First(region)?.Focus(NavigationMethod.Tab) ?? false;

    public static InputElement? First(Visual region) => region.GetVisualDescendants()
        .OfType<InputElement>()
        .FirstOrDefault(element => element.Focusable && element.IsTabStop && element.IsEffectivelyEnabled && element.IsEffectivelyVisible);

    public static bool FocusNear(Visual gone) => gone.IsAttachedToVisualTree() && gone.GetVisualAncestors().Any(FocusFirst);

    public static void InPlace(Visual inside, Action move)
    {
        var following = inside.GetSelfAndVisualAncestors().OfType<ScrollViewer>().Where(scroll => scroll.BringIntoViewOnFocusChange).ToList();
        following.ForEach(scroll => scroll.BringIntoViewOnFocusChange = false);
        try
        {
            move();
        }
        finally
        {
            following.ForEach(scroll => scroll.BringIntoViewOnFocusChange = true);
        }
    }
}
