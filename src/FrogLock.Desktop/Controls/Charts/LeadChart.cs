using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;

namespace FrogLock.Desktop.Controls.Charts;

public sealed record LeadPoint(double Seconds, double Lead);

public sealed record ChartSpan(double From, double To);

public sealed record ChartMark(double Seconds, bool Ours);

public sealed record ChartTag(double Seconds, double Value, string Text);

public sealed class LeadChart : Control
{
    private const double DotRadius = 4;

    private const double TagPadding = 6;

    private const double TagDistance = 7;

    private const double RingThickness = 2;

    private static readonly double[] _roundSteps = [1, 2, 5, 10];

    public static readonly StyledProperty<IReadOnlyList<LeadPoint>?> PointsProperty = AvaloniaProperty.Register<LeadChart, IReadOnlyList<LeadPoint>?>(nameof(Points));

    public static readonly StyledProperty<IReadOnlyList<LeadPoint>?> AverageProperty = AvaloniaProperty.Register<LeadChart, IReadOnlyList<LeadPoint>?>(nameof(Average));

    public static readonly StyledProperty<double> DurationProperty = AvaloniaProperty.Register<LeadChart, double>(nameof(Duration));

    public static readonly StyledProperty<IReadOnlyList<ChartSpan>?> DeadSpansProperty = AvaloniaProperty.Register<LeadChart, IReadOnlyList<ChartSpan>?>(nameof(DeadSpans));

    public static readonly StyledProperty<IReadOnlyList<ChartMark>?> MidBossesProperty = AvaloniaProperty.Register<LeadChart, IReadOnlyList<ChartMark>?>(nameof(MidBosses));

    public static readonly StyledProperty<IReadOnlyList<ChartTag>?> TagsProperty = AvaloniaProperty.Register<LeadChart, IReadOnlyList<ChartTag>?>(nameof(Tags));

    public static readonly StyledProperty<bool> ShowsTurnProperty = AvaloniaProperty.Register<LeadChart, bool>(nameof(ShowsTurn));

    public static readonly StyledProperty<double> GutterProperty = AvaloniaProperty.Register<LeadChart, double>(nameof(Gutter));

    public static readonly StyledProperty<string> ThousandsFormatProperty = AvaloniaProperty.Register<LeadChart, string>(nameof(ThousandsFormat), "{0}");

    public static readonly StyledProperty<IBrush?> OursBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(OursBrush));

    public static readonly StyledProperty<IBrush?> TheirsBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(TheirsBrush));

    public static readonly StyledProperty<IBrush?> OursAreaBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(OursAreaBrush));

    public static readonly StyledProperty<IBrush?> TheirsAreaBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(TheirsAreaBrush));

    public static readonly StyledProperty<IBrush?> OursTagBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(OursTagBrush));

    public static readonly StyledProperty<IBrush?> TheirsTagBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(TheirsTagBrush));

    public static readonly StyledProperty<IBrush?> AverageBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(AverageBrush));

    public static readonly StyledProperty<IBrush?> DeadBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(DeadBrush));

    public static readonly StyledProperty<IBrush?> GridBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(GridBrush));

    public static readonly StyledProperty<IBrush?> BaselineBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(BaselineBrush));

    public static readonly StyledProperty<IBrush?> LabelBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(LabelBrush));

    public static readonly StyledProperty<IBrush?> MarkFillBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(MarkFillBrush));

    public static readonly StyledProperty<IBrush?> MinuteBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(MinuteBrush));

    public static readonly StyledProperty<IBrush?> RingBrushProperty = AvaloniaProperty.Register<LeadChart, IBrush?>(nameof(RingBrush));

    public static readonly StyledProperty<int?> MinuteProperty =
        AvaloniaProperty.Register<LeadChart, int?>(nameof(Minute), defaultBindingMode: BindingMode.TwoWay);

    static LeadChart()
    {
        FocusableProperty.OverrideDefaultValue<LeadChart>(true);
        AffectsRender<LeadChart>(PointsProperty, AverageProperty, DurationProperty, DeadSpansProperty, MidBossesProperty, TagsProperty, ShowsTurnProperty, GutterProperty, ThousandsFormatProperty, OursBrushProperty, TheirsBrushProperty, OursAreaBrushProperty, TheirsAreaBrushProperty, OursTagBrushProperty, TheirsTagBrushProperty, AverageBrushProperty, DeadBrushProperty, GridBrushProperty, BaselineBrushProperty, LabelBrushProperty, MarkFillBrushProperty, MinuteBrushProperty, RingBrushProperty, MinuteProperty,
            TextElement.FontFamilyProperty, TextElement.FontSizeProperty);
    }

    public IReadOnlyList<LeadPoint>? Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public IReadOnlyList<LeadPoint>? Average
    {
        get => GetValue(AverageProperty);
        set => SetValue(AverageProperty, value);
    }

    public double Duration
    {
        get => GetValue(DurationProperty);
        set => SetValue(DurationProperty, value);
    }

    public IReadOnlyList<ChartSpan>? DeadSpans
    {
        get => GetValue(DeadSpansProperty);
        set => SetValue(DeadSpansProperty, value);
    }

    public IReadOnlyList<ChartMark>? MidBosses
    {
        get => GetValue(MidBossesProperty);
        set => SetValue(MidBossesProperty, value);
    }

    public IReadOnlyList<ChartTag>? Tags
    {
        get => GetValue(TagsProperty);
        set => SetValue(TagsProperty, value);
    }

    public bool ShowsTurn
    {
        get => GetValue(ShowsTurnProperty);
        set => SetValue(ShowsTurnProperty, value);
    }

    public double Gutter
    {
        get => GetValue(GutterProperty);
        set => SetValue(GutterProperty, value);
    }

    public string ThousandsFormat
    {
        get => GetValue(ThousandsFormatProperty);
        set => SetValue(ThousandsFormatProperty, value);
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

    public IBrush? OursAreaBrush
    {
        get => GetValue(OursAreaBrushProperty);
        set => SetValue(OursAreaBrushProperty, value);
    }

    public IBrush? TheirsAreaBrush
    {
        get => GetValue(TheirsAreaBrushProperty);
        set => SetValue(TheirsAreaBrushProperty, value);
    }

    public IBrush? OursTagBrush
    {
        get => GetValue(OursTagBrushProperty);
        set => SetValue(OursTagBrushProperty, value);
    }

    public IBrush? TheirsTagBrush
    {
        get => GetValue(TheirsTagBrushProperty);
        set => SetValue(TheirsTagBrushProperty, value);
    }

    public IBrush? AverageBrush
    {
        get => GetValue(AverageBrushProperty);
        set => SetValue(AverageBrushProperty, value);
    }

    public IBrush? DeadBrush
    {
        get => GetValue(DeadBrushProperty);
        set => SetValue(DeadBrushProperty, value);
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

    public IBrush? LabelBrush
    {
        get => GetValue(LabelBrushProperty);
        set => SetValue(LabelBrushProperty, value);
    }

    public IBrush? MarkFillBrush
    {
        get => GetValue(MarkFillBrushProperty);
        set => SetValue(MarkFillBrushProperty, value);
    }

    public IBrush? MinuteBrush
    {
        get => GetValue(MinuteBrushProperty);
        set => SetValue(MinuteBrushProperty, value);
    }

    public IBrush? RingBrush
    {
        get => GetValue(RingBrushProperty);
        set => SetValue(RingBrushProperty, value);
    }

    public int? Minute
    {
        get => GetValue(MinuteProperty);
        set => SetValue(MinuteProperty, value);
    }

    internal static (double Low, double High, IReadOnlyList<double> Ticks) Scale(IEnumerable<double> values)
    {
        var numbers = values.Where(ChartGeometry.IsNumber).Append(0).ToList();
        var (low, high) = (numbers.Min(), numbers.Max());
        if (high - low < 1)
        {
            return (0, 1000, [0]);
        }

        var rough = (high - low) / 5;
        var power = Math.Pow(10, Math.Floor(Math.Log10(rough)));
        var step = _roundSteps.Select(factor => factor * power).First(candidate => candidate >= rough * 0.999);
        var ticks = new List<double>();
        for (var i = (int)Math.Ceiling(low / step); i * step <= high; i++)
        {
            ticks.Add(i * step);
        }

        return (low, high, ticks);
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

    internal static double? LastCrossing(IReadOnlyList<Point> points, double baseline)
    {
        for (var i = points.Count - 1; i > 0; i--)
        {
            var (a, b) = (points[i - 1], points[i]);
            if ((a.Y - baseline) * (b.Y - baseline) < 0)
            {
                return a.X + ((b.X - a.X) * (baseline - a.Y) / (b.Y - a.Y));
            }
        }

        return null;
    }

    internal static IReadOnlyList<Point> Side(IReadOnlyList<Point> crossed, double baseline, bool above) =>
        crossed.Select(point => new Point(point.X, above ? Math.Min(point.Y, baseline) : Math.Max(point.Y, baseline))).ToList();

    internal static IReadOnlyList<IReadOnlyList<Point>> Runs(IReadOnlyList<Point> crossed, double baseline, bool above)
    {
        var runs = new List<IReadOnlyList<Point>>();
        var run = new List<Point>();
        for (var i = 1; i < crossed.Count; i++)
        {
            var (from, to) = (crossed[i - 1], crossed[i]);
            var isAbove = Math.Min(from.Y, to.Y) < baseline || (from.Y <= baseline && to.Y <= baseline);
            if (isAbove == above)
            {
                if (run.Count == 0)
                {
                    run.Add(from);
                }

                run.Add(to);
            }
            else if (run.Count > 0)
            {
                runs.Add(run);
                run = [];
            }
        }

        if (run.Count > 0)
        {
            runs.Add(run);
        }

        return runs;
    }

    internal static Rect? Place(Point at, Size size, bool above, Rect plot, IReadOnlyList<Rect> taken)
    {
        foreach (var side in new[] { above, !above })
        {
            var left = Math.Clamp(at.X - (size.Width / 2), plot.Left, Math.Max(plot.Left, plot.Right - size.Width));
            var top = side ? at.Y - TagDistance - size.Height : at.Y + TagDistance;
            var rect = new Rect(left, Math.Clamp(top, plot.Top, Math.Max(plot.Top, plot.Bottom - size.Height)), size.Width, size.Height);
            if (!taken.Any(other => other.Inflate(2).Intersects(rect)) && !rect.Contains(at))
            {
                return rect;
            }
        }

        return null;
    }

    internal static double? HeightAt(IReadOnlyList<Point> points, double x)
    {
        for (var i = 1; i < points.Count; i++)
        {
            var (a, b) = (points[i - 1], points[i]);
            if (x >= a.X && x <= b.X)
            {
                return b.X <= a.X ? b.Y : a.Y + ((b.Y - a.Y) * (x - a.X) / (b.X - a.X));
            }
        }

        return null;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new ControlAutomationPeer(this);

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerMoved(e);
        var x = e.GetPosition(this).X;
        Minute = x < Gutter || Duration <= 0 ? null : Timeline.Minute(Timeline.Seconds(x, Duration, Gutter, Bounds.Width), Duration);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Minute = null;
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnGotFocus(e);
        if (e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional && Duration > 0)
        {
            Minute ??= 0;
        }
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        Minute = null;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyDown(e);
        var last = Timeline.LastMinute(Duration);
        int? wanted = e.Key switch
        {
            Key.Left => (Minute ?? last + 1) - 1,
            Key.Right => (Minute ?? -1) + 1,
            Key.Home => 0,
            Key.End => last,
            _ => null,
        };
        if (!e.Handled && e.KeyModifiers == KeyModifiers.None && Duration > 0 && wanted is { } minute)
        {
            Minute = Math.Clamp(minute, 0, last);
            e.Handled = true;
        }
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var renderScale = ChartGeometry.Scaling(this);
        var points = Points ?? [];
        var duration = Duration > 0 ? Duration : points is [.., var last] ? last.Seconds : 0;
        var (low, high, ticks) = Scale(points.Concat(Average ?? []).Select(point => point.Lead));
        var line = Text("0", LabelBrush).Height;
        var tags = (Tags ?? []).Select(tag => (Tag: tag, Label: Text(tag.Text, tag.Value >= 0 ? OursBrush : TheirsBrush, FontWeight.SemiBold))).ToList();
        var room = tags.Count == 0 ? DotRadius : line + (TagPadding / 2) + TagDistance + DotRadius;
        var plot = new Rect(Gutter, 0, Math.Max(0, Bounds.Width - Gutter), Math.Max(0, Bounds.Height - line - TagPadding));
        double Y(double value) => plot.Top + room + ((high - value) / (high - low) * Math.Max(0, plot.Height - (2 * room)));
        double X(double seconds) => Timeline.X(seconds, duration, Gutter, Bounds.Width);

        foreach (var span in DeadSpans ?? [])
        {
            context.FillRectangle(DeadBrush ?? Brushes.Transparent, ChartGeometry.Snap(new Rect(X(span.From), plot.Top, Math.Max(1, X(span.To) - X(span.From)), plot.Height), renderScale));
        }

        var minute = Minute is { } chosen && duration > 0 ? new ChartSpan(chosen * 60, Math.Min(duration, (chosen + 1) * 60)) : null;
        if (minute is not null)
        {
            context.FillRectangle(MinuteBrush ?? Brushes.Transparent, ChartGeometry.Snap(new Rect(X(minute.From), plot.Top, X(minute.To) - X(minute.From), plot.Height), renderScale));
        }

        var grid = ChartGeometry.Pen(GridBrush, 1, dashed: true);
        foreach (var tick in ticks)
        {
            var y = ChartGeometry.Snap(Y(tick), renderScale) + 0.5;
            if (tick != 0)
            {
                context.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
            }

            var label = Text(Label(tick), LabelBrush);
            context.DrawText(label, new Point(Math.Max(0, Gutter - TagPadding - label.Width), y - (label.Height / 2)));
        }

        foreach (var boss in MidBosses ?? [])
        {
            var x = ChartGeometry.Snap(X(boss.Seconds), renderScale) + 0.5;
            context.DrawLine(ChartGeometry.Pen(boss.Ours ? OursBrush : TheirsBrush, 1, dashed: true), new Point(x, plot.Top), new Point(x, plot.Bottom));
        }

        var baseline = ChartGeometry.Snap(Y(0), renderScale) + 0.5;
        var curve = ChartGeometry.Curve(points.Select(point => new Point(X(point.Seconds), Y(point.Lead))).ToList());
        if (curve.Count > 1)
        {
            var crossed = WithCrossings(curve, baseline);
            context.DrawGeometry(OursAreaBrush, null, ChartGeometry.Area(Side(crossed, baseline, above: true), baseline));
            context.DrawGeometry(TheirsAreaBrush, null, ChartGeometry.Area(Side(crossed, baseline, above: false), baseline));
            context.DrawLine(ChartGeometry.Pen(BaselineBrush, 1), new Point(plot.Left, baseline), new Point(plot.Right, baseline));
            if (ShowsTurn && LastCrossing(curve, baseline) is { } turn)
            {
                var x = ChartGeometry.Snap(turn, renderScale) + 0.5;
                context.DrawLine(ChartGeometry.Pen(BaselineBrush, 1, dashed: true), new Point(x, plot.Top), new Point(x, plot.Bottom));
            }

            if (Average is { Count: > 1 } average)
            {
                context.DrawGeometry(null, ChartGeometry.Pen(AverageBrush, 1.5, dashed: true),
                    ChartGeometry.Line(ChartGeometry.Curve(average.Select(point => new Point(X(point.Seconds), Y(point.Lead))).ToList())));
            }

            foreach (var above in new[] { true, false })
            {
                foreach (var run in Runs(crossed, baseline, above))
                {
                    context.DrawGeometry(null, ChartGeometry.Pen(above ? OursBrush : TheirsBrush, 2.5), ChartGeometry.Line(run));
                }
            }
        }

        if (minute is not null && X((minute.From + minute.To) / 2) is var middle && HeightAt(curve, middle) is { } height)
        {
            context.DrawEllipse(height <= baseline ? OursBrush : TheirsBrush, null, new Point(middle, height), DotRadius, DotRadius);
        }

        DrawTags(context, tags, plot, X, Y);
        DrawTimes(context, duration, plot, line);
        if (RingBrush is not null)
        {
            context.DrawRectangle(null, ChartGeometry.Pen(RingBrush, RingThickness), new Rect(Bounds.Size).Inflate(RingThickness), TagPadding, TagPadding);
        }
    }

    private void DrawTags(DrawingContext context, List<(ChartTag Tag, FormattedText Label)> tags, Rect plot, Func<double, double> x, Func<double, double> y)
    {
        var taken = new List<Rect>();
        foreach (var (tag, label) in tags)
        {
            var at = new Point(x(tag.Seconds), y(tag.Value));
            var brush = tag.Value >= 0 ? OursBrush : TheirsBrush;
            context.DrawEllipse(MarkFillBrush, ChartGeometry.Pen(brush, 2), at, DotRadius, DotRadius);
            var outward = taken.Count == 0 || !tags.TakeWhile(other => other.Tag != tag).Any(other => (other.Tag.Value >= 0) == (tag.Value >= 0));
            if (Place(at, new Size(label.Width + (2 * TagPadding), label.Height + TagPadding), (tag.Value >= 0) == outward, plot, taken) is not { } rect)
            {
                continue;
            }

            taken.Add(rect);
            context.DrawRectangle(tag.Value >= 0 ? OursTagBrush : TheirsTagBrush, ChartGeometry.Pen(brush, 1), rect.Deflate(0.5), TagPadding, TagPadding);
            context.DrawText(label, new Point(rect.Left + TagPadding, rect.Top + (TagPadding / 2)));
        }
    }

    private void DrawTimes(DrawingContext context, double duration, Rect plot, double line)
    {
        if (duration <= 0)
        {
            return;
        }

        var top = plot.Bottom + TagPadding;
        var end = Text(Clock(duration), LabelBrush);
        foreach (var at in Timeline.Ticks(duration, plot.Width, end.Width * 1.6))
        {
            var label = Text(Clock(at), LabelBrush);
            var x = Timeline.X(at, duration, Gutter, Bounds.Width);
            context.DrawText(label, new Point(at == 0 ? x : x - (label.Width / 2), top));
        }

        context.DrawText(end, new Point(plot.Right - end.Width, top));
    }

    private static string Clock(double seconds)
    {
        var time = TimeSpan.FromSeconds(seconds);
        return time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);
    }

    private string Label(double value) => Math.Abs(value) < 1000
        ? value.ToString("N0", CultureInfo.CurrentCulture).Replace('-', '−')
        : string.Format(CultureInfo.CurrentCulture, ThousandsFormat, (value / 1000).ToString("0.#", CultureInfo.CurrentCulture)).Replace('-', '−');

    private FormattedText Text(string text, IBrush? brush, FontWeight weight = FontWeight.Normal) => ChartGeometry.Text(this, text, brush, weight);
}
