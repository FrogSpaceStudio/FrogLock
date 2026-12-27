using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace FrogLock.Desktop.Controls.Charts;

internal static class Timeline
{
    private static readonly double[] _steps = [60, 120, 300, 600, 900, 1800, 3600];

    public static double X(double seconds, double duration, double gutter, double width) =>
        gutter + (duration <= 0 ? 0 : Math.Clamp(seconds / duration, 0, 1) * Math.Max(0, width - gutter));

    public static double Seconds(double x, double duration, double gutter, double width) =>
        width <= gutter ? 0 : Math.Clamp((x - gutter) / (width - gutter), 0, 1) * Math.Max(0, duration);

    public static int Minute(double seconds, double duration) => (int)Math.Clamp(Math.Floor(seconds / 60), 0, LastMinute(duration));

    public static int LastMinute(double duration) => Math.Max(0, (int)Math.Ceiling(duration / 60) - 1);

    public static IReadOnlyList<double> Ticks(double duration, double width, double spacing)
    {
        if (duration <= 0 || width <= 0)
        {
            return [];
        }

        var step = _steps.FirstOrDefault(candidate => candidate / duration * width >= spacing, _steps[^1]);
        var ticks = new List<double>();
        for (var at = 0.0; at < duration && (at == 0 || (duration - at) / duration * width >= spacing); at += step)
        {
            ticks.Add(at);
        }

        return ticks;
    }

    public static double[] Spread(IReadOnlyList<double> centers, double size, double gap, double left, double right)
    {
        var places = new double[centers.Count];
        for (var i = 0; i < centers.Count; i++)
        {
            var wanted = Math.Max(left, centers[i] - (size / 2));
            places[i] = i == 0 ? wanted : Math.Max(wanted, places[i - 1] + size + gap);
        }

        var limit = right - size;
        for (var i = places.Length - 1; i >= 0 && places[i] > limit; i--)
        {
            places[i] = Math.Max(left, limit);
            limit = places[i] - size - gap;
        }

        return places;
    }
}

public sealed class TimelineCallout : Decorator
{
    public static readonly StyledProperty<double> AtProperty = AvaloniaProperty.Register<TimelineCallout, double>(nameof(At));

    public static readonly StyledProperty<double> DurationProperty = AvaloniaProperty.Register<TimelineCallout, double>(nameof(Duration));

    public static readonly StyledProperty<double> GutterProperty = AvaloniaProperty.Register<TimelineCallout, double>(nameof(Gutter));

    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<TimelineCallout, double>(nameof(Spacing));

    static TimelineCallout()
    {
        AffectsArrange<TimelineCallout>(AtProperty, DurationProperty, GutterProperty, SpacingProperty);
    }

    public double At
    {
        get => GetValue(AtProperty);
        set => SetValue(AtProperty, value);
    }

    public double Duration
    {
        get => GetValue(DurationProperty);
        set => SetValue(DurationProperty, value);
    }

    public double Gutter
    {
        get => GetValue(GutterProperty);
        set => SetValue(GutterProperty, value);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    internal static double Place(double x, double size, double spacing, double width) =>
        x + spacing + size <= width ? x + spacing : Math.Clamp(x - spacing - size, 0, Math.Max(0, width - size));

    protected override Size MeasureOverride(Size availableSize)
    {
        Child?.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child is { } child)
        {
            child.Arrange(new Rect(new Point(Place(Timeline.X(At, Duration, Gutter, finalSize.Width), child.DesiredSize.Width, Spacing, finalSize.Width), 0), child.DesiredSize));
        }

        return finalSize;
    }
}

public sealed class TimelinePanel : Panel, INavigableContainer
{
    public static readonly AttachedProperty<double> AtProperty = AvaloniaProperty.RegisterAttached<TimelinePanel, Control, double>("At");

    public static readonly AttachedProperty<int> LaneProperty = AvaloniaProperty.RegisterAttached<TimelinePanel, Control, int>("Lane");

    public static readonly StyledProperty<double> DurationProperty = AvaloniaProperty.Register<TimelinePanel, double>(nameof(Duration));

    public static readonly StyledProperty<double> GutterProperty = AvaloniaProperty.Register<TimelinePanel, double>(nameof(Gutter));

    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<TimelinePanel, double>(nameof(Spacing), 2);

    static TimelinePanel()
    {
        AffectsArrange<TimelinePanel>(DurationProperty, GutterProperty, SpacingProperty);
        AffectsParentArrange<TimelinePanel>(AtProperty, LaneProperty);
    }

    public double Duration
    {
        get => GetValue(DurationProperty);
        set => SetValue(DurationProperty, value);
    }

    public double Gutter
    {
        get => GetValue(GutterProperty);
        set => SetValue(GutterProperty, value);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public static double GetAt(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        return control.GetValue(AtProperty);
    }

    public static void SetAt(Control control, double value)
    {
        ArgumentNullException.ThrowIfNull(control);
        control.SetValue(AtProperty, value);
    }

    public static int GetLane(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        return control.GetValue(LaneProperty);
    }

    public static void SetLane(Control control, int value)
    {
        ArgumentNullException.ThrowIfNull(control);
        control.SetValue(LaneProperty, value);
    }

    public IInputElement? GetControl(NavigationDirection direction, IInputElement? from, bool wrap)
    {
        var order = Children.OrderBy(GetAt).ThenBy(GetLane).ToList();
        if (order.Count == 0)
        {
            return null;
        }

        var index = from is Control control ? order.IndexOf(control) : -1;
        return direction switch
        {
            NavigationDirection.First => order[0],
            NavigationDirection.Last => order[^1],
            NavigationDirection.Left or NavigationDirection.Previous => index > 0 ? order[index - 1] : wrap ? order[^1] : null,
            NavigationDirection.Right or NavigationDirection.Next => index < order.Count - 1 ? order[index + 1] : wrap ? order[0] : null,
            NavigationDirection.Up or NavigationDirection.Down when index >= 0 => Nearest(order[index], direction == NavigationDirection.Up ? -1 : 1),
            _ => null,
        };
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var height = 0.0;
        foreach (var child in Children)
        {
            child.Measure(Size.Infinity);
            height = Math.Max(height, child.DesiredSize.Height);
        }

        var lanes = Children.Count == 0 ? 0 : Children.Max(GetLane) + 1;
        return new Size(double.IsInfinity(availableSize.Width) ? Gutter : availableSize.Width, (lanes * height) + (Math.Max(0, lanes - 1) * Spacing));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = Children.Count == 0 ? default : new Size(Children.Max(child => child.DesiredSize.Width), Children.Max(child => child.DesiredSize.Height));
        foreach (var lane in Children.GroupBy(GetLane))
        {
            var pieces = lane.OrderBy(GetAt).ToList();
            var places = Timeline.Spread([.. pieces.Select(piece => Timeline.X(GetAt(piece), Duration, Gutter, finalSize.Width))], size.Width, Spacing, Gutter, finalSize.Width);
            for (var i = 0; i < pieces.Count; i++)
            {
                pieces[i].Arrange(new Rect(places[i], lane.Key * (size.Height + Spacing), size.Width, size.Height));
            }
        }

        return finalSize;
    }

    private Control? Nearest(Control from, int step)
    {
        var lane = GetLane(from) + step;
        return Children.Where(child => GetLane(child) == lane).MinBy(child => Math.Abs(GetAt(child) - GetAt(from)));
    }
}
