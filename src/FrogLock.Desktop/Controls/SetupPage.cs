using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FrogLock.Desktop.Shell;

namespace FrogLock.Desktop.Controls;

[TemplatePart("PART_Heading", typeof(InputElement), IsRequired = true)]
[TemplatePart("PART_Scroll", typeof(ScrollViewer), IsRequired = true)]
[TemplatePart("PART_AsideColumn", typeof(Layoutable), IsRequired = true)]
[PseudoClasses(":overflows")]
public sealed class SetupPage : TemplatedControl
{
    public static readonly StyledProperty<string?> HeadingProperty = AvaloniaProperty.Register<SetupPage, string?>(nameof(Heading));

    public static readonly StyledProperty<string?> LedeProperty = AvaloniaProperty.Register<SetupPage, string?>(nameof(Lede));

    public static readonly StyledProperty<object?> BodyProperty = AvaloniaProperty.Register<SetupPage, object?>(nameof(Body));

    public static readonly StyledProperty<object?> FootProperty = AvaloniaProperty.Register<SetupPage, object?>(nameof(Foot));

    public static readonly StyledProperty<object?> AsideProperty = AvaloniaProperty.Register<SetupPage, object?>(nameof(Aside));

    private InputElement? _heading;
    private ScrollViewer? _scroll;
    private Layoutable? _aside;

    public string? Heading
    {
        get => GetValue(HeadingProperty);
        set => SetValue(HeadingProperty, value);
    }

    public string? Lede
    {
        get => GetValue(LedeProperty);
        set => SetValue(LedeProperty, value);
    }

    public object? Body
    {
        get => GetValue(BodyProperty);
        set => SetValue(BodyProperty, value);
    }

    public object? Foot
    {
        get => GetValue(FootProperty);
        set => SetValue(FootProperty, value);
    }

    public object? Aside
    {
        get => GetValue(AsideProperty);
        set => SetValue(AsideProperty, value);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (_scroll is not null)
        {
            _scroll.ScrollChanged -= OnScrollChanged;
        }

        _heading = e.NameScope.Find<InputElement>("PART_Heading");
        _aside = e.NameScope.Find<Layoutable>("PART_AsideColumn");
        _scroll = e.NameScope.Find<ScrollViewer>("PART_Scroll");
        if (_scroll is not null)
        {
            _scroll.ScrollChanged += OnScrollChanged;
        }
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        FocusHeading(DispatcherPriority.Background);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == HeadingProperty && IsLoaded)
        {
            FocusHeading(DispatcherPriority.Loaded);
        }
        else if (change.Property == WindowLayout.ModeProperty && change.GetNewValue<LayoutMode>() == LayoutMode.Wide)
        {
            foreach (var hidden in _aside?.GetVisualDescendants().OfType<Layoutable>() ?? [])
            {
                hidden.InvalidateMeasure();
            }
        }
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e) =>
        PseudoClasses.Set(":overflows", _scroll!.Extent.Height > _scroll.Viewport.Height + 0.5);

    private void FocusHeading(DispatcherPriority priority) =>
        Dispatcher.UIThread.Post(() => _heading?.Focus(NavigationMethod.Unspecified), priority);
}
