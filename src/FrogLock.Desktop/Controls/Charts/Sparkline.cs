using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FrogLock.Desktop.Controls.Charts;

public sealed class Sparkline : Control
{
    internal const double DotRadius = 2.5;

    public static readonly StyledProperty<IReadOnlyList<double>?> ValuesProperty =
        AvaloniaProperty.Register<Sparkline, IReadOnlyList<double>?>(nameof(Values));

    public static readonly StyledProperty<double> ReferenceProperty =
        AvaloniaProperty.Register<Sparkline, double>(nameof(Reference), double.NaN);

    public static readonly StyledProperty<IBrush?> LineBrushProperty =
        AvaloniaProperty.Register<Sparkline, IBrush?>(nameof(LineBrush));

    public static readonly StyledProperty<IBrush?> AreaBrushProperty =
        AvaloniaProperty.Register<Sparkline, IBrush?>(nameof(AreaBrush));

    public static readonly StyledProperty<IBrush?> ReferenceBrushProperty =
        AvaloniaProperty.Register<Sparkline, IBrush?>(nameof(ReferenceBrush));

    static Sparkline()
    {
        AffectsRender<Sparkline>(ValuesProperty, ReferenceProperty, LineBrushProperty, AreaBrushProperty, ReferenceBrushProperty);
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

    internal static (double Low, double High) Range(IReadOnlyList<double>? values, double reference)
    {
        var numbers = (values ?? []).Append(reference).Where(ChartGeometry.IsNumber).ToList();
        if (numbers.Count == 0)
        {
            return (0, 1);
        }

        var low = numbers.Min();
        var high = numbers.Max();
        var air = high > low ? (high - low) * 0.1 : Math.Max(1, Math.Abs(high) * 0.1);
        return (low - air, high + air);
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var scale = ChartGeometry.Scaling(this);
        var width = Bounds.Width;
        var top = DotRadius;
        var height = Math.Max(0, Bounds.Height - (2 * DotRadius));
        var (low, high) = Range(Values, Reference);
        var points = ChartGeometry.Curve(ChartGeometry.Series(Values ?? [], low, high, DotRadius, width - DotRadius, top, height));
        if (points.Count > 1)
        {
            context.DrawGeometry(AreaBrush, null, ChartGeometry.Area(points, top + height));
        }

        if (ChartGeometry.IsNumber(Reference))
        {
            var y = ChartGeometry.Snap(ChartGeometry.Y(Reference, low, high, top, height), scale) + 0.5;
            context.DrawLine(ChartGeometry.Pen(ReferenceBrush, 1, dashed: true), new Point(0, y), new Point(width, y));
        }

        if (points.Count == 0)
        {
            return;
        }

        context.DrawGeometry(null, ChartGeometry.Pen(LineBrush, 1.5), ChartGeometry.Line(points));
        context.DrawEllipse(LineBrush, null, points[^1], DotRadius, DotRadius);
    }
}
