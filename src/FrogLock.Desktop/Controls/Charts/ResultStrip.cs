using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FrogLock.Desktop.Controls.Charts;

public sealed class ResultStrip : Control
{
    internal const double DefaultGap = 2;

    public static readonly StyledProperty<IReadOnlyList<bool>?> ResultsProperty =
        AvaloniaProperty.Register<ResultStrip, IReadOnlyList<bool>?>(nameof(Results));

    public static readonly StyledProperty<double> GapProperty =
        AvaloniaProperty.Register<ResultStrip, double>(nameof(Gap), DefaultGap);

    public static readonly StyledProperty<IBrush?> WinBrushProperty =
        AvaloniaProperty.Register<ResultStrip, IBrush?>(nameof(WinBrush));

    public static readonly StyledProperty<IBrush?> LossBrushProperty =
        AvaloniaProperty.Register<ResultStrip, IBrush?>(nameof(LossBrush));

    public static readonly StyledProperty<IBrush?> BaselineBrushProperty =
        AvaloniaProperty.Register<ResultStrip, IBrush?>(nameof(BaselineBrush));

    static ResultStrip()
    {
        AffectsRender<ResultStrip>(ResultsProperty, GapProperty, WinBrushProperty, LossBrushProperty, BaselineBrushProperty);
    }

    public IReadOnlyList<bool>? Results
    {
        get => GetValue(ResultsProperty);
        set => SetValue(ResultsProperty, value);
    }

    public double Gap
    {
        get => GetValue(GapProperty);
        set => SetValue(GapProperty, value);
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

    internal static Rect Baseline(Size size, double scale) =>
        ChartGeometry.Snap(new Rect(0, Math.Floor(size.Height / 2), size.Width, 1), scale);

    internal static Rect[] Blocks(IReadOnlyList<bool> results, Size size, double gap, double scale)
    {
        if (results.Count == 0 || size.Width <= 0)
        {
            return [];
        }

        var baseline = Baseline(size, scale);
        var slot = Math.Max(1, (size.Width - (gap * (results.Count - 1))) / results.Count);
        var blocks = new Rect[results.Count];
        for (var i = 0; i < results.Count; i++)
        {
            var left = i * (slot + gap);
            var rect = results[i]
                ? new Rect(left, 0, slot, Math.Max(0, baseline.Top - 1))
                : new Rect(left, baseline.Bottom + 1, slot, Math.Max(0, size.Height - baseline.Bottom - 1));
            blocks[i] = ChartGeometry.Snap(rect, scale);
        }

        return blocks;
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var scale = ChartGeometry.Scaling(this);
        context.FillRectangle(BaselineBrush ?? Brushes.Transparent, Baseline(Bounds.Size, scale));
        var results = Results ?? [];
        var blocks = Blocks(results, Bounds.Size, Gap, scale);
        for (var i = 0; i < blocks.Length; i++)
        {
            context.FillRectangle((results[i] ? WinBrush : LossBrush) ?? Brushes.Transparent, blocks[i], 1);
        }
    }
}
