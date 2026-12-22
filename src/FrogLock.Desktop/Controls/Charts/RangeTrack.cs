using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FrogLock.Desktop.Controls.Charts;

public sealed class RangeTrack : Control
{
    internal const double DotRadius = 5;

    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<RangeTrack, double>(nameof(Value), double.NaN);

    public static readonly StyledProperty<double> ReferenceProperty =
        AvaloniaProperty.Register<RangeTrack, double>(nameof(Reference), double.NaN);

    public static readonly StyledProperty<double> BandLowProperty =
        AvaloniaProperty.Register<RangeTrack, double>(nameof(BandLow), double.NaN);

    public static readonly StyledProperty<double> BandHighProperty =
        AvaloniaProperty.Register<RangeTrack, double>(nameof(BandHigh), double.NaN);

    public static readonly StyledProperty<bool> ShowSegmentProperty =
        AvaloniaProperty.Register<RangeTrack, bool>(nameof(ShowSegment));

    public static readonly StyledProperty<IBrush?> TrackBrushProperty =
        AvaloniaProperty.Register<RangeTrack, IBrush?>(nameof(TrackBrush));

    public static readonly StyledProperty<IBrush?> BandBrushProperty =
        AvaloniaProperty.Register<RangeTrack, IBrush?>(nameof(BandBrush));

    public static readonly StyledProperty<IBrush?> TickBrushProperty =
        AvaloniaProperty.Register<RangeTrack, IBrush?>(nameof(TickBrush));

    public static readonly StyledProperty<IBrush?> ValueBrushProperty =
        AvaloniaProperty.Register<RangeTrack, IBrush?>(nameof(ValueBrush));

    static RangeTrack()
    {
        AffectsRender<RangeTrack>(ValueProperty, ReferenceProperty, BandLowProperty, BandHighProperty, ShowSegmentProperty, TrackBrushProperty,
            BandBrushProperty, TickBrushProperty, ValueBrushProperty);
    }

    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Reference
    {
        get => GetValue(ReferenceProperty);
        set => SetValue(ReferenceProperty, value);
    }

    public double BandLow
    {
        get => GetValue(BandLowProperty);
        set => SetValue(BandLowProperty, value);
    }

    public double BandHigh
    {
        get => GetValue(BandHighProperty);
        set => SetValue(BandHighProperty, value);
    }

    public bool ShowSegment
    {
        get => GetValue(ShowSegmentProperty);
        set => SetValue(ShowSegmentProperty, value);
    }

    public IBrush? TrackBrush
    {
        get => GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public IBrush? BandBrush
    {
        get => GetValue(BandBrushProperty);
        set => SetValue(BandBrushProperty, value);
    }

    public IBrush? TickBrush
    {
        get => GetValue(TickBrushProperty);
        set => SetValue(TickBrushProperty, value);
    }

    public IBrush? ValueBrush
    {
        get => GetValue(ValueBrushProperty);
        set => SetValue(ValueBrushProperty, value);
    }

    internal static double X(double position, double width) =>
        DotRadius + (Math.Clamp(position, 0, 100) / 100 * Math.Max(0, width - (2 * DotRadius)));

    internal static (double Left, double Right)? Band(double low, double high, double width) =>
        ChartGeometry.IsNumber(low) && ChartGeometry.IsNumber(high) ? (X(Math.Min(low, high), width), X(Math.Max(low, high), width)) : null;

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var scale = ChartGeometry.Scaling(this);
        var width = Bounds.Width;
        var middle = Math.Floor(Bounds.Height / 2);
        context.FillRectangle(TrackBrush ?? Brushes.Transparent, ChartGeometry.Snap(new Rect(DotRadius, middle - 1, Math.Max(0, width - (2 * DotRadius)), 2), scale));
        if (Band(BandLow, BandHigh, width) is var (left, right))
        {
            context.DrawRectangle(BandBrush, null, ChartGeometry.Snap(new Rect(left, middle - 3, Math.Max(0, right - left), 6), scale), 3, 3);
        }

        if (ChartGeometry.IsNumber(Reference))
        {
            var tick = X(Reference, width);
            if (ShowSegment && ChartGeometry.IsNumber(Value))
            {
                var value = X(Value, width);
                context.FillRectangle(ValueBrush ?? Brushes.Transparent,
                    ChartGeometry.Snap(new Rect(Math.Min(tick, value), middle - 1, Math.Abs(value - tick), 2), scale));
            }

            context.FillRectangle(TickBrush ?? Brushes.Transparent, ChartGeometry.Snap(new Rect(tick - 1, middle - 6, 2, 12), scale));
        }

        if (ChartGeometry.IsNumber(Value))
        {
            context.DrawEllipse(ValueBrush, null, new Point(X(Value, width), middle), DotRadius, DotRadius);
        }
    }
}
