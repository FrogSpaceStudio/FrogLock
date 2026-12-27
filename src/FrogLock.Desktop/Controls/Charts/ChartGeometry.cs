using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace FrogLock.Desktop.Controls.Charts;

internal static class ChartGeometry
{
    private const int CurveSteps = 12;

    private static readonly double[] _dashes = [3, 4];

    public static double Snap(double value, double scale) => scale <= 0 ? value : Math.Round(value * scale) / scale;

    public static Rect Snap(Rect rect, double scale)
    {
        var left = Snap(rect.Left, scale);
        var top = Snap(rect.Top, scale);
        var right = Snap(rect.Right, scale);
        var bottom = Snap(rect.Bottom, scale);
        return new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    public static double Y(double value, double low, double high, double top, double height) =>
        high <= low ? top + (height / 2) : top + height - ((value - low) / (high - low) * height);

    public static FormattedText Text(Control chart, string text, IBrush? brush, FontWeight weight = FontWeight.Normal) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(TextElement.GetFontFamily(chart), FontStyle.Normal, weight), TextElement.GetFontSize(chart), brush);

    public static bool IsNumber(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

    public static IReadOnlyList<Point> Series(IReadOnlyList<double> values, double low, double high, double left, double right, double top, double height)
    {
        var points = new List<Point>(values.Count);
        for (var i = 0; i < values.Count; i++)
        {
            if (!IsNumber(values[i]))
            {
                continue;
            }

            var x = values.Count == 1 ? (left + right) / 2 : left + ((right - left) * i / (values.Count - 1));
            points.Add(new Point(x, Y(values[i], low, high, top, height)));
        }

        return points;
    }

    public static IReadOnlyList<Point> Curve(IReadOnlyList<Point> points)
    {
        if (points.Count < 3)
        {
            return points;
        }

        var count = points.Count;
        var slopes = new double[count - 1];
        for (var i = 0; i < count - 1; i++)
        {
            var width = points[i + 1].X - points[i].X;
            slopes[i] = width <= 0 ? 0 : (points[i + 1].Y - points[i].Y) / width;
        }

        var tangents = new double[count];
        tangents[0] = slopes[0];
        tangents[^1] = slopes[^1];
        for (var i = 1; i < count - 1; i++)
        {
            tangents[i] = slopes[i - 1] * slopes[i] <= 0 ? 0 : 2 * slopes[i - 1] * slopes[i] / (slopes[i - 1] + slopes[i]);
        }

        tangents[0] = Limit(tangents[0], slopes[0]);
        tangents[^1] = Limit(tangents[^1], slopes[^1]);
        var curve = new List<Point>((count * CurveSteps) + 1) { points[0] };
        for (var i = 0; i < count - 1; i++)
        {
            var (from, to) = (points[i], points[i + 1]);
            var width = to.X - from.X;
            for (var step = 1; step <= CurveSteps; step++)
            {
                var t = step / (double)CurveSteps;
                var (t2, t3) = (t * t, t * t * t);
                var y = (((2 * t3) - (3 * t2) + 1) * from.Y) + ((t3 - (2 * t2) + t) * width * tangents[i]) + (((-2 * t3) + (3 * t2)) * to.Y)
                    + ((t3 - t2) * width * tangents[i + 1]);
                curve.Add(new Point(from.X + (width * t), y));
            }
        }

        return curve;

        static double Limit(double tangent, double slope) => slope == 0 ? 0 : Math.Clamp(tangent / slope, 0, 3) * slope;
    }

    public static StreamGeometry Line(IReadOnlyList<Point> points)
    {
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        if (points.Count > 0)
        {
            context.BeginFigure(points[0], isFilled: false);
            for (var i = 1; i < points.Count; i++)
            {
                context.LineTo(points[i]);
            }

            context.EndFigure(isClosed: false);
        }

        return geometry;
    }

    public static StreamGeometry Area(IReadOnlyList<Point> points, double floor)
    {
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        if (points.Count > 1)
        {
            context.BeginFigure(new Point(points[0].X, floor), isFilled: true);
            foreach (var point in points)
            {
                context.LineTo(point);
            }

            context.LineTo(new Point(points[^1].X, floor));
            context.EndFigure(isClosed: true);
        }

        return geometry;
    }

    public static Pen Pen(IBrush? brush, double thickness, bool dashed = false) =>
        new(brush, thickness, dashed ? new DashStyle(_dashes, 0) : null, PenLineCap.Round, PenLineJoin.Round);

    public static double Scaling(Visual visual) => Avalonia.Controls.TopLevel.GetTopLevel(visual)?.RenderScaling ?? 1;
}
