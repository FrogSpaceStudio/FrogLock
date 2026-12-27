using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FrogLock.Desktop.Controls.Charts;

public sealed class KillLanes : Control
{
    private const double Thickness = 2;

    private const double Spacing = 4;

    public static readonly StyledProperty<IReadOnlyList<double>?> OursProperty = AvaloniaProperty.Register<KillLanes, IReadOnlyList<double>?>(nameof(Ours));

    public static readonly StyledProperty<IReadOnlyList<double>?> TheirsProperty = AvaloniaProperty.Register<KillLanes, IReadOnlyList<double>?>(nameof(Theirs));

    public static readonly StyledProperty<double> DurationProperty = AvaloniaProperty.Register<KillLanes, double>(nameof(Duration));

    public static readonly StyledProperty<double> GutterProperty = AvaloniaProperty.Register<KillLanes, double>(nameof(Gutter));

    public static readonly StyledProperty<IBrush?> OursBrushProperty = AvaloniaProperty.Register<KillLanes, IBrush?>(nameof(OursBrush));

    public static readonly StyledProperty<IBrush?> TheirsBrushProperty = AvaloniaProperty.Register<KillLanes, IBrush?>(nameof(TheirsBrush));

    static KillLanes() => AffectsRender<KillLanes>(OursProperty, TheirsProperty, DurationProperty, GutterProperty, OursBrushProperty, TheirsBrushProperty);

    public IReadOnlyList<double>? Ours
    {
        get => GetValue(OursProperty);
        set => SetValue(OursProperty, value);
    }

    public IReadOnlyList<double>? Theirs
    {
        get => GetValue(TheirsProperty);
        set => SetValue(TheirsProperty, value);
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

    public IBrush? OursBrush
    {
        get => GetValue(OursBrushProperty);
        set => SetValue(OursBrushProperty, value);
    }

    public IBrush? TheirsBrush
    {
        get => GetValue(TheirsBrushProperty);
        set => SetValue(TheirsBrushProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var scale = ChartGeometry.Scaling(this);
        var height = Math.Max(0, (Bounds.Height - Spacing) / 2);
        foreach (var (times, brush, top) in new[] { (Ours, OursBrush, 0.0), (Theirs, TheirsBrush, height + Spacing) })
        {
            foreach (var at in times ?? [])
            {
                var x = Timeline.X(at, Duration, Gutter, Bounds.Width);
                context.FillRectangle(brush ?? Brushes.Transparent, ChartGeometry.Snap(new Rect(Math.Min(x, Bounds.Width - Thickness), top, Thickness, height), scale));
            }
        }
    }
}
