using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Controls;

[TemplatePart("PART_Toggle", typeof(ToggleButton), IsRequired = true)]
[TemplatePart("PART_Popup", typeof(Popup), IsRequired = true)]
public sealed class Dropdown : ContentControl
{
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<Dropdown, string?>(nameof(Text));

    public static readonly StyledProperty<Geometry?> IconProperty = AvaloniaProperty.Register<Dropdown, Geometry?>(nameof(Icon));

    public static readonly StyledProperty<ThumbnailSource?> ImageProperty = AvaloniaProperty.Register<Dropdown, ThumbnailSource?>(nameof(Image));

    public static readonly StyledProperty<bool> IsMarkedProperty = AvaloniaProperty.Register<Dropdown, bool>(nameof(IsMarked));

    public static readonly StyledProperty<string?> SpokenNameProperty = AvaloniaProperty.Register<Dropdown, string?>(nameof(SpokenName));

    public static readonly StyledProperty<bool> IsOpenProperty = AvaloniaProperty.Register<Dropdown, bool>(nameof(IsOpen));

    public static readonly StyledProperty<bool> AlignsRightProperty = AvaloniaProperty.Register<Dropdown, bool>(nameof(AlignsRight));

    public static readonly StyledProperty<bool> ClosesOnPickProperty = AvaloniaProperty.Register<Dropdown, bool>(nameof(ClosesOnPick));

    private ToggleButton? _toggle;
    private Popup? _popup;
    private Point? _placedAt;

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public Geometry? Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public ThumbnailSource? Image
    {
        get => GetValue(ImageProperty);
        set => SetValue(ImageProperty, value);
    }

    public bool IsMarked
    {
        get => GetValue(IsMarkedProperty);
        set => SetValue(IsMarkedProperty, value);
    }

    public string? SpokenName
    {
        get => GetValue(SpokenNameProperty);
        set => SetValue(SpokenNameProperty, value);
    }

    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public bool ClosesOnPick
    {
        get => GetValue(ClosesOnPickProperty);
        set => SetValue(ClosesOnPickProperty, value);
    }

    public bool AlignsRight
    {
        get => GetValue(AlignsRightProperty);
        set => SetValue(AlignsRightProperty, value);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (_popup is not null)
        {
            _popup.Opened -= OnOpened;
        }

        _toggle = e.NameScope.Find<ToggleButton>("PART_Toggle");
        _popup = e.NameScope.Find<Popup>("PART_Popup");
        if (_popup is not null)
        {
            LayoutUpdated -= OnLayoutUpdated;
            LayoutUpdated += OnLayoutUpdated;
            _popup.Opened += OnOpened;
            _popup.Placement = AlignsRight ? PlacementMode.BottomEdgeAlignedRight : PlacementMode.BottomEdgeAlignedLeft;
            _popup.Child?.AddHandler(KeyDownEvent, OnContentKeyDown, RoutingStrategies.Bubble, handledEventsToo: true);
            _popup.Child?.AddHandler(InputElement.TappedEvent, OnContentTapped, RoutingStrategies.Bubble, handledEventsToo: true);
            _popup.Child?.AddHandler(Button.ClickEvent, OnContentClicked, RoutingStrategies.Bubble, handledEventsToo: true);
        }
    }

    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        if (!IsOpen || _popup is not { } popup || _toggle is null || TopLevel.GetTopLevel(this) is not { } window
            || _toggle.TranslatePoint(default, window) is not { } at || at == _placedAt)
        {
            return;
        }

        _placedAt = at;
        popup.HorizontalOffset = 1;
        popup.HorizontalOffset = 0;
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        _placedAt = TopLevel.GetTopLevel(this) is { } window ? _toggle?.TranslatePoint(default, window) : null;
        if (_popup?.Child is { } content)
        {
            Dispatcher.UIThread.Post(() => FocusContent(content), DispatcherPriority.Loaded);
        }
    }

    private static void FocusContent(Control content)
    {
        var target = FocusOrder.First(content);
        if (target is ListBoxItem && target.FindAncestorOfType<ListBox>() is { SelectedIndex: >= 0 and var chosen } list)
        {
            list.ScrollIntoView(chosen);
            target = list.ContainerFromIndex(chosen) as InputElement ?? target;
        }

        target?.Focus(NavigationMethod.Tab);
    }

    private void OnContentKeyDown(object? sender, KeyEventArgs e)
    {
        if ((e.Key == Key.Escape && !e.Handled) || (ClosesOnPick && e.Key == Key.Enter))
        {
            Close();
            e.Handled = true;
        }
    }

    private void OnContentTapped(object? sender, TappedEventArgs e)
    {
        if (ClosesOnPick && (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null)
        {
            Close();
        }
    }

    private void OnContentClicked(object? sender, RoutedEventArgs e)
    {
        if (ClosesOnPick && e.Source is Button and not ToggleButton)
        {
            Close();
        }
    }

    private void Close()
    {
        IsOpen = false;
        _toggle?.Focus(NavigationMethod.Tab);
    }
}
