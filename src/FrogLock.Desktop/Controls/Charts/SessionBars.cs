using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FrogLock.Desktop.Controls.Charts;

public sealed record SessionBar(double WinRate, int Matches);

public sealed class SessionBars : Control
{
    internal const double BarShare = 0.6;

    public static readonly StyledProperty<IReadOnlyList<SessionBar>?> BarsProperty =
        AvaloniaProperty.Register<SessionBars, IReadOnlyList<SessionBar>?>(nameof(Bars));

    public static readonly StyledProperty<int> MinimumMatchesProperty =
        AvaloniaProperty.Register<SessionBars, int>(nameof(MinimumMatches), 10);

    public static readonly StyledProperty<double> DimmedOpacityProperty =
        AvaloniaProperty.Register<SessionBars, double>(nameof(DimmedOpacity), 0.4);

    public static readonly StyledProperty<IBrush?> WinBrushProperty =
        AvaloniaProperty.Register<SessionBars, IBrush?>(nameof(WinBrush));

    public static readonly StyledProperty<IBrush?> LossBrushProperty =
        AvaloniaProperty.Register<SessionBars, IBrush?>(nameof(LossBrush));

    public static readonly StyledProperty<IBrush?> BaselineBrushProperty =
        AvaloniaProperty.Register<SessionBars, IBrush?>(nameof(BaselineBrush));

    static SessionBars()
    {
        AffectsRender<SessionBars>(BarsProperty, MinimumMatchesProperty, DimmedOpacityProperty, WinBrushProperty, LossBrushProperty, BaselineBrushProperty);
    }

    public IReadOnlyList<SessionBar>? Bars
    {
        get => GetValue(BarsProperty);
        set => SetValue(BarsProperty, value);
    }

    public int MinimumMatches
    {
        get => GetValue(MinimumMatchesProperty);
        set => SetValue(MinimumMatchesProperty, value);
    }

    public double DimmedOpacity
    {
        get => GetValue(DimmedOpacityProperty);
        set => SetValue(DimmedOpacityProperty, value);
    }

    public IBrush? WinBrush
    {
        get => GetValue(WinBrushProperty);
        set => SetValue(WinBrushProperty, value);
    }

    public IBrush? LossBrush
    {
        get => GetValue(LossBrushProperty);
        set => SetValue(LossBrushProperty, value);
    }

    public IBrush? BaselineBrush
    {
        get => GetValue(BaselineBrushProperty);
        set => SetValue(BaselineBrushProperty, value);
    }

    internal static Rect?[] Rectangles(IReadOnlyList<SessionBar> bars, Size size)
    {
        var result = new Rect?[bars.Count];
        if (bars.Count == 0 || size.Width <= 0)
        {
            return result;
        }

        var column = size.Width / bars.Count;
        var baseline = Math.Floor(size.Height / 2);
        var reach = Math.Max(0, baseline - 1);
        for (var i = 0; i < bars.Count; i++)
        {
            var bar = bars[i];
            if (bar.Matches <= 0 || !ChartGeometry.IsNumber(bar.WinRate))
            {
                continue;
            }

            var rate = Math.Clamp(bar.WinRate, 0, 1);
            var height = Math.Max(2, Math.Abs(rate - 0.5) / 0.5 * reach);
            var width = column * BarShare;
            var left = (i * column) + ((column - width) / 2);
            result[i] = rate >= 0.5 ? new Rect(left, baseline - height, width, height) : new Rect(left, baseline + 1, width, height);
        }

        return result;
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var scale = ChartGeometry.Scaling(this);
        var bars = Bars ?? [];
        var rectangles = Rectangles(bars, Bounds.Size);
        for (var i = 0; i < bars.Count; i++)
        {
            if (rectangles[i] is not { } rect)
            {
                continue;
            }

            using (context.PushOpacity(bars[i].Matches < MinimumMatches ? DimmedOpacity : 1))
            {
                var brush = (bars[i].WinRate >= 0.5 ? WinBrush : LossBrush) ?? Brushes.Transparent;
                context.FillRectangle(brush, ChartGeometry.Snap(rect, scale), 2);
            }
        }

        context.FillRectangle(BaselineBrush ?? Brushes.Transparent, ChartGeometry.Snap(new Rect(0, Math.Floor(Bounds.Height / 2), Bounds.Width, 1), scale));
    }
}
