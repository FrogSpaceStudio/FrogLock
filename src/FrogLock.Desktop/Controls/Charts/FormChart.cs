using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FrogLock.Desktop.Controls.Charts;

public sealed class FormChart : Control
{
    internal const double Headroom = 0.02;

    internal const double DotRadius = 3.5;

    public static readonly StyledProperty<IReadOnlyList<double>?> ValuesProperty =
        AvaloniaProperty.Register<FormChart, IReadOnlyList<double>?>(nameof(Values));

    public static readonly StyledProperty<double> ReferenceProperty =
        AvaloniaProperty.Register<FormChart, double>(nameof(Reference), double.NaN);

    public static readonly StyledProperty<double> MinimumProperty =
        AvaloniaProperty.Register<FormChart, double>(nameof(Minimum), 0.3);

    public static readonly StyledProperty<double> MaximumProperty =
        AvaloniaProperty.Register<FormChart, double>(nameof(Maximum), 0.7);

    public static readonly StyledProperty<IBrush?> LineBrushProperty =
        AvaloniaProperty.Register<FormChart, IBrush?>(nameof(LineBrush));

    public static readonly StyledProperty<IBrush?> AreaBrushProperty =
        AvaloniaProperty.Register<FormChart, IBrush?>(nameof(AreaBrush));

    public static readonly StyledProperty<IBrush?> ReferenceBrushProperty =
        AvaloniaProperty.Register<FormChart, IBrush?>(nameof(ReferenceBrush));

    public static readonly StyledProperty<IBrush?> GridBrushProperty =
        AvaloniaProperty.Register<FormChart, IBrush?>(nameof(GridBrush));

    static FormChart()
    {
        AffectsRender<FormChart>(ValuesProperty, ReferenceProperty, MinimumProperty, MaximumProperty, LineBrushProperty, AreaBrushProperty,
            ReferenceBrushProperty, GridBrushProperty);
    }

    public IReadOnlyList<double>? Values
    {
        get => GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public double Reference
    {
        get => GetValue(ReferenceProperty);
        set => SetValue(ReferenceProperty, value);
    }

    public double Minimum
    {
        get => GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public IBrush? LineBrush
    {
        get => GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
    }

    public IBrush? AreaBrush
    {
        get => GetValue(AreaBrushProperty);
        set => SetValue(AreaBrushProperty, value);
    }

    public IBrush? ReferenceBrush
    {
        get => GetValue(ReferenceBrushProperty);
        set => SetValue(ReferenceBrushProperty, value);
    }

    public IBrush? GridBrush
    {
        get => GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    internal static (double Low, double High) Range(IReadOnlyList<double>? values, double reference, double minimum, double maximum)
    {
        var low = minimum;
        var high = maximum;
        foreach (var value in (values ?? []).Append(reference).Where(ChartGeometry.IsNumber))
        {
            low = Math.Min(low, value - Headroom);
            high = Math.Max(high, value + Headroom);
        }

        return (low, high);
    }

    internal static double[] Guides(double top, double height) => [top, top + (height / 3), top + (height * 2 / 3), top + height];

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var scale = ChartGeometry.Scaling(this);
        var width = Bounds.Width;
        var top = DotRadius;
        var height = Math.Max(0, Bounds.Height - (2 * DotRadius));
        var grid = ChartGeometry.Pen(GridBrush, 1, dashed: true);
        foreach (var y in Guides(top, height))
        {
            var snapped = ChartGeometry.Snap(y, scale) + 0.5;
            context.DrawLine(grid, new Point(0, snapped), new Point(width, snapped));
        }

        var (low, high) = Range(Values, Reference, Minimum, Maximum);
        if (ChartGeometry.IsNumber(Reference))
        {
            var y = ChartGeometry.Snap(ChartGeometry.Y(Reference, low, high, top, height), scale) + 0.5;
            context.DrawLine(ChartGeometry.Pen(ReferenceBrush, 1, dashed: true), new Point(0, y), new Point(width, y));
        }

        var points = ChartGeometry.Series(Values ?? [], low, high, DotRadius, width - DotRadius, top, height);
        if (points.Count == 0)
        {
            return;
        }

        context.DrawGeometry(AreaBrush, null, ChartGeometry.Area(points, top + height));
        context.DrawGeometry(null, ChartGeometry.Pen(LineBrush, 2), ChartGeometry.Line(points));
        context.DrawEllipse(LineBrush, null, points[^1], DotRadius, DotRadius);
    }
}
