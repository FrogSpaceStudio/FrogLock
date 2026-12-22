using Avalonia;
using Avalonia.Media;

namespace FrogLock.Desktop.Controls.Charts;

internal static class ChartGeometry
{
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
