using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FrogLock.Desktop.Controls;

public sealed class FractionClip : Decorator
{
    public static readonly StyledProperty<double> FractionProperty =
        AvaloniaProperty.Register<FractionClip, double>(nameof(Fraction));

    static FractionClip() => AffectsArrange<FractionClip>(FractionProperty);

    public double Fraction
    {
        get => GetValue(FractionProperty);
        set => SetValue(FractionProperty, value);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var arranged = base.ArrangeOverride(finalSize);
        var fraction = double.IsFinite(Fraction) ? Math.Clamp(Fraction, 0, 1) : 0;
        Clip = new RectangleGeometry(new Rect(0, 0, arranged.Width * fraction, arranged.Height));
        return arranged;
    }
}
