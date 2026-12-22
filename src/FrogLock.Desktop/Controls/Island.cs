using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using FrogLock.Desktop.Theme;

namespace FrogLock.Desktop.Controls;

[PseudoClasses(":turning")]
public sealed class Island : TemplatedControl
{
    public static readonly StyledProperty<bool> IsActiveProperty = AvaloniaProperty.Register<Island, bool>(nameof(IsActive));

    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<Island, string?>(nameof(Text));

    public static readonly StyledProperty<double> OpennessProperty = AvaloniaProperty.Register<Island, double>(nameof(Openness));

    private const double Appears = 0.25;

    static Island() => AffectsMeasure<Island>(OpennessProperty);

    public Island() => Reveal();

    public bool IsActive
    {
        get => GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public double Openness
    {
        get => GetValue(OpennessProperty);
        set => SetValue(OpennessProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var open = base.MeasureOverride(availableSize);
        var closed = Math.Min(open.Width, open.Height);
        return new Size(closed + ((open.Width - closed) * Growth(Openness)), open.Height);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == IsActiveProperty)
        {
            var moves = Motion.FadeTime(this) > TimeSpan.Zero;
            Transitions = moves ? this.FindResource(Motion.IslandTransitions) as Transitions : null;
            PseudoClasses.Set(":turning", IsActive && moves);
            Openness = IsActive ? 1 : 0;
        }
        else if (change.Property == OpennessProperty)
        {
            Reveal();
        }
    }

    private static double Growth(double openness) => Math.Clamp((openness - Appears) / (1 - Appears), 0, 1);

    private void Reveal()
    {
        IsVisible = Openness > 0;
        Opacity = Math.Clamp(Openness / Appears, 0, 1);
    }
}
