using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FrogLock.Desktop.Controls.Charts;

public sealed class RankHistogram : Control
{
    internal const double Gap = 3;

    public static readonly StyledProperty<IReadOnlyList<double>?> SharesProperty =
        AvaloniaProperty.Register<RankHistogram, IReadOnlyList<double>?>(nameof(Shares));

    public static readonly StyledProperty<int> HighlightProperty =
        AvaloniaProperty.Register<RankHistogram, int>(nameof(Highlight), -1);

    public static readonly StyledProperty<IBrush?> BarBrushProperty =
        AvaloniaProperty.Register<RankHistogram, IBrush?>(nameof(BarBrush));

    public static readonly StyledProperty<IBrush?> HighlightBrushProperty =
        AvaloniaProperty.Register<RankHistogram, IBrush?>(nameof(HighlightBrush));

    static RankHistogram()
    {
        AffectsRender<RankHistogram>(SharesProperty, HighlightProperty, BarBrushProperty, HighlightBrushProperty);
    }

    public IReadOnlyList<double>? Shares
    {
        get => GetValue(SharesProperty);
        set => SetValue(SharesProperty, value);
    }

    public int Highlight
    {
        get => GetValue(HighlightProperty);
        set => SetValue(HighlightProperty, value);
    }

    public IBrush? BarBrush
    {
        get => GetValue(BarBrushProperty);
        set => SetValue(BarBrushProperty, value);
    }

    public IBrush? HighlightBrush
    {
        get => GetValue(HighlightBrushProperty);
        set => SetValue(HighlightBrushProperty, value);
    }

    internal static Rect?[] Rectangles(IReadOnlyList<double> shares, Size size)
    {
        var result = new Rect?[shares.Count];
        var largest = shares.Where(ChartGeometry.IsNumber).DefaultIfEmpty(0).Max();
        if (shares.Count == 0 || largest <= 0 || size.Width <= 0)
        {
            return result;
        }

        var width = Math.Max(1, (size.Width - (Gap * (shares.Count - 1))) / shares.Count);
        for (var i = 0; i < shares.Count; i++)
        {
            if (!ChartGeometry.IsNumber(shares[i]) || shares[i] <= 0)
            {
                continue;
            }

            var height = Math.Max(1, shares[i] / largest * size.Height);
            result[i] = new Rect(i * (width + Gap), size.Height - height, width, height);
        }

        return result;
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var scale = ChartGeometry.Scaling(this);
        var rectangles = Rectangles(Shares ?? [], Bounds.Size);
        for (var i = 0; i < rectangles.Length; i++)
        {
            if (rectangles[i] is { } rect)
            {
                context.FillRectangle((i == Highlight ? HighlightBrush : BarBrush) ?? Brushes.Transparent, ChartGeometry.Snap(rect, scale), 2);
            }
        }
    }
}
