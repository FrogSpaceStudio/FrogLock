using Avalonia;
using Avalonia.Controls;

namespace FrogLock.Desktop.Controls;

public sealed class FileTilesPanel : Panel
{
    public static readonly StyledProperty<double> MinColumnWidthProperty =
        AvaloniaProperty.Register<FileTilesPanel, double>(nameof(MinColumnWidth), 1);

    public static readonly StyledProperty<int> MaxColumnsProperty =
        AvaloniaProperty.Register<FileTilesPanel, int>(nameof(MaxColumns), int.MaxValue);

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<FileTilesPanel, double>(nameof(Spacing));

    public static readonly AttachedProperty<int> ColumnSpanProperty =
        AvaloniaProperty.RegisterAttached<FileTilesPanel, Control, int>("ColumnSpan", 1);

    static FileTilesPanel()
    {
        AffectsMeasure<FileTilesPanel>(MinColumnWidthProperty, MaxColumnsProperty, SpacingProperty);
        AffectsParentMeasure<FileTilesPanel>(ColumnSpanProperty);
    }

    public double MinColumnWidth
    {
        get => GetValue(MinColumnWidthProperty);
        set => SetValue(MinColumnWidthProperty, value);
    }

    public int MaxColumns
    {
        get => GetValue(MaxColumnsProperty);
        set => SetValue(MaxColumnsProperty, value);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public static int GetColumnSpan(Control control) => control.GetValue(ColumnSpanProperty);

    public static void SetColumnSpan(Control control, int value) => control.SetValue(ColumnSpanProperty, value);

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? Children.Count * (MinColumnWidth + Spacing) : availableSize.Width;
        var height = 0.0;
        foreach (var row in Rows(width))
        {
            foreach (var (tile, _, across) in row)
            {
                tile.Measure(new Size(across, double.PositiveInfinity));
            }

            height += row.Max(cell => cell.Tile.DesiredSize.Height) + (height > 0 ? Spacing : 0);
        }

        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var top = 0.0;
        foreach (var row in Rows(finalSize.Width))
        {
            var tallest = row.Max(cell => cell.Tile.DesiredSize.Height);
            foreach (var (tile, left, across) in row)
            {
                tile.Arrange(new Rect(left, top, across, tallest));
            }

            top += tallest + Spacing;
        }

        return finalSize;
    }

    private List<List<(Control Tile, double Left, double Width)>> Rows(double width)
    {
        var columns = Math.Clamp((int)((width + Spacing) / (MinColumnWidth + Spacing)), 1, Math.Max(1, MaxColumns));
        var column = Math.Max(0, (width - (Spacing * (columns - 1))) / columns);
        var rows = new List<List<(Control, double, double)>>();
        var taken = columns;
        foreach (var tile in Children.Where(child => child.IsVisible))
        {
            var span = Math.Clamp(GetColumnSpan(tile), 1, columns);
            if (taken + span > columns)
            {
                rows.Add([]);
                taken = 0;
            }

            rows[^1].Add((tile, taken * (column + Spacing), (span * column) + ((span - 1) * Spacing)));
            taken += span;
        }

        return rows;
    }
}
