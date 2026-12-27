using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using FrogLock.Core.Settings;

namespace FrogLock.Desktop.Controls;

public sealed class ChoiceArt : TemplatedControl
{
    public static readonly StyledProperty<object?> ValueProperty =
        AvaloniaProperty.Register<ChoiceArt, object?>(nameof(Value));

    public object? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty)
        {
            PseudoClasses.Set(":theme-system", Value is ThemePreference.System);
            PseudoClasses.Set(":theme-dark", Value is ThemePreference.Dark);
            PseudoClasses.Set(":theme-light", Value is ThemePreference.Light);
        }
    }
}
