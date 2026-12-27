using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FrogLock.Desktop.Controls.Charts;

public sealed class DuelBars : Control
{
    private const double Mark = 4;

    private const double Gap = 2;

    public static readonly StyledProperty<int> KillsProperty = AvaloniaProperty.Register<DuelBars, int>(nameof(Kills));

    public static readonly StyledProperty<int> DeathsProperty = AvaloniaProperty.Register<DuelBars, int>(nameof(Deaths));

    public static readonly StyledProperty<IBrush?> KillBrushProperty = AvaloniaProperty.Register<DuelBars, IBrush?>(nameof(KillBrush));

    public static readonly StyledProperty<IBrush?> DeathBrushProperty = AvaloniaProperty.Register<DuelBars, IBrush?>(nameof(DeathBrush));

    public static readonly StyledProperty<IBrush?> BaselineBrushProperty = AvaloniaProperty.Register<DuelBars, IBrush?>(nameof(BaselineBrush));

    static DuelBars() => AffectsRender<DuelBars>(KillsProperty, DeathsProperty, KillBrushProperty, DeathBrushProperty, BaselineBrushProperty);

    public int Kills
    {
        get => GetValue(KillsProperty);
        set => SetValue(KillsProperty, value);
    }

    public int Deaths
    {
        get => GetValue(DeathsProperty);
        set => SetValue(DeathsProperty, value);
    }

    public IBrush? KillBrush
    {
        get => GetValue(KillBrushProperty);
        set => SetValue(KillBrushProperty, value);
    }

    public IBrush? DeathBrush
    {
        get => GetValue(DeathBrushProperty);
        set => SetValue(DeathBrushProperty, value);
    }

    public IBrush? BaselineBrush
    {
        get => GetValue(BaselineBrushProperty);
        set => SetValue(BaselineBrushProperty, value);
    }

    internal static double MarkWidth(int count, double width) => count <= 0 ? Mark : Math.Clamp((width - (Gap * (count - 1))) / count, 1, Mark);

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var scale = ChartGeometry.Scaling(this);
        var middle = Math.Floor(Bounds.Height / 2);
        context.FillRectangle(BaselineBrush ?? Brushes.Transparent, ChartGeometry.Snap(new Rect(0, middle, Bounds.Width, 1), scale));
        var mark = MarkWidth(Math.Max(Kills, Deaths), Bounds.Width);
        foreach (var (count, brush, top, height) in new[] { (Kills, KillBrush, 0.0, middle - 2), (Deaths, DeathBrush, middle + 3, Bounds.Height - middle - 3) })
        {
            for (var i = 0; i < count; i++)
            {
                context.FillRectangle(brush ?? Brushes.Transparent, ChartGeometry.Snap(new Rect(i * (mark + Gap), top, mark, Math.Max(0, height)), scale));
            }
        }
    }
}
