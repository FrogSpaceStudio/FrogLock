using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media.Transformation;

namespace FrogLock.Desktop.Theme;

public static class Motion
{
    internal const string FadeTransitions = "FadeTransitions";
    internal const string MoveTransitions = "MoveTransitions";

    internal const string IslandTransitions = "IslandTransitions";

    public static TimeSpan FadeTime(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        return control.FindResource(FadeTransitions) is Transitions fades ? fades.OfType<DoubleTransition>().Select(fade => fade.Duration).FirstOrDefault() : default;
    }

    public static TimeSpan MoveTime(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        return control.FindResource(MoveTransitions) is Transitions moves ? moves.OfType<TransformOperationsTransition>().Select(move => move.Duration).FirstOrDefault() : default;
    }

    public static double Shift(Visual visual)
    {
        ArgumentNullException.ThrowIfNull(visual);
        return visual.RenderTransform?.Value.M32 ?? 0;
    }

    public static void Place(Control control, double y)
    {
        ArgumentNullException.ThrowIfNull(control);
        control.Transitions = null;
        control.RenderTransform = Down(y);
        control.ClearValue(Animatable.TransitionsProperty);
    }

    public static void SlideTo(Control control, double y)
    {
        ArgumentNullException.ThrowIfNull(control);
        control.RenderTransform = Down(y);
    }

    private static TransformOperations Down(double y)
    {
        var builder = TransformOperations.CreateBuilder(1);
        builder.AppendTranslate(0, y);
        return builder.Build();
    }

    public static void FadeIn(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        control.Transitions = null;
        control.Opacity = 0;
        control.ClearValue(Animatable.TransitionsProperty);
        control.ClearValue(Visual.OpacityProperty);
    }
}
