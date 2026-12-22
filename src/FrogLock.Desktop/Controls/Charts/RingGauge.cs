using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FrogLock.Desktop.Controls.Charts;

public sealed class RingGauge : Control
{
    public static readonly StyledProperty<double> FractionProperty =
        AvaloniaProperty.Register<RingGauge, double>(nameof(Fraction));

    public static readonly StyledProperty<double> ThicknessProperty =
        AvaloniaProperty.Register<RingGauge, double>(nameof(Thickness), 6);

    public static readonly StyledProperty<IBrush?> TrackBrushProperty =
        AvaloniaProperty.Register<RingGauge, IBrush?>(nameof(TrackBrush));

    public static readonly StyledProperty<IBrush?> FillBrushProperty =
        AvaloniaProperty.Register<RingGauge, IBrush?>(nameof(FillBrush));

    static RingGauge()
    {
        AffectsRender<RingGauge>(FractionProperty, ThicknessProperty, TrackBrushProperty, FillBrushProperty);
    }

    public double Fraction
    {
        get => GetValue(FractionProperty);
        set => SetValue(FractionProperty, value);
    }

    public double Thickness
    {
        get => GetValue(ThicknessProperty);
        set => SetValue(ThicknessProperty, value);
    }

    public IBrush? TrackBrush
    {
        get => GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public IBrush? FillBrush
    {
        get => GetValue(FillBrushProperty);
        set => SetValue(FillBrushProperty, value);
    }

    internal static double Clamp(double fraction) => ChartGeometry.IsNumber(fraction) ? Math.Clamp(fraction, 0, 1) : 0;

    internal static Point PointAt(Point center, double radius, double fraction)
    {
        var angle = (fraction * 2 * Math.PI) - (Math.PI / 2);
        return new Point(center.X + (radius * Math.Cos(angle)), center.Y + (radius * Math.Sin(angle)));
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var thickness = Math.Max(1, Thickness);
        var radius = (Math.Min(Bounds.Width, Bounds.Height) - thickness) / 2;
        if (radius <= 0)
        {
            return;
        }

        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        context.DrawEllipse(null, ChartGeometry.Pen(TrackBrush, thickness), center, radius, radius);
        var fraction = Clamp(Fraction);
        if (fraction <= 0)
        {
            return;
        }

        var fill = new Pen(FillBrush, thickness, null, PenLineCap.Round);
        if (fraction >= 1)
        {
            context.DrawEllipse(null, fill, center, radius, radius);
            return;
        }

        var geometry = new StreamGeometry();
        using (var arc = geometry.Open())
        {
            arc.BeginFigure(PointAt(center, radius, 0), isFilled: false);
            arc.ArcTo(PointAt(center, radius, fraction), new Size(radius, radius), 0, fraction > 0.5, SweepDirection.Clockwise);
            arc.EndFigure(isClosed: false);
        }

        context.DrawGeometry(null, fill, geometry);
    }
}
