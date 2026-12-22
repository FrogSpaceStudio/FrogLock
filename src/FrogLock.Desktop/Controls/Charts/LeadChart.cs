using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FrogLock.Desktop.Controls.Charts;

public sealed record LeadPoint(double Seconds, double Lead);

public sealed record ChartSpan(double From, double To);

public sealed record ChartMark(double Seconds, bool Ours);

public sealed class LeadChart : Control
{
    internal const double LaneHeight = 10;

    internal const double LaneSpacing = 8;

    internal const double MarkRadius = 4;

    internal const double ScaleStep = 10_000;

    public static readonly StyledProperty<IReadOnlyList<LeadPoint>?> PointsProperty =
        AvaloniaProperty.Register<LeadChart, IReadOnlyList<LeadPoint>?>(nameof(Points));

    public static readonly StyledProperty<double> DurationProperty =
        AvaloniaProperty.Register<LeadChart, double>(nameof(Duration));

    public static readonly StyledProperty<double> ScaleProperty =
        AvaloniaProperty.Register<LeadChart, double>(nameof(Scale), double.NaN);

    public static readonly StyledProperty<IReadOnlyList<ChartSpan>?> DeadSpansProperty =
        AvaloniaProperty.Register<LeadChart, IReadOnlyList<ChartSpan>?>(nameof(DeadSpans));

    public static readonly StyledProperty<IReadOnlyList<double>?> KillsProperty =
        AvaloniaProperty.Register<LeadChart, IReadOnlyList<double>?>(nameof(Kills));

    public static readonly StyledProperty<IReadOnlyList<double>?> DeathsProperty =
        AvaloniaProperty.Register<LeadChart, IReadOnlyList<double>?>(nameof(Deaths));

    public static readonly StyledProperty<IReadOnlyList<ChartMark>?> ObjectivesProperty =
        AvaloniaProperty.Register<LeadChart, IReadOnlyList<ChartMark>?>(nameof(Objectives));

    public static readonly StyledProperty<IBrush?> LineBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(LineBrush));

    public static readonly StyledProperty<IBrush?> AheadBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(AheadBrush));

    public static readonly StyledProperty<IBrush?> BehindBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(BehindBrush));

    public static readonly StyledProperty<IBrush?> DeadBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(DeadBrush));

    public static readonly StyledProperty<IBrush?> KillBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(KillBrush));

    public static readonly StyledProperty<IBrush?> DeathBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(DeathBrush));

    public static readonly StyledProperty<IBrush?> OursBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(OursBrush));

    public static readonly StyledProperty<IBrush?> TheirsBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(TheirsBrush));

    public static readonly StyledProperty<IBrush?> GridBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(GridBrush));

    public static readonly StyledProperty<IBrush?> BaselineBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(BaselineBrush));

    public static readonly StyledProperty<IBrush?> MarkFillBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(MarkFillBrush));

    static LeadChart()
    {
        AffectsRender<LeadChart>(PointsProperty, DurationProperty, ScaleProperty, DeadSpansProperty, KillsProperty, DeathsProperty, ObjectivesProperty,
            LineBrushProperty, AheadBrushProperty, BehindBrushProperty, DeadBrushProperty, KillBrushProperty, DeathBrushProperty, OursBrushProperty,
            TheirsBrushProperty, GridBrushProperty, BaselineBrushProperty, MarkFillBrushProperty);
    }

    public IReadOnlyList<LeadPoint>? Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public double Duration
    {
        get => GetValue(DurationProperty);
        set => SetValue(DurationProperty, value);
    }

    public double Scale
    {
        get => GetValue(ScaleProperty);
        set => SetValue(ScaleProperty, value);
    }

    public IReadOnlyList<ChartSpan>? DeadSpans
    {
        get => GetValue(DeadSpansProperty);
        set => SetValue(DeadSpansProperty, value);
    }

    public IReadOnlyList<double>? Kills
    {
        get => GetValue(KillsProperty);
        set => SetValue(KillsProperty, value);
    }

    public IReadOnlyList<double>? Deaths
    {
        get => GetValue(DeathsProperty);
        set => SetValue(DeathsProperty, value);
    }

    public IReadOnlyList<ChartMark>? Objectives
    {
        get => GetValue(ObjectivesProperty);
        set => SetValue(ObjectivesProperty, value);
    }

    public IBrush? LineBrush
    {
        get => GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
    }

    public IBrush? AheadBrush
    {
        get => GetValue(AheadBrushProperty);
        set => SetValue(AheadBrushProperty, value);
    }

    public IBrush? BehindBrush
    {
        get => GetValue(BehindBrushProperty);
        set => SetValue(BehindBrushProperty, value);
    }

    public IBrush? DeadBrush
    {
        get => GetValue(DeadBrushProperty);
        set => SetValue(DeadBrushProperty, value);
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

    public IBrush? OursBrush
    {
        get => GetValue(OursBrushProperty);
        set => SetValue(OursBrushProperty, value);
    }

    public IBrush? TheirsBrush
    {
        get => GetValue(TheirsBrushProperty);
        set => SetValue(TheirsBrushProperty, value);
    }

    public IBrush? GridBrush
    {
        get => GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    public IBrush? BaselineBrush
    {
        get => GetValue(BaselineBrushProperty);
        set => SetValue(BaselineBrushProperty, value);
    }

    public IBrush? MarkFillBrush
    {
        get => GetValue(MarkFillBrushProperty);
        set => SetValue(MarkFillBrushProperty, value);
    }

    internal static double ResolveScale(IReadOnlyList<LeadPoint>? points, double scale)
    {
        if (ChartGeometry.IsNumber(scale) && scale > 0)
        {
            return scale;
        }

        var largest = (points ?? []).Select(point => Math.Abs(point.Lead)).Where(ChartGeometry.IsNumber).DefaultIfEmpty(0).Max();
        return Math.Max(ScaleStep, Math.Ceiling(largest / ScaleStep) * ScaleStep);
    }

    internal static double LeadAt(IReadOnlyList<LeadPoint> points, double seconds)
    {
        if (points.Count == 0)
        {
            return 0;
        }

        if (seconds <= points[0].Seconds)
        {
            return points[0].Lead;
        }

        for (var i = 1; i < points.Count; i++)
        {
            if (seconds <= points[i].Seconds)
            {
                var (from, to) = (points[i - 1], points[i]);
                return to.Seconds <= from.Seconds ? to.Lead : from.Lead + ((to.Lead - from.Lead) * (seconds - from.Seconds) / (to.Seconds - from.Seconds));
            }
        }

        return points[^1].Lead;
    }

    internal static List<Point> WithCrossings(IReadOnlyList<Point> points, double baseline)
    {
        var result = new List<Point>(points.Count * 2);
        for (var i = 0; i < points.Count; i++)
        {
            if (i > 0)
            {
                var (a, b) = (points[i - 1], points[i]);
                if ((a.Y - baseline) * (b.Y - baseline) < 0)
                {
                    var t = (baseline - a.Y) / (b.Y - a.Y);
                    result.Add(new Point(a.X + ((b.X - a.X) * t), baseline));
                }
            }

            result.Add(points[i]);
        }

        return result;
    }

    internal static IReadOnlyList<Point> Side(IReadOnlyList<Point> crossed, double baseline, bool above) =>
        crossed.Select(point => new Point(point.X, above ? Math.Min(point.Y, baseline) : Math.Max(point.Y, baseline))).ToList();

    internal static Point ToPoint(double seconds, double lead, double duration, double scale, Rect plot) =>
        new(plot.Left + (duration <= 0 ? 0 : Math.Clamp(seconds / duration, 0, 1) * plot.Width),
            plot.Top + (plot.Height / 2) - (Math.Clamp(lead / scale, -1, 1) * (plot.Height / 2)));

    internal static Rect Plot(Size size) =>
        new(MarkRadius, LaneHeight + LaneSpacing + MarkRadius, Math.Max(0, size.Width - (2 * MarkRadius)),
            Math.Max(0, size.Height - LaneHeight - LaneSpacing - (2 * MarkRadius)));

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var renderScale = ChartGeometry.Scaling(this);
        var plot = Plot(Bounds.Size);
        var duration = Duration > 0 ? Duration : (Points is [.., var last] ? last.Seconds : 0);
        var scale = ResolveScale(Points, Scale);

        foreach (var span in DeadSpans ?? [])
        {
            var from = ToPoint(span.From, 0, duration, scale, plot).X;
            var to = ToPoint(span.To, 0, duration, scale, plot).X;
            context.FillRectangle(DeadBrush ?? Brushes.Transparent, ChartGeometry.Snap(new Rect(from, plot.Top, Math.Max(1, to - from), plot.Height), renderScale));
        }

        var grid = ChartGeometry.Pen(GridBrush, 1, dashed: true);
        foreach (var y in new[] { plot.Top, plot.Bottom })
        {
            var snapped = ChartGeometry.Snap(y, renderScale) + 0.5;
            context.DrawLine(grid, new Point(plot.Left, snapped), new Point(plot.Right, snapped));
        }

        var baseline = plot.Top + (plot.Height / 2);
        var points = (Points ?? []).Select(point => ToPoint(point.Seconds, point.Lead, duration, scale, plot)).ToList();
        if (points.Count > 1)
        {
            var crossed = WithCrossings(points, baseline);
            context.DrawGeometry(AheadBrush, null, ChartGeometry.Area(Side(crossed, baseline, above: true), baseline));
            context.DrawGeometry(BehindBrush, null, ChartGeometry.Area(Side(crossed, baseline, above: false), baseline));
        }

        var snappedBaseline = ChartGeometry.Snap(baseline, renderScale) + 0.5;
        context.DrawLine(ChartGeometry.Pen(BaselineBrush, 1), new Point(plot.Left, snappedBaseline), new Point(plot.Right, snappedBaseline));
        if (points.Count > 1)
        {
            context.DrawGeometry(null, ChartGeometry.Pen(LineBrush, 2), ChartGeometry.Line(points));
        }

        var leads = Points ?? [];
        DrawRings(context, Kills, KillBrush, leads, duration, scale, plot);
        DrawRings(context, Deaths, DeathBrush, leads, duration, scale, plot);

        foreach (var mark in Objectives ?? [])
        {
            var x = ToPoint(mark.Seconds, 0, duration, scale, plot).X;
            var square = ChartGeometry.Snap(new Rect(x - (LaneHeight / 2), 0, LaneHeight, LaneHeight), renderScale);
            context.FillRectangle((mark.Ours ? OursBrush : TheirsBrush) ?? Brushes.Transparent, square, 2);
        }
    }

    private void DrawRings(DrawingContext context, IReadOnlyList<double>? times, IBrush? stroke, IReadOnlyList<LeadPoint> leads, double duration, double scale, Rect plot)
    {
        var pen = ChartGeometry.Pen(stroke, 2);
        foreach (var seconds in times ?? [])
        {
            context.DrawEllipse(MarkFillBrush, pen, ToPoint(seconds, LeadAt(leads, seconds), duration, scale, plot), MarkRadius, MarkRadius);
        }
    }
}
