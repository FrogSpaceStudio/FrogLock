using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FrogLock.Desktop.Controls.Charts;

public sealed class RangeTrack : Control
{
    internal const double DotRadius = 7;

    private const double Ring = 2;

    private const double TrackHeight = 6;
    private const double TickHeight = 12;

    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<RangeTrack, double>(nameof(Value), double.NaN);

    public static readonly StyledProperty<double> ReferenceProperty =
        AvaloniaProperty.Register<RangeTrack, double>(nameof(Reference), double.NaN);

    public static readonly StyledProperty<double> CenterProperty =
        AvaloniaProperty.Register<RangeTrack, double>(nameof(Center), double.NaN);

    public static readonly StyledProperty<double> BandLowProperty =
        AvaloniaProperty.Register<RangeTrack, double>(nameof(BandLow), double.NaN);

    public static readonly StyledProperty<double> BandHighProperty =
        AvaloniaProperty.Register<RangeTrack, double>(nameof(BandHigh), double.NaN);

    public static readonly StyledProperty<IBrush?> TrackBrushProperty =
        AvaloniaProperty.Register<RangeTrack, IBrush?>(nameof(TrackBrush));

    public static readonly StyledProperty<IBrush?> BandBrushProperty =
        AvaloniaProperty.Register<RangeTrack, IBrush?>(nameof(BandBrush));

    public static readonly StyledProperty<IBrush?> TickBrushProperty =
        AvaloniaProperty.Register<RangeTrack, IBrush?>(nameof(TickBrush));

    public static readonly StyledProperty<IBrush?> CenterBrushProperty =
        AvaloniaProperty.Register<RangeTrack, IBrush?>(nameof(CenterBrush));

    public static readonly StyledProperty<IBrush?> ValueBrushProperty =
        AvaloniaProperty.Register<RangeTrack, IBrush?>(nameof(ValueBrush));

    public static readonly StyledProperty<IBrush?> RingBrushProperty =
        AvaloniaProperty.Register<RangeTrack, IBrush?>(nameof(RingBrush));

    static RangeTrack()
    {
        AffectsRender<RangeTrack>(ValueProperty, ReferenceProperty, CenterProperty, BandLowProperty, BandHighProperty, TrackBrushProperty,
            BandBrushProperty, TickBrushProperty, CenterBrushProperty, ValueBrushProperty, RingBrushProperty);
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

    public double Center
    {
        get => GetValue(CenterProperty);
        set => SetValue(CenterProperty, value);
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

    public IBrush? CenterBrush
    {
        get => GetValue(CenterBrushProperty);
        set => SetValue(CenterBrushProperty, value);
    }

    public IBrush? ValueBrush
    {
        get => GetValue(ValueBrushProperty);
        set => SetValue(ValueBrushProperty, value);
    }

    public IBrush? RingBrush
    {
        get => GetValue(RingBrushProperty);
        set => SetValue(RingBrushProperty, value);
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
        var top = middle - (TrackHeight / 2);
        context.DrawRectangle(TrackBrush, null, ChartGeometry.Snap(new Rect(0, top, width, TrackHeight), scale), TrackHeight / 2, TrackHeight / 2);
        if (Band(BandLow, BandHigh, width) is var (left, right))
        {
            context.DrawRectangle(BandBrush, null, ChartGeometry.Snap(new Rect(left, top, Math.Max(0, right - left), TrackHeight), scale), TrackHeight / 2, TrackHeight / 2);
        }

        if (ChartGeometry.IsNumber(Center))
        {
            context.FillRectangle(CenterBrush ?? Brushes.Transparent, ChartGeometry.Snap(new Rect(X(Center, width) - 0.5, middle - (TickHeight / 2), 1, TickHeight), scale));
        }

        if (ChartGeometry.IsNumber(Reference))
        {
            context.FillRectangle(TickBrush ?? Brushes.Transparent, ChartGeometry.Snap(new Rect(X(Reference, width) - 1, middle - (TickHeight / 2), 2, TickHeight), scale));
        }

        if (ChartGeometry.IsNumber(Value))
        {
            var dot = new Point(X(Value, width), middle);
            context.DrawEllipse(RingBrush, null, dot, DotRadius + Ring, DotRadius + Ring);
            context.DrawEllipse(ValueBrush, null, dot, DotRadius, DotRadius);
        }
    }
}
