using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;

namespace FrogLock.Desktop.Controls;

public sealed class BalancedColumns : Panel
{
    public static readonly StyledProperty<AvaloniaList<double>?> WeightsProperty =
        AvaloniaProperty.Register<BalancedColumns, AvaloniaList<double>?>(nameof(Weights));

    public static readonly StyledProperty<double> MinColumnWidthProperty =
        AvaloniaProperty.Register<BalancedColumns, double>(nameof(MinColumnWidth), 1);

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<BalancedColumns, double>(nameof(Spacing));

    public static readonly StyledProperty<int> MaxColumnsProperty =
        AvaloniaProperty.Register<BalancedColumns, int>(nameof(MaxColumns), int.MaxValue);

    static BalancedColumns() => AffectsMeasure<BalancedColumns>(WeightsProperty, MinColumnWidthProperty, SpacingProperty, MaxColumnsProperty);

    public AvaloniaList<double>? Weights
    {
        get => GetValue(WeightsProperty);
        set => SetValue(WeightsProperty, value);
    }

    public double MinColumnWidth
    {
        get => GetValue(MinColumnWidthProperty);
        set => SetValue(MinColumnWidthProperty, value);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public int MaxColumns
    {
        get => GetValue(MaxColumnsProperty);
        set => SetValue(MaxColumnsProperty, value);
    }

    internal static int PerRow(int count, double width, double minColumnWidth, double spacing, IReadOnlyList<double>? weights = null,
        int maxColumns = int.MaxValue)
    {
        if (count <= 1 || double.IsInfinity(width))
        {
            return Math.Max(1, count);
        }

        var fit = Math.Clamp((int)((width + spacing) / (minColumnWidth + spacing)), 1, Math.Min(count, maxColumns));
        if (weights is not null && fit == count && (width - (spacing * (count - 1))) * weights.Min() / weights.Sum() < minColumnWidth)
        {
            fit = count - 1;
        }

        var rows = (count + fit - 1) / fit;
        return (count + rows - 1) / rows;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? Shown().Count * (MinColumnWidth + Spacing) : availableSize.Width;
        var height = 0.0;
        foreach (var row in Rows(width))
        {
            var tallest = 0.0;
            foreach (var (child, _, column) in row)
            {
                child.Measure(new Size(column, double.PositiveInfinity));
                tallest = Math.Max(tallest, child.DesiredSize.Height);
            }

            height += tallest + (height > 0 ? Spacing : 0);
        }

        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var top = 0.0;
        foreach (var row in Rows(finalSize.Width))
        {
            var tallest = row.Max(cell => cell.Child.DesiredSize.Height);
            foreach (var (child, left, column) in row)
            {
                child.Arrange(new Rect(left, top, column, tallest));
            }

            top += tallest + Spacing;
        }

        return finalSize;
    }

    private List<Control> Shown() => [.. Children.Where(child => child.IsVisible)];

    private List<List<(Control Child, double Left, double Width)>> Rows(double width)
    {
        var shown = Shown();
        var weights = Weights is { } given && given.Count == shown.Count ? given : null;
        var perRow = PerRow(shown.Count, width, MinColumnWidth, Spacing, weights, MaxColumns);
        weights = perRow == shown.Count ? weights : null;
        var rows = new List<List<(Control, double, double)>>();
        foreach (var blocks in shown.Chunk(perRow))
        {
            var free = Math.Max(0, width - (Spacing * (blocks.Length - 1)));
            var total = weights?.Sum() ?? blocks.Length;
            var left = 0.0;
            var row = new List<(Control, double, double)>();
            for (var i = 0; i < blocks.Length; i++)
            {
                var column = free * (weights?[i] ?? 1) / total;
                row.Add((blocks[i], left, column));
                left += column + Spacing;
            }

            rows.Add(row);
        }

        return rows;
    }
}
