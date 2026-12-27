using Avalonia;
using Avalonia.Controls;

namespace FrogLock.Desktop.Features.Settings;

public sealed class SettingRowPanel : Panel
{
    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<SettingRowPanel, double>(nameof(Spacing));

    public static readonly StyledProperty<double> RowSpacingProperty = AvaloniaProperty.Register<SettingRowPanel, double>(nameof(RowSpacing));

    public static readonly StyledProperty<double> WordsMinWidthProperty = AvaloniaProperty.Register<SettingRowPanel, double>(nameof(WordsMinWidth));

    private bool _isBeside;

    static SettingRowPanel() => AffectsMeasure<SettingRowPanel>(SpacingProperty, RowSpacingProperty, WordsMinWidthProperty);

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

    public double WordsMinWidth
    {
        get => GetValue(WordsMinWidthProperty);
        set => SetValue(WordsMinWidthProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var (drawing, words, controls, details) = (Children[0], Children[1], Children[2], Children[3]);
        drawing.Measure(Size.Infinity);
        var start = Start(drawing);
        var room = Math.Max(0, availableSize.Width - start);
        words.Measure(Size.Infinity);
        controls.Measure(Size.Infinity);
        var beside = Beside(controls);
        _isBeside = room - beside >= Math.Min(words.DesiredSize.Width, WordsMinWidth);
        if (!_isBeside)
        {
            controls.Measure(new Size(room, double.PositiveInfinity));
        }

        words.Measure(new Size(_isBeside ? room - beside : room, double.PositiveInfinity));
        details.Measure(new Size(room, double.PositiveInfinity));
        var width = start + Math.Max(details.DesiredSize.Width, _isBeside ? words.DesiredSize.Width + beside : Math.Max(words.DesiredSize.Width, controls.DesiredSize.Width));
        return new Size(double.IsInfinity(availableSize.Width) ? width : availableSize.Width, FirstLine() + Below(controls, !_isBeside) + Below(details, true));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (drawing, words, controls, details) = (Children[0], Children[1], Children[2], Children[3]);
        var start = Start(drawing);
        var room = Math.Max(0, finalSize.Width - start);
        var line = FirstLine();
        drawing.Arrange(Centred(0, drawing.DesiredSize.Width, drawing.DesiredSize.Height));
        words.Arrange(Centred(start, _isBeside ? Math.Max(0, room - Beside(controls)) : room, words.DesiredSize.Height));
        if (_isBeside)
        {
            controls.Arrange(Centred(finalSize.Width - controls.DesiredSize.Width, controls.DesiredSize.Width, controls.DesiredSize.Height));
        }
        else
        {
            controls.Arrange(new Rect(start, line + RowSpacing, room, controls.DesiredSize.Height));
            line += Below(controls, true);
        }

        details.Arrange(new Rect(start, line + RowSpacing, room, details.DesiredSize.Height));
        return finalSize;

        Rect Centred(double x, double width, double height) => new(x, (line - height) / 2, width, height);
    }

    private double Start(Control drawing) => drawing.DesiredSize.Width + Spacing;

    private double Beside(Control controls) => controls.DesiredSize.Width > 0 ? controls.DesiredSize.Width + Spacing : 0;

    private double FirstLine() => Children.Take(_isBeside ? 3 : 2).Max(child => child.DesiredSize.Height);

    private double Below(Control child, bool isBelow) => isBelow && child.DesiredSize.Height > 0 ? child.DesiredSize.Height + RowSpacing : 0;
}
