using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace FrogLock.Desktop.Features.Explore;

public sealed class ExploreHeaderPanel : Panel
{
    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<ExploreHeaderPanel, double>(nameof(Spacing));

    public static readonly StyledProperty<double> RowSpacingProperty = AvaloniaProperty.Register<ExploreHeaderPanel, double>(nameof(RowSpacing));

    public static readonly StyledProperty<double> SearchMinWidthProperty = AvaloniaProperty.Register<ExploreHeaderPanel, double>(nameof(SearchMinWidth));

    public static readonly StyledProperty<double> SearchMaxWidthProperty =
        AvaloniaProperty.Register<ExploreHeaderPanel, double>(nameof(SearchMaxWidth), double.PositiveInfinity);

    public static readonly StyledProperty<Thickness> ReserveProperty = AvaloniaProperty.Register<ExploreHeaderPanel, Thickness>(nameof(Reserve));

    public static readonly DirectProperty<ExploreHeaderPanel, bool> IsStackedProperty =
        AvaloniaProperty.RegisterDirect<ExploreHeaderPanel, bool>(nameof(IsStacked), panel => panel.IsStacked);

    private double _searchWidth;

    static ExploreHeaderPanel() =>
        AffectsMeasure<ExploreHeaderPanel>(SpacingProperty, RowSpacingProperty, SearchMinWidthProperty, SearchMaxWidthProperty, ReserveProperty);

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public double RowSpacing
    {
        get => GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    public double SearchMinWidth
    {
        get => GetValue(SearchMinWidthProperty);
        set => SetValue(SearchMinWidthProperty, value);
    }

    public double SearchMaxWidth
    {
        get => GetValue(SearchMaxWidthProperty);
        set => SetValue(SearchMaxWidthProperty, value);
    }

    public Thickness Reserve
    {
        get => GetValue(ReserveProperty);
        set => SetValue(ReserveProperty, value);
    }

    public bool IsStacked
    {
        get;
        private set => SetAndRaise(IsStackedProperty, ref field, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var (sections, search) = (Children[0], Children[1]);
        sections.Measure(Size.Infinity);
        var width = double.IsInfinity(availableSize.Width) ? (2 * (sections.DesiredSize.Width + Spacing)) + SearchMinWidth : availableSize.Width;
        var alone = Math.Max(0, Math.Min(SearchMaxWidth, width - Reserve.Left - Reserve.Right));
        var beside = Math.Min(alone, width - (2 * (sections.DesiredSize.Width + Spacing)));
        IsStacked = beside < SearchMinWidth;
        KeyboardNavigation.SetTabIndex(sections, IsStacked ? 1 : 0);
        KeyboardNavigation.SetTabIndex(search, IsStacked ? 0 : 1);
        _searchWidth = IsStacked ? alone : beside;
        search.Measure(new Size(_searchWidth, double.PositiveInfinity));
        if (!IsStacked)
        {
            return new Size(width, Math.Max(sections.DesiredSize.Height, search.DesiredSize.Height));
        }

        sections.Measure(new Size(width, double.PositiveInfinity));
        return new Size(width, search.DesiredSize.Height + RowSpacing + sections.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (sections, search) = (Children[0], Children[1]);
        var line = IsStacked ? search.DesiredSize.Height : finalSize.Height;
        search.Arrange(new Rect((finalSize.Width - _searchWidth) / 2, (line - search.DesiredSize.Height) / 2, _searchWidth, search.DesiredSize.Height));
        var top = IsStacked ? line + RowSpacing : (line - sections.DesiredSize.Height) / 2;
        sections.Arrange(new Rect(0, top, Math.Min(finalSize.Width, sections.DesiredSize.Width), sections.DesiredSize.Height));
        return finalSize;
    }
}
