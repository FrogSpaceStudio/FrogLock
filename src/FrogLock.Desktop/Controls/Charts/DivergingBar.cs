using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FrogLock.Desktop.Controls.Charts;

public sealed class DivergingBar : Control
{
    internal const double BarHeight = 6;

    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<DivergingBar, double>(nameof(Value), double.NaN);

    public static readonly StyledProperty<bool> DimmedProperty =
        AvaloniaProperty.Register<DivergingBar, bool>(nameof(Dimmed));

    public static readonly StyledProperty<double> DimmedOpacityProperty =
        AvaloniaProperty.Register<DivergingBar, double>(nameof(DimmedOpacity), 0.4);

    public static readonly StyledProperty<IBrush?> AboveBrushProperty =
        AvaloniaProperty.Register<DivergingBar, IBrush?>(nameof(AboveBrush));

    public static readonly StyledProperty<IBrush?> BelowBrushProperty =
        AvaloniaProperty.Register<DivergingBar, IBrush?>(nameof(BelowBrush));

    public static readonly StyledProperty<IBrush?> TrackBrushProperty =
        AvaloniaProperty.Register<DivergingBar, IBrush?>(nameof(TrackBrush));

    public static readonly StyledProperty<IBrush?> CenterBrushProperty =
        AvaloniaProperty.Register<DivergingBar, IBrush?>(nameof(CenterBrush));

    static DivergingBar()
    {
        AffectsRender<DivergingBar>(ValueProperty, DimmedProperty, DimmedOpacityProperty, AboveBrushProperty, BelowBrushProperty, TrackBrushProperty,
            CenterBrushProperty);
    }

    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public bool Dimmed
    {
        get => GetValue(DimmedProperty);
        set => SetValue(DimmedProperty, value);
    }

    public double DimmedOpacity
    {
        get => GetValue(DimmedOpacityProperty);
        set => SetValue(DimmedOpacityProperty, value);
    }

    public IBrush? AboveBrush
    {
        get => GetValue(AboveBrushProperty);
        set => SetValue(AboveBrushProperty, value);
    }

    public IBrush? BelowBrush
    {
        get => GetValue(BelowBrushProperty);
        set => SetValue(BelowBrushProperty, value);
    }

    public IBrush? TrackBrush
    {
        get => GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public IBrush? CenterBrush
    {
        get => GetValue(CenterBrushProperty);
        set => SetValue(CenterBrushProperty, value);
    }

    internal static (double Left, double Width, bool Above)? Bar(double value, double width)
    {
        if (!ChartGeometry.IsNumber(value))
        {
            return null;
        }

        var half = width / 2;
        var extent = (Math.Clamp(value, 0, 1) - 0.5) / 0.5 * half;
        return extent >= 0 ? (half, extent, true) : (half + extent, -extent, false);
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var scale = ChartGeometry.Scaling(this);
        var width = Bounds.Width;
        var top = Math.Floor((Bounds.Height - BarHeight) / 2);
        using (context.PushOpacity(Dimmed ? DimmedOpacity : 1))
        {
            context.DrawRectangle(TrackBrush, null, ChartGeometry.Snap(new Rect(0, top, width, BarHeight), scale), BarHeight / 2, BarHeight / 2);
            if (Bar(Value, width) is var (left, extent, above) && extent > 0)
            {
                context.FillRectangle((above ? AboveBrush : BelowBrush) ?? Brushes.Transparent, ChartGeometry.Snap(new Rect(left, top, extent, BarHeight), scale));
            }

            context.FillRectangle(CenterBrush ?? Brushes.Transparent, ChartGeometry.Snap(new Rect(Math.Floor(width / 2), 0, 1, Bounds.Height), scale));
        }
    }
}
