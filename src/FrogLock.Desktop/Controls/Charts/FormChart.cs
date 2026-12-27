using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace FrogLock.Desktop.Controls.Charts;

public sealed class FormChart : Control
{
    internal const double Half = 0.5;

    internal const double DotRadius = 5;

    private const double LabelGap = 8;

    public static readonly StyledProperty<IReadOnlyList<double>?> ValuesProperty =
        AvaloniaProperty.Register<FormChart, IReadOnlyList<double>?>(nameof(Values));

    public static readonly StyledProperty<double> ReferenceProperty =
        AvaloniaProperty.Register<FormChart, double>(nameof(Reference), double.NaN);

    public static readonly StyledProperty<double> GutterProperty =
        AvaloniaProperty.Register<FormChart, double>(nameof(Gutter));

    public static readonly StyledProperty<IBrush?> LineBrushProperty =
        AvaloniaProperty.Register<FormChart, IBrush?>(nameof(LineBrush));

    public static readonly StyledProperty<IBrush?> AreaBrushProperty =
        AvaloniaProperty.Register<FormChart, IBrush?>(nameof(AreaBrush));

    public static readonly StyledProperty<IBrush?> ReferenceBrushProperty =
        AvaloniaProperty.Register<FormChart, IBrush?>(nameof(ReferenceBrush));

    public static readonly StyledProperty<IBrush?> GridBrushProperty =
        AvaloniaProperty.Register<FormChart, IBrush?>(nameof(GridBrush));

    public static readonly StyledProperty<IBrush?> BaselineBrushProperty =
        AvaloniaProperty.Register<FormChart, IBrush?>(nameof(BaselineBrush));

    public static readonly StyledProperty<IBrush?> LabelBrushProperty =
        AvaloniaProperty.Register<FormChart, IBrush?>(nameof(LabelBrush));

    static FormChart()
    {
        AffectsRender<FormChart>(ValuesProperty, ReferenceProperty, GutterProperty, LineBrushProperty, AreaBrushProperty, ReferenceBrushProperty,
            GridBrushProperty, BaselineBrushProperty, LabelBrushProperty, TextElement.FontSizeProperty, TextElement.FontFamilyProperty);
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

    public double Gutter
    {
        get => GetValue(GutterProperty);
        set => SetValue(GutterProperty, value);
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

    public IBrush? BaselineBrush
    {
        get => GetValue(BaselineBrushProperty);
        set => SetValue(BaselineBrushProperty, value);
    }

    public IBrush? LabelBrush
    {
        get => GetValue(LabelBrushProperty);
        set => SetValue(LabelBrushProperty, value);
    }

    internal static (double Low, double High) Range(IReadOnlyList<double>? values, double reference)
    {
        var numbers = (values ?? []).Append(reference).Where(ChartGeometry.IsNumber).ToList();
        var low = numbers.Count == 0 ? 0.4 : Math.Min(0.4, Math.Floor(Math.Round(numbers.Min() * 10, 6)) / 10);
        var high = numbers.Count == 0 ? 0.6 : Math.Max(0.6, Math.Ceiling(Math.Round(numbers.Max() * 10, 6)) / 10);
        return (Math.Max(0, low), Math.Min(1, high));
    }

    internal static IReadOnlyList<double> Ticks(double low, double high)
    {
        var step = high - low > 0.5001 ? 2 : 1;
        return Enumerable.Range(0, 11).Where(tenth => (tenth - 5) % step == 0).Select(tenth => tenth / 10d)
            .Where(tick => tick >= low - 0.0001 && tick <= high + 0.0001).ToList();
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var scale = ChartGeometry.Scaling(this);
        var left = Math.Min(Gutter, Bounds.Width);
        var right = Bounds.Width;
        var top = DotRadius + 2;
        var height = Math.Max(0, Bounds.Height - (2 * top));
        var (low, high) = Range(Values, Reference);
        double Level(double value) => ChartGeometry.Snap(ChartGeometry.Y(value, low, high, top, height), scale) + 0.5;

        var grid = ChartGeometry.Pen(GridBrush, 1, dashed: true);
        foreach (var tick in Ticks(low, high))
        {
            var y = Level(tick);
            context.DrawLine(tick == Half ? ChartGeometry.Pen(BaselineBrush, 1) : grid, new Point(left, y), new Point(right, y));
            if (left > 0)
            {
                var label = ChartGeometry.Text(this, tick.ToString("P0", CultureInfo.CurrentCulture), LabelBrush);
                context.DrawText(label, new Point(Math.Max(0, left - LabelGap - label.Width), y - (label.Height / 2)));
            }
        }

        var points = ChartGeometry.Curve(ChartGeometry.Series(Values ?? [], low, high, left, right - DotRadius, top, height));
        if (points.Count > 1)
        {
            context.DrawGeometry(AreaBrush, null, ChartGeometry.Area(points, Level(Half)));
        }

        if (ChartGeometry.IsNumber(Reference))
        {
            var y = Level(Reference);
            context.DrawLine(ChartGeometry.Pen(ReferenceBrush, 1.5, dashed: true), new Point(left, y), new Point(right, y));
        }

        if (points.Count > 0)
        {
            context.DrawGeometry(null, ChartGeometry.Pen(LineBrush, 2.5), ChartGeometry.Line(points));
            context.DrawEllipse(LineBrush, null, points[^1], DotRadius, DotRadius);
        }
    }
}
