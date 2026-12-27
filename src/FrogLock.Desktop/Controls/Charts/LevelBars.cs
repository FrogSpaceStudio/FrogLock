using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FrogLock.Desktop.Controls.Charts;

public sealed class LevelBars : Control
{
    private const int Steps = 5;

    public static readonly StyledProperty<int> LevelProperty = AvaloniaProperty.Register<LevelBars, int>(nameof(Level));

    public static readonly StyledProperty<double> GapProperty = AvaloniaProperty.Register<LevelBars, double>(nameof(Gap));

    public static readonly StyledProperty<IBrush?> OnBrushProperty = AvaloniaProperty.Register<LevelBars, IBrush?>(nameof(OnBrush));

    public static readonly StyledProperty<IBrush?> OffBrushProperty = AvaloniaProperty.Register<LevelBars, IBrush?>(nameof(OffBrush));

    static LevelBars() => AffectsRender<LevelBars>(LevelProperty, GapProperty, OnBrushProperty, OffBrushProperty);

    public int Level
    {
        get => GetValue(LevelProperty);
        set => SetValue(LevelProperty, value);
    }

    public double Gap
    {
        get => GetValue(GapProperty);
        set => SetValue(GapProperty, value);
    }

    public IBrush? OnBrush
    {
        get => GetValue(OnBrushProperty);
        set => SetValue(OnBrushProperty, value);
    }

    public IBrush? OffBrush
    {
        get => GetValue(OffBrushProperty);
        set => SetValue(OffBrushProperty, value);
    }

    internal static Rect Bar(int step, Size size, double gap, double scale)
    {
        var width = Math.Max(0, Math.Floor((size.Width - (gap * (Steps - 1))) / Steps * scale) / scale);
        var left = (size.Width - (width * Steps) - (gap * (Steps - 1))) / 2;
        var height = size.Height * (step + 1) / (Steps + 1);
        return ChartGeometry.Snap(new Rect(left, size.Height - height, width, height), scale).Translate(new Vector((step - 1) * (width + gap), 0));
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var scale = ChartGeometry.Scaling(this);
        var gap = ChartGeometry.Snap(Gap, scale);
        for (var step = 1; step <= Steps; step++)
        {
            context.FillRectangle((step <= Level ? OnBrush : OffBrush) ?? Brushes.Transparent, Bar(step, Bounds.Size, gap, scale));
        }
    }
}
