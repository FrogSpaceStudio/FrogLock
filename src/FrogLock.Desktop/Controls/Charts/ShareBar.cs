using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FrogLock.Desktop.Controls.Charts;

public sealed class ShareBar : Control
{
    private const double Least = 6;

    public static readonly StyledProperty<IReadOnlyList<double>?> ValuesProperty =
        AvaloniaProperty.Register<ShareBar, IReadOnlyList<double>?>(nameof(Values));

    public static readonly StyledProperty<double> GapProperty = AvaloniaProperty.Register<ShareBar, double>(nameof(Gap));

    public static readonly StyledProperty<IBrush?> FirstBrushProperty = AvaloniaProperty.Register<ShareBar, IBrush?>(nameof(FirstBrush));

    public static readonly StyledProperty<IBrush?> SecondBrushProperty = AvaloniaProperty.Register<ShareBar, IBrush?>(nameof(SecondBrush));

    public static readonly StyledProperty<IBrush?> ThirdBrushProperty = AvaloniaProperty.Register<ShareBar, IBrush?>(nameof(ThirdBrush));

    public static readonly StyledProperty<IBrush?> FourthBrushProperty = AvaloniaProperty.Register<ShareBar, IBrush?>(nameof(FourthBrush));

    public static readonly StyledProperty<IBrush?> TrackBrushProperty = AvaloniaProperty.Register<ShareBar, IBrush?>(nameof(TrackBrush));

    static ShareBar() => AffectsRender<ShareBar>(ValuesProperty, GapProperty, FirstBrushProperty, SecondBrushProperty, ThirdBrushProperty,
        FourthBrushProperty, TrackBrushProperty);

    public IReadOnlyList<double>? Values
    {
        get => GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public double Gap
    {
        get => GetValue(GapProperty);
        set => SetValue(GapProperty, value);
    }

    public IBrush? FirstBrush
    {
        get => GetValue(FirstBrushProperty);
        set => SetValue(FirstBrushProperty, value);
    }

    public IBrush? SecondBrush
    {
        get => GetValue(SecondBrushProperty);
        set => SetValue(SecondBrushProperty, value);
    }

    public IBrush? ThirdBrush
    {
        get => GetValue(ThirdBrushProperty);
        set => SetValue(ThirdBrushProperty, value);
    }

    public IBrush? FourthBrush
    {
        get => GetValue(FourthBrushProperty);
        set => SetValue(FourthBrushProperty, value);
    }

    public IBrush? TrackBrush
    {
        get => GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    internal static IReadOnlyList<(int Index, double X, double Width)> Segments(IReadOnlyList<double> values, double width, double gap, double least)
    {
        var shown = Enumerable.Range(0, values.Count).Where(index => ChartGeometry.IsNumber(values[index]) && values[index] > 0).ToList();
        if (shown.Count == 0 || !ChartGeometry.IsNumber(width) || width <= 0)
        {
            return [];
        }

        gap = Math.Min(gap, width / ((2 * shown.Count) - 1));
        var room = width - (gap * (shown.Count - 1));
        least = Math.Min(least, room / shown.Count);

        var widths = new double[values.Count];
        var total = shown.Sum(index => values[index]);
        foreach (var index in shown.OrderBy(index => values[index]))
        {
            widths[index] = Math.Max(least, values[index] / total * room);
            room -= widths[index];
            total -= values[index];
        }

        var segments = new List<(int, double, double)>(shown.Count);
        var x = 0.0;
        foreach (var index in shown)
        {
            segments.Add((index, x, widths[index]));
            x += widths[index] + gap;
        }

        return segments;
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var scale = ChartGeometry.Scaling(this);
        IBrush?[] brushes = [FirstBrush, SecondBrush, ThirdBrush, FourthBrush];
        using var ends = context.PushClip(new RoundedRect(new Rect(Bounds.Size), Bounds.Height / 2));
        context.FillRectangle(TrackBrush ?? Brushes.Transparent, new Rect(Bounds.Size));
        foreach (var (index, x, width) in Segments([.. (Values ?? []).Take(brushes.Length)], Bounds.Width, ChartGeometry.Snap(Gap, scale), Least))
        {
            context.FillRectangle(brushes[index] ?? Brushes.Transparent, ChartGeometry.Snap(new Rect(x, 0, width, Bounds.Height), scale));
        }
    }
}
